using Wardrobe.Domain;

namespace Wardrobe.Persistence;

public sealed record SeedItem(string Id, string Category, string? Brand, string Description);

public static class WardrobeSeedData
{
    public static IReadOnlyList<SeedItem> Items { get; } =
    [
        new("W001", "Camiseta", "Scalpers", "Blanca/crema con logo pequeño"),
        new("W002", "Camiseta", "Massimo Dutti", "Azul marino"),
        new("W003", "Pantalón", null, "Gris claro con rayas verticales"),
        new("W004", "Pantalón cargo", null, "Verde oliva/gris"),
        new("W005", "Pantalón", null, "Blanco roto"),
        new("W006", "Sudadera", "Scalpers", "Azul marino"),
        new("W007", "Jersey", "Yuxus", "Crema/blanco de punto"),
        new("W008", "Sudadera", "Polo Club", "Morado/azul marino"),
        new("W009", "Sudadera", "Zeeman", "Marrón topo"),
        new("W010", "Jersey", "Scalpers", "Gris de cuello alto"),
        new("W011", "Sudadera", "Nike", "Azul marino con capucha"),
        new("W012", "Sudadera", "Polo Club", "Verde oscuro"),
        new("W013", "Chaqueta", null, "Azul marino acolchada"),
        new("W014", "Bañador", "Ralph Lauren", "Verde menta/agua"),
        new("W015", "Short", null, "Azul"),
        new("W017", "Short cargo", "Scalpers", "Beige"),
        new("W018", "Short cargo", "El Ganso", "Azul"),
        new("W019", "Short vaquero", "Jack & Jones", "Azul denim"),
        new("W020", "Short deportivo", "Mercury", "Azul/gris"),
        new("W021", "Vaquero", "Zara", "Verde grisáceo"),
        new("W022", "Vaquero", null, "Azul"),
        new("W023", "Chino", "Springfield", "Beige"),
        new("W024", "Camiseta", "Uniqlo U", "Blanco"),
        new("W025", "Camiseta", "Polo Club", "Blanca"),
        new("W026", "Camiseta", "Scalpers", "Beige/crema"),
        new("W027", "Camiseta", "Massimo Dutti", "Gris y blanco roto"),
        new("W028", "Camiseta", "Polo Club", "Blanca"),
        new("W029", "Camiseta", "Scotta", "Azul oscuro/gris"),
        new("W030", "Camiseta", "Levi's", "Blanca con gráfico"),
        new("W031", "Camiseta", "Bershka", "Morada Long Fit M"),
        new("W032", "Camiseta", "DEUS", "Prenda beige pendiente de revisar"),
        new("W033", "Camiseta", "Scotta", "Blanca/crema"),
        new("W034", "Camiseta", "Zara Athleticz", "Gris/verde claro"),
        new("W035", "Camiseta", "Scalpers", "Gris oscuro"),
        new("W036", "Camiseta", "Scalpers", "Blanca pendiente de correspondencia"),
        new("W037", "Camisa", "Scalpers", "Blanca/crema de manga larga"),
        new("W038", "Camisa", "Silbon", "Verde oliva de manga corta"),
        new("W039", "Camisa", "El Ganso", "Verde claro de manga corta"),
        new("W040", "Pantalón deportivo", "Nike", "Azul marino con detalles rojos"),
        new("W041", "Zapatillas", null, "Gris/verde/azul/naranja"),
        new("W042", "Zapatillas", "New Balance", "Blancas/crema")
    ];

    public static int ImportInto(WardrobeStore store, string photosRoot)
    {
        var imported = 0;
        foreach (var entry in Items)
        {
            if (store.GetById(entry.Id, includeDeleted: true) is not null) continue;

            var item = ClothingItem.Create(entry.Id, entry.Category);
            item.Brand = entry.Brand;
            item.Colors = entry.Description;
            item.Notes = "Clasificación manual provisional de la primera batería.";

            var itemDirectory = Path.Combine(photosRoot, entry.Id);
            if (Directory.Exists(itemDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(itemDirectory, "*.*", SearchOption.TopDirectoryOnly)
                             .Where(path => new[] { ".jpg", ".jpeg", ".webp" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                             .OrderBy(path => path))
                {
                    var relativePath = Path.GetRelativePath(photosRoot, file).Replace('\\', '/');
                    item.AddPhoto(new ClothingPhoto(relativePath, GetRole(Path.GetFileNameWithoutExtension(file)), Path.GetFileName(file), relativePath));
                }
            }

            store.Save(item);
            imported++;
        }

        return imported;
    }

    private static PhotoRole GetRole(string name)
    {
        if (name.Equals("front", StringComparison.OrdinalIgnoreCase) || name.StartsWith("front-", StringComparison.OrdinalIgnoreCase)) return PhotoRole.Front;
        if (name.Equals("back", StringComparison.OrdinalIgnoreCase) || name.StartsWith("back-", StringComparison.OrdinalIgnoreCase)) return PhotoRole.Back;
        if (name.StartsWith("label-", StringComparison.OrdinalIgnoreCase)) return PhotoRole.Label;
        return PhotoRole.Detail;
    }
}
