using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class TodayWeatherRulesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-05T12:00:00Z");
    private static readonly WeatherArea Area = new(new(40.4, -3.7), "Madrid");
    private static ForecastSnapshot Forecast(double? temperature = 20, double? apparent = null,
        double? min = null, double? rain = null, double? wind = null) =>
        new(Area, new(2026, 10, 5), "Europe/Madrid", Now, temperature, apparent, min, 26, 0, wind, rain);

    [Theory]
    [InlineData(11.99, ThermalBand.Cold)]
    [InlineData(12, ThermalBand.Cool)]
    [InlineData(19.99, ThermalBand.Cool)]
    [InlineData(20, ThermalBand.Mild)]
    [InlineData(26.99, ThermalBand.Mild)]
    [InlineData(27, ThermalBand.Hot)]
    public void ExactThermalBoundaries(double value, ThermalBand expected) =>
        Assert.Equal(expected, TodayWeatherRules.Classify(null, value));

    [Fact]
    public void ApparentWinsAndMissingRemainsUnknown()
    {
        Assert.Equal(ThermalBand.Cold, TodayWeatherRules.Classify(10, 30));
        Assert.Equal(ThermalBand.None, TodayWeatherRules.Classify(null, null));
        Assert.Equal(ThermalBand.None, TodayWeatherRules.Classify(double.NaN, double.PositiveInfinity));
    }

    [Fact]
    public void CacheCannotGuideAcrossDateZoneOrFuture()
    {
        var forecast = Forecast(); var day = new DateOnly(2026, 10, 5);
        Assert.True(TodayWeatherRules.CanReuseOnline(forecast, Area, day, Now.AddMinutes(30)));
        Assert.False(TodayWeatherRules.CanReuseOnline(forecast, Area, day, Now.AddMinutes(30.01)));
        Assert.True(TodayWeatherRules.CanGuideOutfits(forecast, Area, day, Now.AddHours(23), true));
        Assert.False(TodayWeatherRules.CanGuideOutfits(forecast, Area, day, Now.AddHours(24), true));
        Assert.False(TodayWeatherRules.CanGuideOutfits(forecast, Area, day, Now, false));
        Assert.False(TodayWeatherRules.CanGuideOutfits(forecast, Area, null, Now, true));
        Assert.False(TodayWeatherRules.CanGuideOutfits(forecast, Area, day.AddDays(1), Now, true));
        Assert.False(TodayWeatherRules.CanGuideOutfits(forecast, new(new(41, -3), "Otra"), day, Now, true));
        Assert.False(TodayWeatherRules.CanGuideOutfits(forecast, Area, day, Now.AddSeconds(-1), true));
    }

    [Fact]
    public void WarningsDoNotInventMissingValues()
    {
        var no = TodayWeatherRules.BuildContext(Forecast(min: 14, rain: 59.99, wind: 34.99), false);
        Assert.False(no.CoolLater); Assert.False(no.RainWarning); Assert.False(no.WindWarning);
        var yes = TodayWeatherRules.BuildContext(Forecast(min: 13.99, rain: 60, wind: 35), true);
        Assert.False(yes.CoolLater); Assert.True(yes.RainWarning); Assert.True(yes.WindWarning); Assert.True(yes.IsSaved);
        var missing = TodayWeatherRules.BuildContext(Forecast(null), false);
        Assert.Equal(ThermalBand.None, missing.Band); Assert.False(missing.RainWarning); Assert.False(missing.WindWarning);
        Assert.False(TodayWeatherRules.BuildContext(Forecast(30, min: 10), false).CoolLater);
    }
}
