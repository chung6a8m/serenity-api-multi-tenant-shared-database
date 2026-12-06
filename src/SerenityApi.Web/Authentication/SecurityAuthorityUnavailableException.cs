using Microsoft.Data.SqlClient;

namespace SerenityApi.Authentication;

internal sealed class SecurityAuthorityUnavailableException(Exception cause)
    : Exception("The security authority is temporarily unavailable.", cause)
{
    internal static bool IsSqlFailure(Exception exception)
    {
        // EF Core can wrap a SQL connection failure in an InvalidOperationException.
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
            if (cause is SqlException)
                return true;

        return false;
    }

    internal static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception exception) when (IsSqlFailure(exception))
        {
            throw new SecurityAuthorityUnavailableException(exception);
        }
    }
}
