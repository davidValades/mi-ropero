using Wardrobe.Web.State;

namespace Wardrobe.Web.Tests.Fakes;
internal sealed class FakeClientDateProvider : IClientDateProvider
{
    public DateOnly Today { get; set; } = new(2026,10,5);
    public Task<DateOnly> GetTodayAsync(CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.FromResult(Today); }
}
