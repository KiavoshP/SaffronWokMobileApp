using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Net.Http.Headers;

namespace SaffronWok.Api.Catalog;

internal static class CatalogCache
{
    public const string WebsiteCors = "public-catalog-website";
    private const string Policy = "catalog";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Register(IServiceCollection services) => services.AddOutputCache(options =>
    {
        options.SizeLimit = 16 * 1024 * 1024;
        options.MaximumBodySize = 512 * 1024;
        options.AddPolicy(Policy, policy => policy.Expire(TimeSpan.FromSeconds(30))
            .SetVaryByQuery("eventId").SetVaryByHeader("Origin").Tag(Policy));
    });

    public static RouteGroupBuilder CacheCatalog(this RouteGroupBuilder group)
    {
        group.CacheOutput(Policy);
        group.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (result is not IValueHttpResult { Value: { } value } ||
                result is not IStatusCodeHttpResult { StatusCode: StatusCodes.Status200OK })
                return result;

            var payload = JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), Json);
            var tag = new EntityTagHeaderValue($"\"{Convert.ToHexString(SHA256.HashData(payload))}\"");
            context.HttpContext.Response.Headers.CacheControl = "public, max-age=0, must-revalidate";
            return Results.Bytes(payload, "application/json; charset=utf-8", entityTag: tag);
        });
        return group;
    }
}
