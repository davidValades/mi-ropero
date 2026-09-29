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
            if (!Uri.TryCreate(serviceUrl, UriKind.Absolute, out var endpoint) ||
                endpoint.Scheme != Uri.UriSchemeHttps ||
                string.IsNullOrWhiteSpace(endpoint.Host) ||
                endpoint.UserInfo.Length > 0 ||
                endpoint.Query.Length > 0 ||
                endpoint.Fragment.Length > 0)
            {
                throw new InvalidOperationException("Storage:S3:ServiceUrl must be an absolute HTTPS URL without credentials, query, or fragment.");
            }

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
