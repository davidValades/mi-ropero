using Amazon;
using Microsoft.Extensions.Configuration;
using Wardrobe.Api.Storage;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class S3ClientConfigurationFactoryTests
{
    [Fact]
    public void CustomServiceUrlEnablesPathStyleAndUsesConfiguredRegion()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Storage:S3:Region"] = "eu-west-1",
            ["Storage:S3:ServiceUrl"] = "https://project.storage.supabase.co/storage/v1/s3"
        });

        var result = S3ClientConfigurationFactory.Create(configuration);

        Assert.Equal("https://project.storage.supabase.co/storage/v1/s3", result.ServiceURL);
        Assert.True(result.ForcePathStyle);
        Assert.Equal("eu-west-1", result.AuthenticationRegion);
    }

    [Fact]
    public void MissingCustomServiceUrlLeavesAwsEndpointAndPathStyleDefaultsUnchanged()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Storage:S3:Region"] = "us-west-2"
        });

        var result = S3ClientConfigurationFactory.Create(configuration);

        Assert.Null(result.ServiceURL);
        Assert.False(result.ForcePathStyle);
        Assert.Same(RegionEndpoint.USWest2, result.RegionEndpoint);
    }

    [Theory]
    [InlineData("http://project.storage.supabase.co/storage/v1/s3")]
    [InlineData("not a url")]
    [InlineData("https://user:password@project.storage.supabase.co/storage/v1/s3")]
    [InlineData("https://project.storage.supabase.co/storage/v1/s3?token=secret")]
    [InlineData("https://project.storage.supabase.co/storage/v1/s3#fragment")]
    public void CustomServiceUrlMustBeAnAbsoluteHttpsUrl(string serviceUrl)
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Storage:S3:ServiceUrl"] = serviceUrl
        });

        Assert.Throws<InvalidOperationException>(() => S3ClientConfigurationFactory.Create(configuration));
    }

    private static IConfiguration BuildConfiguration(IDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
