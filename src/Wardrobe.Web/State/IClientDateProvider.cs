namespace Wardrobe.Web.State;
public interface IClientDateProvider
{
    Task<DateOnly> GetTodayAsync(CancellationToken cancellationToken);
}
