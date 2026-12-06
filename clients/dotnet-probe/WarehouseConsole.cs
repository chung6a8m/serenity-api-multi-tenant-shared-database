using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using SerenityApi.Sdk;

namespace SerenityApi.DotnetProbe;

internal sealed class WarehouseConsole(ClientProfile clientProfile, HttpClient http, WindowsRefreshTokenStore? store)
{
    private RefreshSession? session;
    private string? subject;
    private string? pendingRefreshToken;
    private bool pendingResume;
    private string? draftOwner;
    private WarehouseDraft? draft;
    private WarehouseRow? lastViewed;

    internal static async Task<int> RunAsync(ClientProfile clientProfile)
    {
        WindowsRefreshTokenStore? tokenStore;
        try
        {
            tokenStore = OpenStore(clientProfile);
        }
        catch (IOException)
        {
            Console.Error.WriteLine("The refresh vault could not be accessed. Close the other Warehouse client or use SAPI_PROBE_MEMORY_ONLY=1 for an independent session.");
            return 1;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The current Windows user cannot open the refresh vault.");
            return 1;
        }

        try
        {
            using var store = tokenStore;
            using var http = NativeAuthorization.CreateClient(clientProfile.Authority);
            await new WarehouseConsole(clientProfile, http, store).RunCommandsAsync();
            return 0;
        }
        catch (IOException)
        {
            Console.Error.WriteLine("Local input or vault access failed.");
            return 1;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The current Windows user cannot access the refresh vault.");
            return 1;
        }
        catch (CryptographicException)
        {
            Console.Error.WriteLine("Windows could not secure the refresh vault.");
            return 1;
        }
    }

