using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class RepositoryLayoutTests
{
    [Fact]
    public void ReadmeDocumentsTheCloudApiAndItsLocalStartupCommand()
    {
        var repositoryRoot = FindRepositoryRoot();
        var readme = File.ReadAllText(Path.Combine(repositoryRoot, "README.md"));

        Assert.True(File.Exists(Path.Combine(repositoryRoot, "src", "Wardrobe.Api", "Wardrobe.Api.csproj")));
        Assert.Contains("Wardrobe.Api", readme, StringComparison.Ordinal);
        Assert.Contains("dotnet run --project src/Wardrobe.Api/Wardrobe.Api.csproj", readme, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Wardrobe.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio Wardrobe.");
    }
}
