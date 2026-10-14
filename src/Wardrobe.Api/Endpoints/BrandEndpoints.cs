using Wardrobe.Api.Application;
using Wardrobe.Contracts;

namespace Wardrobe.Api.Endpoints;

public static class BrandEndpoints
{
    public static void MapBrandEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/brands");
        group.MapGet("/", async (HttpContext context, IBrandCatalogService service, CancellationToken ct) =>
            TypedResults.Ok(await service.GetAsync(context.GetDevicePrincipal().OwnerId, ct)))
            .WithName("GetBrandCatalog").WithSummary("Catálogo privado de marcas").Produces<BrandCatalogSnapshot>()
            .RequireDeviceSession();
        group.MapPost("/migration/preview", async (HttpContext context, IBrandMigrationService service, CancellationToken ct) =>
        {
            var report = await service.PreviewAsync(context.GetDevicePrincipal().OwnerId, ct);
            return TypedResults.Created($"/api/brands/migration/{report.Id:D}", report);
        }).WithName("PreviewBrandMigration").WithSummary("Revisar marcas sin modificar las prendas").RequireDeviceSession();
        group.MapGet("/migration/{id:guid}", async (Guid id, HttpContext context, IBrandMigrationService service, CancellationToken ct) =>
            TypedResults.Ok(await service.GetReportAsync(context.GetDevicePrincipal().OwnerId, id, ct)))
            .WithName("GetBrandMigration").RequireDeviceSession();
        group.MapPost("/migration/{id:guid}/apply", async (Guid id, HttpContext context, IBrandMigrationService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ApplyAsync(context.GetDevicePrincipal().OwnerId, id, ct)))
            .WithName("ApplyBrandMigration").WithSummary("Aplicar cambios seguros con respaldo del inventario").RequireDeviceSession();
    }
}
