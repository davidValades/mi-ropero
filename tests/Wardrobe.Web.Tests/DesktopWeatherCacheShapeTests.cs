using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Persistence.Today;
using Xunit;
namespace Wardrobe.Web.Tests;
public sealed class DesktopWeatherCacheShapeTests
{
    [Theory]
    [InlineData("selection", "missing")] [InlineData("selection", "null")]
    [InlineData("selection.area", "missing")] [InlineData("selection.area", "null")]
    [InlineData("selection.area.cell", "missing")] [InlineData("selection.area.cell", "null")]
    [InlineData("selection.area.cell", "empty")] [InlineData("selection.area.cell", "latitude")]
    [InlineData("selection.area.cell", "longitude")]
    [InlineData("forecast.area", "missing")] [InlineData("forecast.area", "null")]
    [InlineData("forecast.area.cell", "missing")] [InlineData("forecast.area.cell", "null")]
    [InlineData("forecast.area.cell", "empty")] [InlineData("forecast.area.cell", "latitude")]
    [InlineData("forecast.area.cell", "longitude")]
    public async Task StructurallyIncompleteCachePreservesBytesAndCanBeReplaced(string property, string damage)
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-cache-shape-").FullName; var id = Guid.NewGuid();
        var area = new WeatherArea(new(40.4, -3.7), "Madrid");
        var record = new TodayWeatherRecord(1, id, 2, new(WeatherLocationMode.Manual, area),
            new(area, new(2026, 10, 7), "Europe/Madrid", DateTimeOffset.Parse("2026-10-07T10:00:00Z"), 21, 21, 17, 23, 0, 5, 0));
        var node = JsonSerializer.SerializeToNode(record, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        if (property.StartsWith("selection", StringComparison.Ordinal)) node["forecast"] = null;
        if (property == "forecast.area.cell" && damage is "empty" or "latitude" or "longitude")
            node["selection"]!["area"]!["cell"] = new JsonObject { ["latitude"] = damage == "latitude" ? 40.4 : 0, ["longitude"] = damage == "longitude" ? -3.7 : 0 };
        var parts = property.Split('.'); JsonObject parent = node;
        foreach (var part in parts.Take(parts.Length - 1)) parent = parent[part]!.AsObject();
        if (damage == "missing") parent.Remove(parts[^1]);
        else parent[parts[^1]] = damage switch { "null" => null, "empty" => new JsonObject(), "latitude" => new JsonObject { ["latitude"] = 40.4 }, _ => new JsonObject { ["longitude"] = -3.7 } };
        var file = Path.Combine(root, "today-weather.json"); File.WriteAllText(file, node.ToJsonString()); var before = File.ReadAllBytes(file);
        try
        {
            using var store = new FileTodayWeatherStore(root); var recovered = await store.ReadAsync(id, default);
            Assert.Equal(WeatherLocationMode.None, recovered.Selection.Mode); Assert.Null(recovered.Forecast); Assert.NotNull(store.ReadNotice);
            Assert.Equal(before, File.ReadAllBytes(file));
            var chosen = await store.ChangeSelectionAsync(id, recovered.Generation, new(WeatherLocationMode.Manual, area), default);
            Assert.Equal(new GeoCell(40.4, -3.7), chosen!.Selection.Area!.Cell); Assert.Null(chosen.Forecast);
        }
        finally { Directory.Delete(root, true); }
    }
    [Fact]
    public async Task ExplicitZeroCoordinatesRemainValidRatherThanBeingInferredFromMissingFields()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-explicit-zero-").FullName; var id = Guid.NewGuid();
        try
        {
            using var store = new FileTodayWeatherStore(root); var first = await store.ReadAsync(id, default);
            await store.ChangeSelectionAsync(id, first.Generation, new(WeatherLocationMode.Manual, new(new(0, 0), "Explicit zone")), default);
            Assert.Equal(new GeoCell(0, 0), (await store.ReadAsync(id, default)).Selection.Area!.Cell);
        }
        finally { Directory.Delete(root, true); }
    }
}
