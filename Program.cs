using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FileTwin;

public record Candidate(string Path, long Bytes, DateTime ModifiedUtc, DateTime CreatedUtc);
public record Problem(string Path, string Reason);
public record DuplicateGroup(long BytesPerFile, string Sha256, string[] Paths);
public record ExtensionCount(string Extension, long Paths, long PathBytes);
public record Report(int Schema, long FilesInspected, long FilesHashed, long LogicalDuplicateBytes,
    bool Complete, List<Problem> Problems, List<DuplicateGroup> Groups)
{
    public long FilesSampled { get; init; }
    public long SampleBytesRead { get; init; }
    public long FullHashBytesRead { get; init; }
    public long MatchingPaths => Groups.Sum(g => (long)g.Paths.Length);
    public long MatchingPathBytes => Groups.Sum(g => checked(g.BytesPerFile * g.Paths.Length));
    public ExtensionCount[] ExtensionInventory => Groups
        .SelectMany(g => g.Paths.Select(p => (Extension: Path.GetExtension(p).ToLowerInvariant(), Bytes: g.BytesPerFile)))
        .GroupBy(x => x.Extension, StringComparer.Ordinal)
        .Select(g => new ExtensionCount(g.Key, g.LongCount(), g.Sum(x => x.Bytes)))
        .OrderByDescending(x => x.PathBytes).ThenBy(x => x.Extension, StringComparer.Ordinal).ToArray();
}

public static class Scanner
{
    const int MaxFiles = 200_000;
    const int MaxDirectories = 50_000;
    const int MaxDepth = 128;
    const int SampleSize = 65536;
    const long SampleThreshold = 1024 * 1024;

    static void CheckParents(string path)
    {
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Missing or linked directory.");
    }

