using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class DesktopSyncDocumentationTests
{
    [Fact]
    public void RepositoryDocumentsVoluntaryMigrationAndNoDirectSqliteFileSync()
    {
        var root = FindRepositoryRoot();
        var readme = File.ReadAllText(Path.Combine(root, "README.md"));

        Assert.Contains("sincronización", readme, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no sincroniza directamente", readme, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(root, "docs", "desktop-sync-activation.md")));
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "README.md"))) return directory.FullName;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio para comprobar la documentación.");
    }
}
