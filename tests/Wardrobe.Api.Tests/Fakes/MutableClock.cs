using Wardrobe.Api.Application;

namespace Wardrobe.Api.Tests.Fakes;

internal sealed class MutableClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = utcNow;

    public void Advance(TimeSpan elapsed) => UtcNow = UtcNow.Add(elapsed);
}
