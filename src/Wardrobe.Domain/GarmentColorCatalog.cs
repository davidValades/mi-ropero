namespace Wardrobe.Domain;

public sealed record NamedGarmentColor(string Id, string Label, string Hex, ColorFamily Family);

/// <summary>Illustrative swatches, not measurements of a fabric. Stable families keep older clients compatible.</summary>
public static class GarmentColorCatalog
{
    public static IReadOnlyList<NamedGarmentColor> All { get; } = Array.AsReadOnly(new NamedGarmentColor[]
    {
        new("blanco", "Blanco", "#FAFAF7", ColorFamily.White),
        new("marfil", "Marfil", "#FFF8DC", ColorFamily.Cream),
        new("crema", "Crema", "#F1E7CC", ColorFamily.Cream),
        new("beige", "Beige", "#DCCCAD", ColorFamily.Beige),
        new("arena", "Arena", "#D6C4A1", ColorFamily.Beige),
        new("camel", "Camel", "#B58A5A", ColorFamily.Beige),
        new("topo", "Topo", "#A39485", ColorFamily.Beige),
        new("gris-claro", "Gris claro", "#D1D2D0", ColorFamily.Gray),
        new("gris-oscuro", "Gris oscuro", "#676B6B", ColorFamily.Gray),
        new("plata", "Plata", "#BFC2C4", ColorFamily.Gray),
        new("negro", "Negro", "#202322", ColorFamily.Black),
        new("amarillo-claro", "Amarillo claro", "#FFF49A", ColorFamily.Yellow),
        new("amarillo", "Amarillo", "#F4D62E", ColorFamily.Yellow),
        new("oro", "Oro", "#D8B43D", ColorFamily.Yellow),
        new("mostaza", "Mostaza", "#BB912B", ColorFamily.Mustard),
        new("naranja", "Naranja", "#E99532", ColorFamily.Orange),
        new("coral", "Coral", "#E78570", ColorFamily.Orange),
        new("terracota", "Terracota", "#B76B4B", ColorFamily.Terracotta),
        new("rojo", "Rojo", "#BD3F42", ColorFamily.Red),
        new("burdeos", "Burdeos", "#782D46", ColorFamily.Burgundy),
        new("rosa", "Rosa", "#E9ACBE", ColorFamily.Pink),
        new("fucsia", "Fucsia", "#CF5498", ColorFamily.Pink),
        new("magenta", "Magenta", "#AF468D", ColorFamily.Pink),
        new("verde-claro", "Verde claro", "#A9C79D", ColorFamily.Green),
        new("verde", "Verde", "#467750", ColorFamily.Green),
        new("oliva", "Oliva", "#81824A", ColorFamily.Green),
        new("oliva-oscuro", "Oliva oscuro", "#505D39", ColorFamily.Green),
        new("verde-azulado", "Verde azulado", "#377C78", ColorFamily.Green),
        new("caqui", "Caqui", "#99945D", ColorFamily.Green),
        new("azul-cielo", "Azul cielo", "#A2CCD9", ColorFamily.LightBlue),
        new("cian", "Cian", "#50B8C5", ColorFamily.LightBlue),
        new("azul", "Azul", "#4673AC", ColorFamily.Blue),
        new("azul-marino", "Azul marino", "#263C58", ColorFamily.Navy),
        new("lavanda", "Lavanda", "#C7BDDD", ColorFamily.Purple),
        new("violeta", "Violeta", "#82579C", ColorFamily.Purple),
        new("marron", "Marrón", "#996653", ColorFamily.Brown),
        new("marron-oscuro", "Marrón oscuro", "#5B4233", ColorFamily.Brown)
    });

    public static NamedGarmentColor Get(string id) => All.FirstOrDefault(x => x.Id == id)
        ?? throw new ArgumentException("Selecciona un color de la paleta.", nameof(id));
}
