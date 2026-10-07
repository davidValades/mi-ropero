using System.IO;
using System.Security.Cryptography;
using Wardrobe.Persistence.Photos;

namespace Wardrobe.App;

public class StudioPublicationFiles
{
    public virtual void Copy(string source, string destination) => File.Copy(source, destination, overwrite: false);
    public virtual void Move(string source, string destination, bool overwrite) => File.Move(source, destination, overwrite);
    public virtual void Delete(string path) => File.Delete(path);
}

public sealed record StudioDestinationExpectation(string? Sha256);
public sealed class StudioPublicationApprovalException(string message, Exception? inner = null) : IOException(message, inner);

public sealed class PhotoPublicationReceipt
{
    internal PhotoPublicationReceipt(string relativePath, string destinationPath, string pendingPath,
        string backupPath, string sha256, string? previousSha256, StudioApprovalLease lease)
    { RelativePath = relativePath; DestinationPath = destinationPath; PendingPath = pendingPath;
        BackupPath = backupPath; Sha256 = sha256; PreviousSha256 = previousSha256; Lease = lease; }

    public string RelativePath { get; }
    public string DestinationPath { get; }
    public string PendingPath { get; }
    public string BackupPath { get; }
    public string Sha256 { get; }
    public string? PreviousSha256 { get; }
    public StudioApprovalLease Lease { get; }
    internal bool Finished { get; set; }
}

/// <summary>Only publishes reviewed bytes. Its owned backup survives any failed recovery.</summary>
public sealed class StudioPublicationService
{
    private readonly string _root;
    private readonly StudioApprovalStore _approvals;
    private readonly StudioPublicationFiles _files;

    public StudioPublicationService(string photosRoot, StudioApprovalStore approvals, StudioPublicationFiles? files = null)
    { _root = Path.GetFullPath(photosRoot); _approvals = approvals; _files = files ?? new(); }

    public PhotoPublicationReceipt Publish(string relativePath, string candidatePath, string expectedCandidateSha256,
        StudioDestinationExpectation? expectedDestination = null)
        => _approvals.ExecuteExclusive(() =>
    {
        var key = _approvals.ValidateRelativePath(relativePath);
        var parts = key.Split('/');
        var destination = Path.Combine(_root, parts[0], "studio", parts[1]);
        if (expectedDestination is not null && !string.Equals(File.Exists(destination) ? Hash(destination) : null,
            expectedDestination.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException("La foto de estudio ha cambiado desde la vista previa. Vuelve a revisarla.");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var token = Guid.NewGuid().ToString("N");
        var pending = destination + "." + token + ".pending";
        var backup = destination + "." + token + ".backup";
        PhotoPublicationReceipt? receipt = null;
        try
        {
            _files.Copy(candidatePath, pending);
            var actual = Hash(pending);
            if (!actual.Equals(expectedCandidateSha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("La foto ha cambiado desde la vista previa. Revísala otra vez.");
            string? previousHash = null;
            if (File.Exists(destination))
            { _files.Copy(destination, backup); previousHash = Hash(backup); }
            if (expectedDestination is not null && !string.Equals(previousHash, expectedDestination.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("La foto de estudio ha cambiado durante la publicación. Vuelve a revisarla.");
            var lease = _approvals.MarkPending(key);
            receipt = new(key, destination, pending, backup, actual, previousHash, lease);
            _files.Move(pending, destination, overwrite: true);
            if (!Hash(destination).Equals(actual, StringComparison.OrdinalIgnoreCase))
                throw new IOException("La publicación de la foto necesita revisión.");
            // Still Pending: neither an old queued operation nor a concurrent sync may retain these bytes.
            // Complete grants approval only after the caller's durable catalog Save.
            return receipt;
        }
        catch
        {
            if (receipt is not null)
            {
                // A failure during the physical move may still have moved the bytes.
                // Recover only if our generation and bytes remain current.
                RollBack(receipt);
            }
            else if (File.Exists(backup)) _files.Delete(backup);
            if (File.Exists(pending)) _files.Delete(pending);
            throw;
        }
    });

    public bool RollBack(PhotoPublicationReceipt receipt) => _approvals.ExecuteExclusive(() =>
    {
        ValidateReceipt(receipt);
        if (receipt.Finished || !_approvals.OwnsLease(receipt.RelativePath, receipt.Lease.Generation)) return false;
        var actual = File.Exists(receipt.DestinationPath) ? Hash(receipt.DestinationPath) : null;
        if (actual != receipt.Sha256 && actual != receipt.PreviousSha256) return false;
        if (receipt.PreviousSha256 is not null)
        {
            if (!File.Exists(receipt.BackupPath) || Hash(receipt.BackupPath) != receipt.PreviousSha256) return false;
            if (actual != receipt.PreviousSha256) _files.Move(receipt.BackupPath, receipt.DestinationPath, overwrite: true);
        }
        else if (File.Exists(receipt.DestinationPath)) _files.Delete(receipt.DestinationPath);
        if (!_approvals.TryRestore(receipt.RelativePath, receipt.Lease)) return false;
        if (File.Exists(receipt.BackupPath)) _files.Delete(receipt.BackupPath);
        if (File.Exists(receipt.PendingPath)) _files.Delete(receipt.PendingPath);
        receipt.Finished = true;
        return true;
    });

    // Call only after the owner's catalog Save has committed. Never delete the user's candidate/source.
    public void Complete(PhotoPublicationReceipt receipt)
    {
        try
        {
            _approvals.ExecuteExclusive(() =>
            {
                ValidateReceipt(receipt);
                if (receipt.Finished) return false;
                if (!_approvals.OwnsLease(receipt.RelativePath, receipt.Lease.Generation) ||
                    !File.Exists(receipt.DestinationPath) || Hash(receipt.DestinationPath) != receipt.Sha256 ||
                    !_approvals.TryApprove(receipt.RelativePath, receipt.Lease.Generation, receipt.Sha256))
                    throw new StudioPublicationApprovalException("La ficha está guardada, pero la foto necesita revisión antes de sincronizar.");
                // Approval is committed even if disposal of an owned backup fails. Never roll back durable Save.
                receipt.Finished = true;
                if (File.Exists(receipt.BackupPath)) _files.Delete(receipt.BackupPath);
                if (File.Exists(receipt.PendingPath)) _files.Delete(receipt.PendingPath);
                return true;
            });
        }
        catch (Exception ex) when (!receipt.Finished && ex is IOException or UnauthorizedAccessException)
        {
            if (ex is StudioPublicationApprovalException) throw;
            throw new StudioPublicationApprovalException("La ficha está guardada, pero no se pudo confirmar la revisión de la foto. La copia anterior se conserva.", ex);
        }
    }

    private void ValidateReceipt(PhotoPublicationReceipt receipt)
    {
        var key = _approvals.ValidateRelativePath(receipt.RelativePath);
        var parts = key.Split('/');
        var expected = Path.Combine(_root, parts[0], "studio", parts[1]);
        if (!expected.Equals(receipt.DestinationPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new IOException("El recibo no pertenece a este catálogo.");
    }

    public static string Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
