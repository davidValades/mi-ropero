namespace Wardrobe.Today.Models;

public enum GeolocationProblem { Denied, Timeout, Unavailable, Unsupported, Invalid }
public sealed record GeoLocationResult(GeoCell? Cell, GeolocationProblem? Problem);
