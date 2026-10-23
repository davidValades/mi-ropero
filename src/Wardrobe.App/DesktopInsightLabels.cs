using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Media;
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
        var prepared = false;
        var running = false;
        var generation = 0;
        void Arm(object? sender, EventArgs args)
        {
            if (prepared || !element.IsLoaded) return;
            element.LayoutUpdated -= TryStart;
            element.LayoutUpdated += TryStart;
            TryStart(sender, args);
        }
        async void TryStart(object? sender, EventArgs args)
        {
            if (prepared || running || !element.IsLoaded || !element.IsVisible || !WithinViewport(element)) return;
            running = true;
            var lease = generation;
            element.LayoutUpdated -= TryStart;
            using var presentation = PhotoBatch.Prepare(element);
            try
            {
                // The operation belongs to this load, not to a later restoration of the same view.
                var operation = element.Dispatcher.InvokeAsync(async () =>
                {
                    if (!element.IsLoaded || !element.IsVisible || lease != generation) return null;
                    return await row.PrepareThumbnailPresentationAsync();
                }, DispatcherPriority.ContextIdle);
                var result = await operation.Task.Unwrap();
                if (result is not null && element.IsLoaded && lease == generation)
                { row.ApplyPhotoPresentation(result); prepared = true; completion.TrySetResult(true); }
            }
            catch (Exception ex)
            {
                const string notice = "Foto no disponible. No se pudo preparar la imagen; vuelve a abrir la ficha para reintentar.";
                row.ApplyPhotoPresentation(new(null, notice, []));
                error.Text = notice; error.Visibility = Visibility.Visible;
                prepared = true;
                System.Diagnostics.Trace.TraceError("Photo preparation failed for {0}: {1}", row.Item.Id, ex);
                completion.TrySetResult(false);
            }
            finally { running = false; if (!prepared && element.IsLoaded) Arm(null, EventArgs.Empty); }
        }
        element.Loaded += Arm;
        element.Unloaded += (_, _) => { generation++; element.LayoutUpdated -= TryStart; completion.TrySetResult(false); };
        return completion.Task;
    }

    internal static bool WithinViewport(FrameworkElement element)
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ScrollViewer scroll || scroll.ActualWidth <= 0 || scroll.ActualHeight <= 0) continue;
            // A cold Image has zero render bounds at the centre of its arranged
            // frame. Use that frame so a partially visible photo still joins the batch.
            var bounds = element is Image && VisualTreeHelper.GetParent(element) is Visual imageParent
                ? imageParent.TransformToAncestor(scroll).TransformBounds(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(element))
                : element.TransformToAncestor(scroll).TransformBounds(new Rect(element.RenderSize));
            if (!bounds.IntersectsWith(new Rect(0, 0, scroll.ActualWidth, scroll.ActualHeight))) return false;
        }
        return true;
    }
}
