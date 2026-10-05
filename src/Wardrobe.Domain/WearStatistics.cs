namespace Wardrobe.Domain;

public static class WearStatistics
{
    public static WearStats Calculate(decimal? price, IEnumerable<WearEntry> history)
    {
        var dates = history.Select(x => x.Date).Distinct().ToArray();
        return new(dates.Length, dates.Length == 0 ? null : dates.Max(),
            price is null || dates.Length == 0 ? null : price / dates.Length);
    }
}
