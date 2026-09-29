using Xunit;
using YamlDotNet.RepresentationModel;

namespace Wardrobe.Api.Tests;

public sealed class DeploymentConfigurationTests
{
    [Fact]
    public void RenderBlueprintBuildsTheExistingDockerImageAndUsesTheApiHealthCheck()
    {
        var service = ReadRenderService();

        Assert.Equal("web", Scalar(service, "type"));
        Assert.Equal("docker", Scalar(service, "runtime"));
        Assert.Equal("deploy/oracle-free/Dockerfile", Scalar(service, "dockerfilePath"));
        Assert.True(File.Exists(Path.Combine(FindRepositoryRoot(), "deploy", "oracle-free", "Dockerfile")));
        Assert.Equal(".", Scalar(service, "dockerContext"));
        Assert.Equal("/health", Scalar(service, "healthCheckPath"));
        Assert.Equal("8080", Scalar(ReadEnvironmentVariables(service)["PORT"], "value"));
    }

    [Fact]
    public void RenderBlueprintKeepsMigrationsDisabledAndUsesRemoteStorage()
    {
        var service = ReadRenderService();
        var envVars = ReadEnvironmentVariables(service);

        Assert.Equal("false", Scalar(envVars["Database__ApplyMigrationsOnStart"], "value"));
        Assert.Equal("PostgreSql", Scalar(envVars["Database__Provider"], "value"));
        Assert.Equal("S3", Scalar(envVars["Storage__Provider"], "value"));
        Assert.DoesNotContain(service.Children.Keys.OfType<YamlScalarNode>(), node => node.Value == "disk");
    }

    [Fact]
    public void RenderBlueprintPromptsForEveryCredentialInsteadOfCommittingItsValue()
    {
        var envVars = ReadEnvironmentVariables(ReadRenderService());
        var secretKeys = new[]
        {
            "ConnectionStrings__Wardrobe",
            "Security__BootstrapTokenHash",
            "Storage__S3__Bucket",
            "Storage__S3__Region",
            "Storage__S3__ServiceUrl",
            "AWS_ACCESS_KEY_ID",
            "AWS_SECRET_ACCESS_KEY",
            "Passkeys__Domain",
            "Passkeys__Origin",
        };

        foreach (var key in secretKeys)
        {
            Assert.True(envVars.ContainsKey(key), $"Missing Render environment variable: {key}");
            Assert.Equal("false", Scalar(envVars[key], "sync"));
            Assert.DoesNotContain(
                envVars[key].Children.Keys.OfType<YamlScalarNode>(),
                node => node.Value == "value");
        }
    }

    [Fact]
    public void VercelWorkflowDeploysOnlyProductionFromMasterOrManualDispatch()
    {
        var yaml = new YamlStream();
        using var reader = File.OpenText(Path.Combine(FindRepositoryRoot(), ".github", "workflows", "vercel-deploy.yml"));
        yaml.Load(reader);
        var root = (YamlMappingNode)yaml.Documents[0].RootNode;
        var triggers = (YamlMappingNode)root[new YamlScalarNode("on")];
        var push = (YamlMappingNode)triggers[new YamlScalarNode("push")];
        var branches = (YamlSequenceNode)push[new YamlScalarNode("branches")];
        var jobs = (YamlMappingNode)root[new YamlScalarNode("jobs")];
        var deploy = (YamlMappingNode)jobs[new YamlScalarNode("deploy")];
        var jobEnvironment = (YamlMappingNode)deploy[new YamlScalarNode("env")];
        var steps = (YamlSequenceNode)deploy[new YamlScalarNode("steps")];
        var link = steps.Children
            .Cast<YamlMappingNode>()
            .Single(step => Scalar(step, "name") == "Link existing Vercel project");
        var productionDeploy = steps.Children
            .Cast<YamlMappingNode>()
            .Single(step => Scalar(step, "name") == "Deploy to Vercel production");

        Assert.Equal("master", ((YamlScalarNode)branches.Children.Single()).Value);
        Assert.True(triggers.Children.ContainsKey(new YamlScalarNode("workflow_dispatch")));
        Assert.False(triggers.Children.ContainsKey(new YamlScalarNode("pull_request")));
        Assert.Equal("github.ref == 'refs/heads/master'", Scalar(deploy, "if"));
        Assert.Equal("${{ vars.WARDROBE_API_ORIGIN }}", Scalar(jobEnvironment, "WARDROBE_API_ORIGIN"));
        Assert.Equal(
            "${{ secrets.VERCEL_TOKEN }}",
            Scalar((YamlMappingNode)link[new YamlScalarNode("env")], "VERCEL_TOKEN"));
        Assert.Contains("vercel deploy --prod --prebuilt --yes", Scalar(productionDeploy, "run"), StringComparison.Ordinal);
        Assert.DoesNotContain("preview", Scalar(productionDeploy, "run"), StringComparison.OrdinalIgnoreCase);
    }

    private static YamlMappingNode ReadRenderService()
    {
        var yaml = new YamlStream();
        using var reader = File.OpenText(Path.Combine(FindRepositoryRoot(), "deploy", "render", "render.yaml"));
        yaml.Load(reader);
        var root = (YamlMappingNode)yaml.Documents[0].RootNode;
        var services = (YamlSequenceNode)root[new YamlScalarNode("services")];
        return (YamlMappingNode)services.Children.Single();
    }

    private static Dictionary<string, YamlMappingNode> ReadEnvironmentVariables(YamlMappingNode service)
    {
        var envVars = (YamlSequenceNode)service[new YamlScalarNode("envVars")];
        return envVars.Children
            .Cast<YamlMappingNode>()
            .ToDictionary(
                item => ((YamlScalarNode)item[new YamlScalarNode("key")]).Value!,
                item => item);
    }

    private static string Scalar(YamlMappingNode node, string key) =>
        ((YamlScalarNode)node[new YamlScalarNode(key)]).Value!;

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
