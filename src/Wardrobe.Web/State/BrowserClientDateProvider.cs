using System.Globalization;
using Microsoft.JSInterop;

namespace Wardrobe.Web.State;
public sealed class BrowserClientDateProvider(IJSRuntime javascript) : IClientDateProvider
{
    public async Task<DateOnly> GetTodayAsync(CancellationToken cancellationToken) =>
        DateOnly.ParseExact(await javascript.InvokeAsync<string>("wardrobeUi.localDate", cancellationToken), "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