    // Sampling only excludes nonmatches. Every reported group still requires
    // a complete SHA-256 digest for each member.
    static string Sample(string path, Candidate item, byte[] buffer, CancellationToken token, ref long bytesRead)
    {
        if (!Same(item, Inspect(path, item.Path))) throw new IOException("Changed before sampling.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, SampleSize, FileOptions.RandomAccess);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (long offset in new[] { 0L, (item.Bytes - SampleSize) / 2, item.Bytes - SampleSize })
        {
            token.ThrowIfCancellationRequested();
            stream.Position = offset;
            int total = 0;
            while (total < SampleSize)
            {
                token.ThrowIfCancellationRequested();
                int n = stream.Read(buffer, total, SampleSize-total);
                if (n == 0) throw new IOException("File shortened.");
                total += n;
                bytesRead = checked(bytesRead+n);
            }
            hash.AppendData(buffer, 0, SampleSize);
        }
        if (!Same(item, Inspect(path, item.Path)) || stream.Length != item.Bytes)
            throw new IOException("Changed while sampling.");
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    static Candidate Inspect(string path, string relative)
    {
        var info = new FileInfo(path);
        info.Refresh();
        if ((info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0)
            throw new IOException("Link or special entry skipped.");
        return new Candidate(relative, info.Length, info.LastWriteTimeUtc, info.CreationTimeUtc);
    }

    static bool Same(Candidate a, Candidate b) =>
        a.Bytes == b.Bytes && a.ModifiedUtc == b.ModifiedUtc && a.CreatedUtc == b.CreatedUtc;

    public static Report Scan(string root, long minimumBytes = 1, CancellationToken cancellation = default, bool sample = true)
    {
        if (minimumBytes < 0) throw new ArgumentOutOfRangeException(nameof(minimumBytes));
        root = Path.GetFullPath(root);
        var rootInfo = new DirectoryInfo(root);
        if (!rootInfo.Exists || rootInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Choose an existing, non-link directory.");
        CheckParents(root);
        var candidates = new Dictionary<long, List<Candidate>>();
        var issues = new List<Problem>();
        var pending = new Stack<(string Path, int Depth)>();
        pending.Push((root, 0));
        long inspected = 0, hashed = 0, sampled = 0, sampleBytes = 0, fullBytes = 0;
        int directories = 0;
        string Relative(string p) => Path.GetRelativePath(root, p).Replace(Path.DirectorySeparatorChar, '/');
        void Issue(string path, string reason) => issues.Add(new Problem(Relative(path), reason));
        while (pending.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var (folder, depth) = pending.Pop();
            if (++directories > MaxDirectories) throw new IOException("Directory scan limit exceeded.");
            if (depth > MaxDepth) { Issue(folder, "Depth limit reached."); continue; }
            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                { Issue(folder, "Link or reparse point skipped."); continue; }
                foreach (string entry in Directory.EnumerateFileSystemEntries(folder))
                {
                    cancellation.ThrowIfCancellationRequested();
                    try
                    {
                        var attrs = File.GetAttributes(entry);
                        if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                        { Issue(entry, "Link or special entry skipped."); continue; }
                        if (attrs.HasFlag(FileAttributes.Directory)) { pending.Push((entry, depth + 1)); continue; }
                        if (++inspected > MaxFiles) throw new ScanLimitException();
                        var item = Inspect(entry, Relative(entry));
                        if (item.Bytes < minimumBytes) continue;
                        if (!candidates.TryGetValue(item.Bytes, out var list))
                            candidates.Add(item.Bytes, list = new());
                        list.Add(item);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { Issue(entry, "Could not inspect entry."); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Issue(folder, "Could not enumerate directory."); }
        }
        var groups = new List<DuplicateGroup>();
        var buffer = new byte[131072];
        foreach (var bucket in candidates.Where(p => p.Value.Count > 1).OrderBy(p => p.Key))
        {
            IEnumerable<Candidate> candidatesForHash = bucket.Value;
            if (sample && bucket.Key >= SampleThreshold && bucket.Value.Count > 2)
            {
                var fingerprints = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
                foreach (var item in bucket.Value.OrderBy(x => x.Path, StringComparer.Ordinal))
                {
                    cancellation.ThrowIfCancellationRequested();
                    string path = Path.Combine(root, item.Path.Replace('/', Path.DirectorySeparatorChar));
                    try
                    {
                        CheckParents(Path.GetDirectoryName(path)!);
                        var fingerprint = Sample(path, item, buffer, cancellation, ref sampleBytes);
                        sampled++;
                        if (!fingerprints.TryGetValue(fingerprint, out var list))
                            fingerprints.Add(fingerprint, list = new());
                        list.Add(item);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                    { Issue(path, "Could not sample a stable file."); }
                }
                candidatesForHash = fingerprints.Values.Where(x => x.Count > 1).SelectMany(x => x);
            }
            var digests = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
            foreach (var item in candidatesForHash.OrderBy(x => x.Path, StringComparer.Ordinal))
            {
                cancellation.ThrowIfCancellationRequested();
                string path = Path.Combine(root, item.Path.Replace('/', Path.DirectorySeparatorChar));
                try
                {
                    CheckParents(Path.GetDirectoryName(path)!);
                    var before = Inspect(path, item.Path);
                    if (!Same(item, before)) { Issue(path, "Changed before hashing."); continue; }
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    long read = 0;
                    int n;
                    while ((n = stream.Read(buffer)) > 0)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        read += n;
                        fullBytes = checked(fullBytes+n);
                        if (read > item.Bytes) throw new IOException("File grew.");
                        hash.AppendData(buffer, 0, n);
                    }
                    var after = Inspect(path, item.Path);
                    if (read != item.Bytes || !Same(before, after)) { Issue(path, "Changed while hashing."); continue; }
                    var hex = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                    hashed++;
                    if (!digests.TryGetValue(hex, out var list)) digests.Add(hex, list = new());
                    list.Add(item);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                { Issue(path, "Could not hash a stable file."); }
            }
            foreach (var (hex, matches) in digests)
            {
                var stable = new List<string>();
                foreach (var item in matches)
                {
                    string path = Path.Combine(root, item.Path.Replace('/', Path.DirectorySeparatorChar));
                    try
                    {
                        CheckParents(Path.GetDirectoryName(path)!);
                        if (Same(item, Inspect(path, item.Path))) stable.Add(item.Path);
                        else Issue(path, "Changed after hashing.");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { Issue(path, "Could not recheck file."); }
                }
                if (stable.Count > 1)
                    groups.Add(new DuplicateGroup(bucket.Key, hex, stable.ToArray()));
            }
        }
        groups = groups.OrderByDescending(g => (decimal)g.BytesPerFile * (g.Paths.Length - 1))
            .ThenBy(g => g.Sha256, StringComparer.Ordinal).ToList();
        long logicalBytes = checked(groups.Sum(g => checked(g.BytesPerFile * (g.Paths.Length - 1L))));
        return new Report(1, inspected, hashed, logicalBytes, issues.Count == 0,
            issues.OrderBy(p => p.Path, StringComparer.Ordinal).ThenBy(p => p.Reason, StringComparer.Ordinal).ToList(), groups)
        { FilesSampled = sampled, SampleBytesRead = sampleBytes, FullHashBytesRead = fullBytes };
    }

    sealed class ScanLimitException : Exception
    {
        public ScanLimitException() : base("File scan limit exceeded.") {}
    }
}

public static class Program
{
    static readonly JsonSerializerOptions JsonOptions = new() {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    static string Html(Report report)
    {
        string E(string value) => WebUtility.HtmlEncode(value);
        string N(long v) => v.ToString("N0", CultureInfo.InvariantCulture);
        var b = new StringBuilder("<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\"><title>File Twin report</title><style>body{font:15px system-ui,sans-serif;max-width:1000px;margin:40px auto;padding:0 20px;color:#252b2e;background:#fafafa}h1{font-size:28px}h2{font-size:19px}article{background:white;border:1px solid #d8dcde;padding:18px;margin:12px 0}code{overflow-wrap:anywhere}li{margin:7px 0;overflow-wrap:anywhere}.muted{color:#596468}</style><h1>File Twin</h1><p>Read-only duplicate-file report. No files were removed.</p>");
        b.Append("<p><strong>").Append(N(report.Groups.Count)).Append(" matching groups</strong> · ")
            .Append(N(report.LogicalDuplicateBytes)).Append(" logical duplicate bytes · ")
            .Append(N(report.FilesInspected)).Append(" files inspected</p><p class=\"muted\">")
            .Append(report.Complete ? "No scan issues reported." : "Partial scan; inspect the issues below.")
            .Append(" Content read: ").Append(N(report.SampleBytesRead)).Append(" sample bytes + ")
            .Append(N(report.FullHashBytesRead)).Append(" full-hash bytes. Matching size and SHA-256. Hard links, compression and snapshots can change actual reclaimable space. Recheck files before acting.</p>");
        b.Append("<h2>Matching paths by extension</h2><p class=\"muted\">All matching paths, including originals; not reclaimable space. ")
            .Append(N(report.MatchingPaths)).Append(" paths, ").Append(N(report.MatchingPathBytes)).Append(" bytes.</p><ul>");
        foreach (var ext in report.ExtensionInventory)
            b.Append("<li>").Append(E(ext.Extension.Length == 0 ? "(no extension)" : ext.Extension))
                .Append(": ").Append(N(ext.Paths)).Append(" paths / ").Append(N(ext.PathBytes)).Append(" bytes</li>");
        b.Append("</ul>");
        foreach (var g in report.Groups)
        {
            b.Append("<article><h2>").Append(N(g.Paths.Length)).Append(" paths · ").Append(N(g.BytesPerFile))
                .Append(" bytes each</h2><p><code>").Append(E(g.Sha256)).Append("</code></p><ul>");
            foreach (var path in g.Paths) b.Append("<li>").Append(E(path)).Append("</li>");
            b.Append("</ul></article>");
        }
        b.Append("<h2>Scan issues</h2><ul>");
        foreach (var issue in report.Problems) b.Append("<li>").Append(E(issue.Path)).Append(": ").Append(E(issue.Reason)).Append("</li>");
        return b.Append("</ul></html>").ToString();
    }

    public static void SaveReport(Report report, string root, string output, bool html)
    {
        root = Path.GetFullPath(root);
        output = Path.GetFullPath(output);
        string rel = Path.GetRelativePath(root, output);
        if (!Path.IsPathRooted(rel) && rel != ".." && !rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Report must be outside the scanned directory.");
        // Reject link aliases in the report directory hierarchy as well.
        for (DirectoryInfo? dir = new FileInfo(output).Directory; dir != null; dir = dir.Parent)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Choose an existing report directory without links.");
        string data = html ? Html(report) : JsonSerializer.Serialize(report, JsonOptions) + "\n";
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(data);
    }

    public static int Main(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help"))
        {
            Console.WriteLine("Usage: file-twin DIRECTORY [--min-bytes N] [--full-hash-only] [--json FILE | --html FILE]");
            return args.Length == 0 ? 2 : 0;
        }
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        try
        {
            string root = Path.GetFullPath(args[0]);
            long min = 1;
            bool sample = true;
            string? output = null, format = null;
            for (int i = 1; i < args.Length; i++)
            {
                string option = args[i];
                if (option == "--full-hash-only") { sample = false; continue; }
                if (i + 1 >= args.Length) throw new ArgumentException("Missing option value.");
                string value = args[++i];
                if (option == "--min-bytes") min = long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
                else if ((option == "--json" || option == "--html") && output == null)
                { output = Path.GetFullPath(value); format = option; }
                else throw new ArgumentException("Invalid option.");
            }
            // Do not introduce a new file into the scanned tree.
            if (output != null)
            {
                string rel = Path.GetRelativePath(root, output);
                if (!Path.IsPathRooted(rel) && rel != ".." && !rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new ArgumentException("Report must be outside the scanned directory.");
                if (File.Exists(output) || Directory.Exists(output)) throw new IOException("Report already exists.");
            }
            var report = Scanner.Scan(root, min, cancel.Token, sample);
            if (output == null) Console.Write(JsonSerializer.Serialize(report, JsonOptions) + "\n");
            else SaveReport(report, root, output, format == "--html");
            return report.Complete ? 0 : 1;
        }
        catch (OperationCanceledException) { Console.Error.WriteLine("Scan cancelled."); return 130; }
        catch (Exception ex) { Console.Error.WriteLine("file-twin: " + ex.Message); return 2; }
    }
}
