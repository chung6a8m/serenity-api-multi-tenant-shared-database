using SerenityApi.Administration;

namespace SerenityApi.Authentication;

public sealed class AccountSecurityStore(ISqlConnections connections)
{
    public async Task<long?> GetActiveRevisionAsync(int userId, CancellationToken cancellationToken)
    {
        using var connection = connections.NewFor<UserRow>();
        return (await SqlMapper.QueryAsync<long?>(connection, """
            SELECT SecurityRevision FROM dbo.Users WHERE UserId = @userId AND IsActive = 1
            """, new { userId }, cancellationToken: cancellationToken)).SingleOrDefault();
    }

    public long? RevokeAll(int userId, long? expectedRevision = null)
    {
        using var connection = connections.NewFor<UserRow>();
        using var unitOfWork = new UnitOfWork(connection);
        var revision = SqlMapper.Query<long?>(connection, """
            DECLARE @revision TABLE (Value bigint NOT NULL);
            UPDATE dbo.Users SET SecurityRevision = SecurityRevision + 1
                OUTPUT inserted.SecurityRevision INTO @revision
                WHERE UserId = @userId AND IsActive = 1
                    AND (@expectedRevision IS NULL OR SecurityRevision = @expectedRevision);
            SELECT Value FROM @revision;
            """, new { userId, expectedRevision }).SingleOrDefault();
        if (revision.HasValue)
            unitOfWork.Commit();

        return revision;
    }

    internal async Task<AccountTokenRevocation[]> GetPendingAsync(CancellationToken cancellationToken)
    {
        using var connection = connections.NewFor<UserRow>();
        return (await SqlMapper.QueryAsync<AccountTokenRevocation>(connection, """
            SELECT TOP (50) UserId, SecurityRevision FROM dbo.AccountTokenRevocations
            WHERE CompletedAt IS NULL ORDER BY Attempts, CreatedAt, UserId, SecurityRevision
            """, cancellationToken: cancellationToken)).ToArray();
    }

    internal async Task<bool> StartAttemptAsync(AccountTokenRevocation work, CancellationToken cancellationToken)
    {
        using var connection = connections.NewFor<UserRow>();
        return await SqlMapper.ExecuteAsync(connection, """
            UPDATE dbo.AccountTokenRevocations SET Attempts = Attempts + 1
            WHERE UserId = @UserId AND SecurityRevision = @SecurityRevision AND CompletedAt IS NULL
            """, work, cancellationToken: cancellationToken) == 1;
    }

    internal async Task CompleteAsync(AccountTokenRevocation work, CancellationToken cancellationToken)
    {
        using var connection = connections.NewFor<UserRow>();
        await SqlMapper.ExecuteAsync(connection, """
            UPDATE dbo.AccountTokenRevocations SET CompletedAt = SYSUTCDATETIME()
            WHERE UserId = @UserId AND SecurityRevision = @SecurityRevision AND CompletedAt IS NULL
            """, work, cancellationToken: cancellationToken);
    }
}

internal readonly record struct AccountTokenRevocation(int UserId, long SecurityRevision);
