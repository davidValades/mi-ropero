namespace Wardrobe.Web.State;

public sealed class GarmentChangedException() : InvalidOperationException("La prenda ha cambiado. Revisa la ficha actual antes de guardar.");
