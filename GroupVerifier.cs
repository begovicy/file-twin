using System.Security.Cryptography;
namespace FileTwin;

public record VerificationItem(string Path, bool Matches, string Reason);
public record VerificationResult(List<VerificationItem> Items)
{
    public bool AllMatch => Items.Count > 1 && Items.All(i => i.Matches);
}

public static class GroupVerifier
{
    // Best effort on ordinary trusted directories, not a filesystem snapshot.
    public static VerificationResult Check(string root, DuplicateGroup group, CancellationToken token = default)
    {
        root = Path.GetFullPath(root);
        if (group.Paths.Length < 2 || group.BytesPerFile < 0 || group.Sha256.Length != 64)
            throw new ArgumentException("Invalid duplicate group.");
        var results = new List<VerificationItem>();
        byte[] buffer = new byte[131072];
        foreach (string relative in group.Paths)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                string path = Path.GetFullPath(Path.Combine(root, relative));
                string rel = Path.GetRelativePath(root, path);
                if (Path.IsPathRooted(relative) || Path.IsPathRooted(rel) || rel == "." || rel == ".." ||
                    rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new IOException("Path outside scan root.");
                for (DirectoryInfo? dir = new FileInfo(path).Directory; dir != null; dir = dir.Parent)
                    if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("Missing or linked parent directory.");
                var info = new FileInfo(path);
                info.Refresh();
                if (!info.Exists || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0)
                    throw new IOException("Missing or special file.");
                if (info.Length != group.BytesPerFile)
                {
                    results.Add(new(relative, false, "Size changed."));
                    continue;
                }
                var modified = info.LastWriteTimeUtc;
                var created = info.CreationTimeUtc;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long total = 0;
                int read;
                while ((read = stream.Read(buffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    total += read;
                    if (total > group.BytesPerFile) throw new IOException("File grew while reading.");
                    hash.AppendData(buffer, 0, read);
                }
                info.Refresh();
                bool stable = info.Exists && info.Length == group.BytesPerFile && info.LastWriteTimeUtc == modified &&
                    info.CreationTimeUtc == created && total == group.BytesPerFile &&
                    (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) == 0;
                bool matches = stable && Convert.ToHexString(hash.GetHashAndReset()).Equals(group.Sha256, StringComparison.OrdinalIgnoreCase);
                results.Add(new(relative, matches, matches ? "SHA-256 confirmed." : stable ? "Content changed." : "File changed while reading."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
            {
                results.Add(new(relative, false, "Unable to verify a stable ordinary file."));
            }
        }
        return new(results);
    }
}
