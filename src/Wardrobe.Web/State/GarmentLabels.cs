using Wardrobe.Domain;

namespace Wardrobe.Web.State;
public static class GarmentLabels
{
    public static string Condition(Condition value) => value switch
    { Wardrobe.Domain.Condition.New => "Nueva", Wardrobe.Domain.Condition.LikeNew => "Como nueva", Wardrobe.Domain.Condition.Good => "Buen estado", Wardrobe.Domain.Condition.Worn => "Desgastada", Wardrobe.Domain.Condition.Damaged => "Dañada", _ => "Sin registrar" };
    public static string Availability(Availability value) => value switch
    { Wardrobe.Domain.Availability.Available => "Disponible", Wardrobe.Domain.Availability.Laundry => "En lavandería", Wardrobe.Domain.Availability.Repair => "En reparación", Wardrobe.Domain.Availability.Retired => "Retirada", _ => "Sin registrar" };
    public static string Sleeve(SleeveLength value) => value switch
    { SleeveLength.Short => "Manga corta", SleeveLength.Long => "Manga larga", SleeveLength.Sleeveless => "Sin mangas", _ => "Sin registrar" };
    public static string Photo(PhotoRole role) => role switch
    { PhotoRole.Front => "Frontal", PhotoRole.Back => "Trasera", PhotoRole.Label => "Etiqueta", _ => "Detalle" };
    public static string Family(ColorFamily family) => family switch
    {
        ColorFamily.Black => "Negro", ColorFamily.White => "Blanco", ColorFamily.Gray => "Gris", ColorFamily.Beige => "Beige",
        ColorFamily.Brown => "Marrón", ColorFamily.Navy => "Azul marino", ColorFamily.Blue => "Azul", ColorFamily.Green => "Verde",
        ColorFamily.Red => "Rojo", ColorFamily.Orange => "Naranja", ColorFamily.Yellow => "Amarillo", ColorFamily.Purple => "Violeta",
        ColorFamily.Pink => "Rosa", ColorFamily.Cream => "Crema", ColorFamily.LightBlue => "Azul claro", ColorFamily.Terracotta => "Terracota",
        ColorFamily.Mustard => "Mostaza", ColorFamily.Burgundy => "Burdeos", _ => "Sin registrar"
    };
}
