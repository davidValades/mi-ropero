using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task HomeCanCompleteAnOutfitWithOneOrTwoChosenGarments()
    {
        await WithHoyPage(async (page, _, _, _) =>
        {
            var ideas = page.Locator("[data-today-outfit]");
            var picker = page.Locator("#today-fixed-picker");
            await Assertions.Expect(ideas.First).ToBeVisibleAsync();
            await OpenPickerAsync();
            await picker.Locator("#today-pick-W004").ClickAsync();
            await ApplyAsync("W004");

            await OpenPickerAsync();
            await picker.Locator("#today-pick-W002").ClickAsync();
            await picker.Locator("#today-pick-W003").ClickAsync();
            await Assertions.Expect(picker.GetByRole(AriaRole.Status)).ToHaveTextAsync("Puedes elegir hasta dos prendas.");
            await ApplyAsync("W002", "W004");

            await page.GetByRole(AriaRole.Button, new() { Name = "Arreglado", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("No encontramos un conjunto para estas prendas.", new() { Exact = false })).ToBeVisibleAsync();
            await Assertions.Expect(ideas).ToHaveCountAsync(0);

            await page.GetByRole(AriaRole.Button, new() { Name = "Quitar selección", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Diario", Exact = true }).ClickAsync();
            await Assertions.Expect(ideas.First).ToBeVisibleAsync();

            async Task OpenPickerAsync()
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "Elegir prendas", Exact = true }).ClickAsync();
                await picker.GetByRole(AriaRole.Button, new() { Name = "Ver todo", Exact = true }).ClickAsync();
            }

            async Task ApplyAsync(params string[] expected)
            {
                await picker.GetByRole(AriaRole.Button, new() { Name = "Ver combinaciones", Exact = true }).ClickAsync();
                await Assertions.Expect(picker).ToHaveCountAsync(0);
                await Assertions.Expect(ideas.First).ToBeVisibleAsync();
                var sets = await ideas.EvaluateAllAsync<string[]>("cards => cards.map(card => card.dataset.itemIds)");
                Assert.All(sets, ids => Assert.All(expected, item => Assert.Contains(item, ids.Split('|'))));
            }
        }, touch: true);
    }
}