    private static WindowsRefreshTokenStore? OpenStore(ClientProfile clientProfile)
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("SAPI_PROBE_MEMORY_ONLY") == "1")
            return null;

        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SerenityApi", "DotnetProbe");
        if (NativeAuthorization.UsesPrivateBrowserPipe &&
            Environment.GetEnvironmentVariable("SAPI_PROBE_TOKEN_DIRECTORY") is { } isolatedDirectory &&
            Path.IsPathFullyQualified(isolatedDirectory))
            directory = isolatedDirectory;
        return WindowsRefreshTokenStore.Open(directory, clientProfile);
    }

    private async Task RunCommandsAsync()
    {
        using var transport = new ApiTransport(clientProfile.Authority, cancellationToken =>
            (session ?? throw new ReauthenticationRequiredException()).GetAccessTokenAsync(cancellationToken),
            TimeSpan.FromSeconds(10));
        var api = new ApiClient(transport);
        await ExecuteSafelyAsync(() => SignInAsync(api, resume: true));
        Console.WriteLine("Enter help for commands.");
        while (true)
        {
            Console.WriteLine("Ready.");
            var line = await Console.In.ReadLineAsync();
            if (line is null || line.Trim() == "exit")
                return;

            var arguments = line.TrimStart().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (arguments.Length == 0)
                continue;

            var command = arguments[0];
            var value = arguments.Length == 2 ? arguments[1].TrimStart() : "";
            await ExecuteSafelyAsync(() => ExecuteAsync(api, command, value), isMutation: command is "save" or "delete");
        }
    }

    private async Task SignInAsync(ApiClient api, bool resume = false)
    {
        session?.Clear();
        session = null;
        subject = null;
        pendingRefreshToken = null;
        pendingResume = false;
        lastViewed = null;
        TokenSet? tokens = null;
        if (resume)
        {
            try
            {
                if (store?.Read() is { } refreshToken)
                {
                    tokens = await NativeAuthorization.RotateAsync(http, clientProfile, refreshToken, store);
                    pendingResume = true;
                }
            }
            catch (Exception exception) when (exception is ReauthenticationRequiredException or CryptographicException)
            {
                store?.Clear();
            }
        }

        if (tokens is null)
        {
            store?.Clear();
            tokens = await NativeAuthorization.SignInAsync(http, clientProfile);
            pendingRefreshToken = tokens.RefreshToken;
        }

        session = new RefreshSession(tokens, async previous =>
        {
            var persist = subject is not null || pendingResume;
            var replacement = await NativeAuthorization.RotateAsync(http, clientProfile, previous, persist ? store : null);
            if (!persist)
                pendingRefreshToken = replacement.RefreshToken;
            return replacement;
        });
        await VerifyProfileAsync(api);
    }

    private async Task VerifyProfileAsync(ApiClient api)
    {
        var profile = await api.GetMeAsync();
        if (pendingResume && !string.Equals(store?.SelectedSubject, profile.Subject, StringComparison.Ordinal))
        {
            ClearAuthorization();
            throw new ReauthenticationRequiredException();
        }

        if (!string.Equals(draftOwner, profile.Subject, StringComparison.Ordinal))
            ResetDraft();
        if (pendingRefreshToken is { } refreshToken)
            store?.Save(refreshToken, profile.Subject);
        pendingRefreshToken = null;
        subject = profile.Subject;
        if (pendingResume)
            Console.WriteLine("Stored session resumed.");
        pendingResume = false;
        Console.WriteLine($"Signed in {profile.Subject} {JsonSerializer.Serialize(profile.DisplayName)}");
    }

    private async Task ExecuteAsync(ApiClient api, string command, string value)
    {
        switch (command)
        {
            case "help":
                Console.WriteLine("""
                    list [skip] [take]   show <id>         edit <id>
                    new                  draft             discard
                    set code|name|note|active <value>       clear-note
                    save                 rebase            delete <id> [version]
                    sessions             revoke <id>       logout
                    logout-all           refresh           signin
                    exit
                    """);
                break;
            case "signin":
                if (session is not null && subject is null)
                    await VerifyProfileAsync(api);
                else
                    await SignInAsync(api);
                break;
            case "logout":
            case "logout-all":
                await LogoutAsync(api, all: command == "logout-all");
                break;
            default:
                await ExecuteSignedInAsync(api, RequireSubject(), command, value);
                break;
        }
    }

    private async Task ExecuteSignedInAsync(ApiClient api, string owner, string command, string value)
    {
        if ((command is "new" or "edit") && draft?.HasChanges == true)
            throw new CommandInputException("The current Warehouse draft has unsaved changes. Use discard to replace it, or save to keep the changes.");

        switch (command)
        {
            case "list":
                await ListAsync(api, value);
                break;
            case "show":
            case "edit":
                var row = (await api.WarehouseRetrieveAsync(new() { EntityId = ParseId(value) })).Entity;
                lastViewed = row;
                PrintRow(row);
                if (command == "edit")
                {
                    draft = new WarehouseDraft { EntityId = row.WarehouseId, Version = row.Version };
                    draftOwner = owner;
                }
                break;
            case "new":
                draft = new WarehouseDraft();
                draftOwner = owner;
                break;
            case "draft":
                var current = RequireDraft();
                Console.WriteLine($"Draft {current.EntityId?.ToString("D") ?? "new"} {JsonSerializer.Serialize(current.Fields)}");
                break;
            case "discard":
                ResetDraft();
                break;
            case "set":
                RequireDraft().Set(value);
                break;
            case "clear-note":
                RequireDraft().ClearNote();
                break;
            case "save":
                await SaveAsync(api, RequireDraft());
                break;
            case "rebase":
                var existing = RequireDraft();
                if (existing.EntityId is null || lastViewed?.WarehouseId != existing.EntityId)
                    throw new CommandInputException("Use show to review the draft's current Warehouse record before rebasing.");
                existing.Version = lastViewed.Version;
                Console.WriteLine($"Draft rebased to {existing.Version:D}.");
                break;
            case "delete":
                await DeleteAsync(api, value);
                break;
            case "sessions":
                foreach (var entry in (await api.ListSessionsAsync()).Entities)
                    Console.WriteLine($"Session {entry.SessionId:D} {(entry.IsCurrent ? "Current" : "Other")} {entry.ClientId}");
                break;
            case "revoke":
                var id = ParseId(value);
                if ((await api.ListSessionsAsync()).Entities.Any(entry => entry.SessionId == id && entry.IsCurrent))
                    await LogoutAsync(api, all: false, currentId: id);
                else
                {
                    await api.RevokeSessionAsync(new() { SessionId = id });
                    Console.WriteLine($"Revoked {id:D}.");
                }
                break;
            case "refresh":
                await RefreshAsync(session ?? throw new ReauthenticationRequiredException());
                break;
            default:
                throw new CommandInputException("Unknown command. Enter help for commands.");
        }
    }

    private static async Task ListAsync(ApiClient api, string value)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 2)
            throw new CommandInputException("Use list [skip] [take].");

        var skip = parts.Length == 0 ? 0 : ParseNumber(parts[0]);
        var take = parts.Length < 2 ? 50 : ParseNumber(parts[1]);
        var page = await api.WarehouseListAsync(new()
        {
            Skip = skip,
            Take = take,
            ExcludeTotalCount = false,
            Sort = new[] { "Code" }
        });
        Console.WriteLine($"List Skip {page.Skip} Take {page.Take} Total {page.TotalCount}");
        foreach (var row in page.Entities)
            PrintRow(row);
    }

    private async Task SaveAsync(ApiClient api, WarehouseDraft pending)
    {
        WarehouseSaveResponse saved;
        if (pending.EntityId is { } id)
        {
            saved = await api.WarehouseUpdateAsync(new()
            {
                EntityId = id,
                Version = pending.Version,
                Entity = pending.Fields
            });
            Console.WriteLine($"Updated {saved.EntityId:D} Version {saved.Version:D}");
        }
        else
        {
            saved = await api.WarehouseCreateAsync(new() { Entity = pending.CreateEntity() });
            Console.WriteLine($"Created {saved.EntityId:D} Version {saved.Version:D}");
        }

        // Read the committed projection explicitly via show. A read failure must not hide a write ACK.
        lastViewed = null;
        ResetDraft();
    }

    private async Task DeleteAsync(ApiClient api, string value)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 2)
            throw new CommandInputException("Use delete <id> [version].");
        var id = ParseId(parts[0]);
        if (parts.Length == 1 && lastViewed?.WarehouseId != id)
            throw new CommandInputException("Use show to confirm the Warehouse record, or pass its version explicitly.");
        var version = parts.Length == 2 ? ParseId(parts[1]) : lastViewed!.Version;
        await api.WarehouseDeleteAsync(new() { EntityId = id, Version = version });
        if (lastViewed?.WarehouseId == id)
            lastViewed = null;
        if (draft?.EntityId == id)
            ResetDraft();
        Console.WriteLine($"Deleted {id:D}");
    }

    private async Task LogoutAsync(ApiClient api, bool all, Guid? currentId = null)
    {
        var confirmed = false;
        try
        {
            if (all)
                await api.RevokeAllSessionsAsync(new());
            else
            {
                var id = currentId ?? (await api.ListSessionsAsync()).Entities.Single(entry => entry.IsCurrent).SessionId;
                await api.RevokeSessionAsync(new() { SessionId = id });
            }
            confirmed = true;
        }
        catch (Exception exception) when (exception is ApiError or ApiProtocolError or HttpRequestException or
            OperationCanceledException or ReauthenticationRequiredException or InvalidOperationException)
        {
            // A remote error never prevents signing out locally.
        }
        finally
        {
            ClearAuthorization();
            ResetDraft();
        }
        Console.WriteLine(confirmed ? "Signed out. Server revocation confirmed." : "Signed out. Server revocation unconfirmed.");
    }

    private static async Task RefreshAsync(RefreshSession session)
    {
        var first = session.RefreshAccessTokenAsync().AsTask();
        var second = session.RefreshAccessTokenAsync().AsTask();
        var tokens = await Task.WhenAll(first, second);
        if (!string.Equals(tokens[0], tokens[1], StringComparison.Ordinal))
            throw new ReauthenticationRequiredException();
        Console.WriteLine("Refresh succeeded.");
    }

    private async Task ExecuteSafelyAsync(Func<Task> execute, bool isMutation = false)
    {
        try
        {
            await execute();
        }
        catch (CommandInputException exception)
        {
            Console.WriteLine(exception.Message);
        }
        catch (NativeAuthorizationException exception)
        {
            Console.WriteLine(exception.Message);
        }
        catch (ApiError error)
        {
            PrintApiError(error, isMutation);
        }
        catch (OAuthAuthorityUnavailableException)
        {
            ClearAuthorization();
            Console.WriteLine("The authorization authority is temporarily unavailable. Enter signin when it recovers.");
        }
        catch (ReauthenticationRequiredException)
        {
            ClearAuthorization();
            Console.WriteLine("Sign in again.");
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or ApiProtocolError)
        {
            if (isMutation)
                PrintUnknownOutcome();
            else
                Console.WriteLine("Could not read a response. Check the connection and try again.");
            if (session is not null && subject is null)
                Console.WriteLine("Enter signin to verify the pending session.");
        }
    }

    private void PrintApiError(ApiError error, bool isMutation)
    {
        var status = (int)error.Status;
        var code = error.ServiceError?.Code;
        if (code is null || code.Length is < 1 or > 64 || !code.All(char.IsAsciiLetterOrDigit))
            code = "Unknown";
        Console.WriteLine($"Error {status} {code}");
        switch (error.Status)
        {
            case HttpStatusCode.Unauthorized:
                ClearAuthorization();
                Console.WriteLine("Sign in again.");
                break;
            case HttpStatusCode.Forbidden:
                Console.WriteLine("The server denied this operation for this account.");
                break;
            case HttpStatusCode.ServiceUnavailable when code == "SecurityAuthorityUnavailable":
                Console.WriteLine("The server could not verify security state. Try again when the service is available.");
                if (session is not null && subject is null)
                    Console.WriteLine("Enter signin to verify the pending session.");
                break;
            case HttpStatusCode.Conflict when code == "WarehouseVersionConflict":
                lastViewed = null;
                Console.WriteLine("Warehouse changed. Use show to review the saved record, then rebase the draft if appropriate.");
                break;
            case HttpStatusCode.Conflict when code == "DuplicateWarehouseCode":
                Console.WriteLine("Choose a different Warehouse code and update the draft.");
                break;
            case HttpStatusCode.BadRequest:
            case HttpStatusCode.RequestEntityTooLarge:
                Console.WriteLine("Check the Warehouse fields or list limits and correct the request.");
                break;
            case HttpStatusCode.NotFound:
                Console.WriteLine("The record or session is unavailable to this account.");
                break;
            default:
                if (isMutation && (status >= 500 || status is >= 300 and < 400 || error.Status == HttpStatusCode.RequestTimeout))
                    PrintUnknownOutcome();
                break;
        }
    }

    private static void PrintUnknownOutcome() =>
        Console.WriteLine("Warehouse change result is unknown. Use list or show to check the saved state before submitting another change.");

    private void ClearAuthorization()
    {
        session?.Clear();
        session = null;
        subject = null;
        pendingRefreshToken = null;
        pendingResume = false;
        lastViewed = null;
        store?.Clear();
    }

    private void ResetDraft()
    {
        draft = null;
        draftOwner = null;
    }

    private string RequireSubject() => subject ?? throw new CommandInputException("Sign in again.");

    private WarehouseDraft RequireDraft() =>
        draft ?? throw new CommandInputException("Use new or edit to open a draft.");

    private static void PrintRow(WarehouseRow row)
    {
        var displayed = new { row.WarehouseId, row.Code, row.Name, row.Note, row.IsActive, row.Version };
        Console.WriteLine($"Warehouse {row.WarehouseId:D} Version {row.Version:D} {JsonSerializer.Serialize(displayed)}");
    }

    private static Guid ParseId(string input) => Guid.TryParseExact(input, "D", out var id) && id != Guid.Empty
        ? id : throw new CommandInputException("Enter a Warehouse, session or version ID in GUID format.");

    private static int ParseNumber(string value) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? number : throw new CommandInputException("Enter a whole number for skip and take.");

    private sealed class WarehouseDraft
    {
        private static readonly WarehouseUpdateEntity EmptyFields = new();

        public Guid? EntityId { get; init; }
        public Guid Version { get; set; }
        public WarehouseUpdateEntity Fields { get; private set; } = EmptyFields;
        public bool HasChanges => Fields != EmptyFields;

        public WarehouseCreateEntity CreateEntity() => new()
        {
            Code = Fields.Code ?? throw new CommandInputException("Set a Warehouse code."),
            Name = Fields.Name ?? throw new CommandInputException("Set a Warehouse name."),
            IsActive = Fields.IsActive,
            Note = Fields.Note
        };

        public void ClearNote() => Fields = Fields with { Note = new Optional<string?>(null) };

        public void Set(string input)
        {
            var parts = input.Split(' ', 2);
            var value = parts.Length == 2 ? parts[1] : "";
            Fields = parts[0] switch
            {
                "code" => Fields with { Code = value },
                "name" => Fields with { Name = value },
                "note" => Fields with { Note = value },
                "active" when bool.TryParse(value, out var isActive) => Fields with { IsActive = isActive },
                _ => throw new CommandInputException("Use set code|name|note <value> or set active true|false.")
            };
        }
    }

    private sealed class CommandInputException(string message) : Exception(message);
}
