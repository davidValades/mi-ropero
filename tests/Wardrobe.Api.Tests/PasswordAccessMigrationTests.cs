using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Wardrobe.Api.Migrations;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class PasswordAccessMigrationTests
{
    [Theory]
    [InlineData("PasswordAccess")]
    [InlineData("Owners")]
    [InlineData("Devices")]
    [InlineData("PasskeyCredentials")]
    [InlineData("Sessions")]
    [InlineData("Pairings")]
    [InlineData("PasskeyCeremonies")]
    [InlineData("RecoveryCodes")]
    [InlineData("EntityStates")]
    [InlineData("EntityHistory")]
    [InlineData("SyncOperations")]
    [InlineData("SyncRevisions")]
    [InlineData("MediaObjects")]
    [InlineData("__EFMigrationsHistory")]
    public void PasswordAndExistingBackendTablesCannotBeAccessedViaPublicRoles(string table)
    {
        var migration = new AddPasswordAccess();
        var sql = string.Join("\n", migration.UpOperations.OfType<SqlOperation>().Select(operation => operation.Sql));
        Assert.Contains($"ALTER TABLE public.\"{table}\" ENABLE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);
        Assert.Contains($"REVOKE ALL ON public.\"{table}\" FROM PUBLIC", sql, StringComparison.Ordinal);
        Assert.Contains($"REVOKE ALL ON public.\"{table}\" FROM anon", sql, StringComparison.Ordinal);
        Assert.Contains($"REVOKE ALL ON public.\"{table}\" FROM authenticated", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DISABLE ROW LEVEL SECURITY", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PasswordMigrationContainsNoDefaultCredentialOrDestructiveDataChanges()
    {
        var operations = new AddPasswordAccess().UpOperations;
        var seed = Assert.Single(operations.OfType<InsertDataOperation>());
        Assert.Equal("PasswordAccess", seed.Table);
        Assert.Null(seed.Values[0, Array.IndexOf(seed.Columns, "PasswordHash")]);
        Assert.Empty(operations.OfType<DeleteDataOperation>());
        Assert.Empty(operations.OfType<DropTableOperation>());
        Assert.Empty(operations.OfType<UpdateDataOperation>());
    }
}
