using Npgsql;

namespace Wardrobe.Api.Application;

public sealed class SyncWriteContentionException(Exception innerException)
    : Exception("La sincronización debe reintentarse desde una nueva transacción.", innerException)
{
    internal static bool IsWriteContention(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres &&
                (postgres.SqlState is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected ||
                 postgres.SqlState == PostgresErrorCodes.UniqueViolation &&
                 postgres.ConstraintName is "PK_SyncRevisions" or "PK_EntityStates" or "PK_BrandKeys" or "PK_Brands" or "PK_OutfitPreferences"))
                return true;
        }
        return false;
    }
}
