namespace Wardrobe.Domain;

public sealed class ClothingPhoto
{
    public ClothingPhoto(string relativePath, PhotoRole role, string sourceFileName, string sourceRelativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("La ruta local es obligatoria.", nameof(relativePath));
        if (string.IsNullOrWhiteSpace(sourceFileName))
            throw new ArgumentException("El nombre de origen es obligatorio.", nameof(sourceFileName));
        if (string.IsNullOrWhiteSpace(sourceRelativePath))
            throw new ArgumentException("La ruta de origen es obligatoria.", nameof(sourceRelativePath));
        if (!Enum.IsDefined(role))
            throw new ArgumentOutOfRangeException(nameof(role));

        RelativePath = relativePath;
        Role = role;
        SourceFileName = sourceFileName;
        SourceRelativePath = sourceRelativePath;
    }

    public string RelativePath { get; }
    public PhotoRole Role { get; }
    public string SourceFileName { get; }
    public string SourceRelativePath { get; }
}
