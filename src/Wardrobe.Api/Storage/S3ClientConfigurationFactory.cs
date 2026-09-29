using Amazon;
using Amazon.S3;
using Microsoft.Extensions.Configuration;

namespace Wardrobe.Api.Storage;

public static class S3ClientConfigurationFactory
{
    public static AmazonS3Config Create(IConfiguration configuration)
    {
        var result = new AmazonS3Config();
        var region = configuration["Storage:S3:Region"];
        var serviceUrl = configuration["Storage:S3:ServiceUrl"];
        if (!string.IsNullOrWhiteSpace(serviceUrl))
        {
            result.ServiceURL = serviceUrl;
            result.ForcePathStyle = true;
            if (!string.IsNullOrWhiteSpace(region))
                result.AuthenticationRegion = region;
        }
        else if (!string.IsNullOrWhiteSpace(region))
            result.RegionEndpoint = RegionEndpoint.GetBySystemName(region);

        return result;
    }
}
