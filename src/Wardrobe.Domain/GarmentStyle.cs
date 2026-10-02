namespace Wardrobe.Domain;

public enum GarmentStyleProfile
{
    Unknown = 0,
    Training = 1,
    Casual = 2,
    SmartCasual = 3,
    Dress = 4,
    Beach = 5
}

public static class GarmentStyle
{
    public static string Label(GarmentStyleProfile profile) => profile switch
    {
        GarmentStyleProfile.Unknown => "Sin revisar",
        GarmentStyleProfile.Training => "Deportivo · entrenamiento",
        GarmentStyleProfile.Casual => "Casual · urbano",
        GarmentStyleProfile.SmartCasual => "Casual arreglado",
        GarmentStyleProfile.Dress => "De vestir",
        GarmentStyleProfile.Beach => "Playa",
        _ => throw new ArgumentOutOfRangeException(nameof(profile))
    };
}
