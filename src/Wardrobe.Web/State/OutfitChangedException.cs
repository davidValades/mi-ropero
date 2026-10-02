namespace Wardrobe.Web.State;

public sealed class OutfitChangedException() : InvalidOperationException("Este outfit ha cambiado. Recarga la versión guardada o guarda tu borrador como copia.");
