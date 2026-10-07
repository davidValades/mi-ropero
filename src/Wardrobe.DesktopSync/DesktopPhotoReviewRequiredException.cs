using Wardrobe.Persistence.Photos;

namespace Wardrobe.DesktopSync;

public sealed class DesktopPhotoReviewRequiredException(string relativePath, StudioApprovalStatus status)
    : IOException($"Revisa la foto de estudio '{relativePath}' antes de sincronizar. Los cambios locales se conservan.")
{
    public string RelativePath { get; } = relativePath;
    public StudioApprovalStatus Status { get; } = status;
}
