using System.Windows;
using System.Windows.Threading;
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
    public static void Attach(FrameworkElement element, ItemRow row)
    {
        RoutedEventHandler? loaded = null;
        loaded = (_, _) =>
        {
            element.Loaded -= loaded;
            element.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(async () =>
            {
                if (element.IsLoaded) await row.RefreshPhotoPresentationAsync();
            }));
        };
        element.Loaded += loaded;
    }
}
