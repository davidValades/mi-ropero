using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using Wardrobe.Domain;

namespace Wardrobe.App;

public static class DesktopInsightLabels
{
    public static string Role(OutfitSlot slot) => slot switch
    {
        OutfitSlot.Base => "Parte de arriba", OutfitSlot.MidLayer => "Jersey / sudadera",
        OutfitSlot.Bottoms => "Pantalón / short", OutfitSlot.Footwear => "Calzado", _ => "Chaqueta"
    };
    public static string Impact(GapImpact impact) =>
        $"{impact.Classification switch { GapImpactClassification.Essential => "esencial", GapImpactClassification.Versatile => "versátil", _ => "prescindible" }} · {impact.VerifiedCombinationCount} combinaciones comprobadas · {impact.CoveredGarmentCount} prendas propias. " +
        (impact.Classification switch { GapImpactClassification.Essential => "Completa un tipo de prenda compatible que falta.", GapImpactClassification.Versatile => "Comprobada en al menos 3 combinaciones con 4 prendas propias.", _ => "Con los ejemplos comprobados, puedes priorizar lo que ya tienes." });
    public static string Field(string field) => field switch
    {
        nameof(ClothingItem.Colors) => "Color", nameof(ClothingItem.StyleProfile) => "Estilo",
        nameof(ClothingItem.Season) => "Temporada", nameof(ClothingItem.Uses) => "Ocasiones",
        nameof(ClothingItem.Price) => "Precio", nameof(ClothingItem.Materials) => "Materiales", _ => "Datos"
    };
}

internal static class DeferredPhotos
{
    public static Task<bool> Attach(FrameworkElement element, ItemRow row)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new(0, 4, 0, 4) };
        if (element is Panel panel) panel.Children.Add(error);
        else if (element is ContentControl { Content: Panel body }) body.Children.Add(error);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(error, System.Windows.Automation.AutomationLiveSetting.Polite);
        RoutedEventHandler? loaded = null;
        loaded = async (_, _) =>
        {
            element.Loaded -= loaded;
            try
            {
                // Func<Task<bool>>, never an async-void dispatcher Action. Unwrap observes preparation faults.
                var operation = element.Dispatcher.InvokeAsync(async () =>
                {
                    if (!element.IsLoaded) return false;
                    await row.RefreshPhotoPresentationAsync();
                    return true;
                }, DispatcherPriority.ContextIdle);
                completion.TrySetResult(await operation.Task.Unwrap());
            }
            catch (Exception ex)
            {
                const string notice = "Foto no disponible. No se pudo preparar la imagen; vuelve a abrir la ficha para reintentar.";
                row.ApplyPhotoPresentation(new(null, notice, []));
                error.Text = notice; error.Visibility = Visibility.Visible;
                System.Diagnostics.Trace.TraceError("Photo preparation failed for {0}: {1}", row.Item.Id, ex);
                completion.TrySetResult(false);
            }
        };
        element.Loaded += loaded;
        return completion.Task;
    }
}
