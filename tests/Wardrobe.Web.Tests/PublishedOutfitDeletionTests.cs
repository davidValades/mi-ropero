using Microsoft.Playwright;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutfitDeletionRequiresConfirmationAndSurvivesOfflineReload(bool failDialogCleanup)
    {
        await WithEditorPage(async (page, context, host) =>
        {
            await OpenStyleCreator(page, host);
            await CompleteSlot(page, "creator", "Tops", "W005", "Cambiar parte de arriba");
            await CompleteSlot(page, "creator", "Footwear", "W003", "Cambiar calzado");
            await page.GetByLabel("Nombre del outfit").FillAsync("Para eliminar");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar outfit", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Status).GetByText("Outfit guardado", new() { Exact = false }).WaitForAsync();
            var outfit = Assert.Single(await ReadOutfits(page));
            await page.GotoAsync(host.Url + "/outfits");
            await page.Locator("#outfit-" + outfit.Id).ClickAsync();
            var dialog = page.GetByRole(AriaRole.Dialog);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Acciones del outfit", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Eliminar", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.GetByText("Las prendas y sus fotos se conservarán", new() { Exact = true })).ToBeVisibleAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator("#outfit-" + outfit.Id)).ToBeAttachedAsync();
            await page.WaitForFunctionAsync("!!navigator.serviceWorker.controller");
            await context.SetOfflineAsync(true);
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Acciones del outfit", Exact = true }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Eliminar", Exact = true }).ClickAsync();
            if (failDialogCleanup)
                await page.EvaluateAsync("() => { window.wardrobeUi.deactivateDialog = () => { throw new Error('fixture cleanup failure'); }; }");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Eliminar outfit", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("#outfit-" + outfit.Id)).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("#outfits-heading")).ToBeFocusedAsync();
            await page.ReloadAsync();
            await Assertions.Expect(page.GetByText("Tu primer outfit empieza con una prenda.", new() { Exact = true })).ToBeVisibleAsync();
            await context.SetOfflineAsync(false);
            await page.ReloadAsync();
            await page.GetByText("Al día", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(page.Locator("#outfit-" + outfit.Id)).ToHaveCountAsync(0);
        });
    }
}
