namespace Wardrobe.Today;
public interface IWeatherIdentity
{
    Task<Guid?> ReadProfileIdAsync(CancellationToken cancellationToken);
}
