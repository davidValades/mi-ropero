namespace Wardrobe.Today.Models;

public sealed record CityChoice(string Id, string Name, string? Region, string Country, GeoCell Cell);
