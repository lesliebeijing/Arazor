using System.Buffers;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using SharpCompress.Archives;

namespace Zipster;

/// <summary>
/// The whole archive layer: sniffing, listing, extracting, creating, testing and reading text previews.
/// ZIP/TAR/TAR.GZ/GZ use the BCL; SharpCompress is only needed for reading 7Z and RAR.
/// </summary>
public static class ArchiveService
{
    public const int DefaultPreviewBytes = 48 * 1024;

    // ---------------------------------------------------------------- names / detection

    public static string NormalizeEntryName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var result = name.Replace('\\', '/');
        while (result.StartsWith("./", StringComparison.Ordinal)) result = result[2..];
        return result.TrimEnd('/');
    }

    /// <summary>Rejects absolute paths, drive letters and any '.' / '..' segment before joining under the target root.</summary>
    public static bool IsSafeEntryName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name.StartsWith('/')) return false;

        var hasSegment = false;
        foreach (var part in name.Split('/'))
        {
            if (part.Length == 0) continue;
            if (part is "." or "..") return false;
            if (part.Contains(':')) return false;
            hasSegment = true;
        }
        return hasSegment;
    }

    public static ArchiveKind? GuessKindFromExtension(string path) => ArchiveKinds.FromExtension(path);

    public static bool IsSupportedArchivePath(string path) => ArchiveKinds.FromExtension(path) is not null;

    public static string GzipEntryName(string archivePath)
    {
        var name = Path.GetFileName(archivePath);
        if (name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) && name.Length > 3) return name[..^3];
        return name + ".out";
    }

    public static ArchiveKind DetectKind(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var head = new byte[512];
            var read = ReadAtMost(stream, head);

            if (read >= 4 && head[0] == 'P' && head[1] == 'K' &&
                ((head[2] == 3 && head[3] == 4) || (head[2] == 5 && head[3] == 6) || (head[2] == 7 && head[3] == 8)))
                return ArchiveKind.Zip;

            if (read >= 6 && head[0] == 0x37 && head[1] == 0x7A && head[2] == 0xBC && head[3] == 0xAF &&
                head[4] == 0x27 && head[5] == 0x1C)
                return ArchiveKind.SevenZip;

            if (read >= 4 && head[0] == 'R' && head[1] == 'a' && head[2] == 'r' && head[3] == '!')
                return ArchiveKind.Rar;

            if (read >= 2 && head[0] == 0x1F && head[1] == 0x8B)
            {
                stream.Position = 0;
                using var gzip = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
                var inner = new byte[512];
                var innerRead = ReadAtMost(gzip, inner);
                return innerRead >= 512 && IsTarHeader(inner) ? ArchiveKind.TarGz : ArchiveKind.GZip;
            }

            if (read >= 512 && IsTarHeader(head)) return ArchiveKind.Tar;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new ArchiveException("无法读取压缩文件：" + ex.Message, ex);
        }

        throw new ArchiveException("无法识别的压缩格式。");
    }

    private static bool IsTarHeader(byte[] buffer) =>
        buffer.Length >= 262 &&
        buffer[257] == (byte)'u' && buffer[258] == (byte)'s' && buffer[259] == (byte)'t' &&
        buffer[260] == (byte)'a' && buffer[261] == (byte)'r';

    private static int ReadAtMost(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    // ---------------------------------------------------------------- listing

    public static async Task<ArchiveListing> OpenAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArchiveException("压缩文件路径为空。");

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArchiveException("路径无效：" + ex.Message, ex);
        }
        if (!File.Exists(fullPath)) throw new ArchiveException("压缩文件不存在：" + path);

        try
        {
            return await Task.Run(() => OpenCore(fullPath, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ArchiveException("无法读取压缩文件：" + ex.Message, ex);
        }
    }

    private static ArchiveListing OpenCore(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var kind = DetectKind(path);
        var entries = new List<ArchiveEntryInfo>();
        var skipped = 0;

        switch (kind)
        {
            case ArchiveKind.Zip:
            {
                using var zip = ZipFile.OpenRead(path);
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var name = NormalizeEntryName(entry.FullName);
                    if (name.Length == 0) continue;
                    var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || entry.Name.Length == 0;
                    entries.Add(new ArchiveEntryInfo(
                        name,
                        isDirectory,
                        isDirectory ? 0 : entry.Length,
                        isDirectory ? 0 : entry.CompressedLength,
                        entry.LastWriteTime,
                        isDirectory ? 0 : entry.Crc32,
                        !isDirectory,
                        entry.IsEncrypted));
                }
                break;
            }
            case ArchiveKind.Tar:
            {
                using var stream = File.OpenRead(path);
                using var reader = new TarReader(stream);
                skipped = ListTar(reader, entries, ct);
                break;
            }
            case ArchiveKind.TarGz:
            {
                using var stream = File.OpenRead(path);
                using var gzip = new GZipStream(stream, CompressionMode.Decompress);
                using var reader = new TarReader(gzip);
                skipped = ListTar(reader, entries, ct);
                break;
            }
            default:
                skipped = ListSharp(path, kind, entries, ct);
                break;
        }

        var info = new FileInfo(path);
        return new ArchiveListing(path, kind, info.Length, info.LastWriteTime, entries, skipped);
    }

    private static int ListTar(TarReader reader, List<ArchiveEntryInfo> entries, CancellationToken ct)
    {
        var skipped = 0;
        TarEntry? entry;
        while ((entry = reader.GetNextEntry(false)) is not null)
        {
            ct.ThrowIfCancellationRequested();
            var name = NormalizeEntryName(entry.Name ?? "");
            if (name.Length == 0) continue;

            if (entry.EntryType is TarEntryType.Directory or TarEntryType.DirectoryList)
            {
                entries.Add(new ArchiveEntryInfo(name, true, 0, -1, entry.ModificationTime, 0, false, false));
            }
            else if (IsRegularTarEntry(entry.EntryType))
            {
                entries.Add(new ArchiveEntryInfo(name, false, entry.Length, -1, entry.ModificationTime, 0, false, false));
            }
            else
            {
                skipped++;
            }
        }
        return skipped;
    }

    private static bool IsRegularTarEntry(TarEntryType type) =>
        type is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile;

    private static int ListSharp(string path, ArchiveKind kind, List<ArchiveEntryInfo> entries, CancellationToken ct)
    {
        using var archive = ArchiveFactory.Open(path);
        var fallbackTime = new FileInfo(path).LastWriteTime;

        if (kind == ArchiveKind.GZip)
        {
            var name = GzipEntryName(path);
            var fileLength = new FileInfo(path).Length;
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                entries.Add(new ArchiveEntryInfo(
                    name,
                    false,
                    entry.Size,
                    fileLength,
                    fallbackTime,
                    unchecked((uint)entry.Crc),
                    entry.Crc != 0,
                    false));
                break;
            }
            return 0;
        }

        var skipped = 0;
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = NormalizeEntryName(entry.Key ?? "");
            if (name.Length == 0)
            {
                skipped++;
                continue;
            }

            var isDirectory = entry.IsDirectory;
            var compressed = isDirectory ? 0 : entry.CompressedSize > 0 ? entry.CompressedSize : -1;
            entries.Add(new ArchiveEntryInfo(
                name,
                isDirectory,
                isDirectory ? 0 : entry.Size,
                compressed,
                entry.LastModifiedTime ?? fallbackTime,
                unchecked((uint)entry.Crc),
                !isDirectory && entry.Crc != 0,
                entry.IsEncrypted));
        }
        return skipped;
    }

    // ---------------------------------------------------------------- extraction

    public static async Task<ArchiveExtractResult> ExtractAsync(
        string archivePath,
        string destinationDirectory,
        IReadOnlyCollection<string>? entryNames = null,
        bool overwrite = false,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken ct = default)
    {
        var fullPath = Path.GetFullPath(archivePath);
        string destination;
        try
        {
            destination = Path.GetFullPath(destinationDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArchiveException("目标路径无效：" + ex.Message, ex);
        }

        var listing = await OpenAsync(fullPath, ct).ConfigureAwait(false);
        var wanted = entryNames is null ? null : new HashSet<string>(entryNames, StringComparer.Ordinal);
        var total = listing.Entries.Count(entry => wanted is null || wanted.Contains(entry.Name));
        var state = new ExtractState(destination, wanted, overwrite, progress, Math.Max(total, 1));

        try
        {
            Directory.CreateDirectory(destination);
            switch (listing.Kind)
            {
                case ArchiveKind.Zip:
                    await ExtractZipAsync(fullPath, state, ct).ConfigureAwait(false);
                    break;
                case ArchiveKind.Tar:
                    await ExtractTarAsync(fullPath, state, gzip: false, ct).ConfigureAwait(false);
                    break;
                case ArchiveKind.TarGz:
                    await ExtractTarAsync(fullPath, state, gzip: true, ct).ConfigureAwait(false);
                    break;
                default:
                    await ExtractSharpAsync(fullPath, listing.Kind, state, ct).ConfigureAwait(false);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ArchiveException("解压失败：" + ex.Message, ex);
        }

        return state.ToResult();
    }

    private static async Task ExtractZipAsync(string path, ExtractState state, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = NormalizeEntryName(entry.FullName);
            if (name.Length == 0 || !state.Includes(name)) continue;

            var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || entry.Name.Length == 0;
            if (isDirectory)
            {
                state.DirectoryEntry(name, entry.LastWriteTime);
                continue;
            }

            if (entry.IsEncrypted) throw new ArchiveException("不支持加密的压缩文件：" + name);

            await using var stream = entry.Open();
            await state.FileAsync(name, entry.LastWriteTime, stream, entry.Length, ct).ConfigureAwait(false);
        }
    }

    private static async Task ExtractTarAsync(string path, ExtractState state, bool gzip, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        Stream source = gzip ? new GZipStream(file, CompressionMode.Decompress) : file;

        try
        {
            using var reader = new TarReader(source, leaveOpen: false);
            TarEntry? entry;
            while ((entry = await reader.GetNextEntryAsync(false, ct).ConfigureAwait(false)) is not null)
            {
                ct.ThrowIfCancellationRequested();
                var name = NormalizeEntryName(entry.Name ?? "");
                if (name.Length == 0 || !state.Includes(name)) continue;

                if (entry.EntryType is TarEntryType.Directory or TarEntryType.DirectoryList)
                {
                    state.DirectoryEntry(name, entry.ModificationTime);
                }
                else if (IsRegularTarEntry(entry.EntryType))
                {
                    if (entry.DataStream is null) continue;
                    await state.FileAsync(name, entry.ModificationTime, entry.DataStream, entry.Length, ct).ConfigureAwait(false);
                }
                else
                {
                    state.SkipUnsupported(name);
                }
            }
        }
        finally
        {
            if (gzip) await source.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task ExtractSharpAsync(string path, ArchiveKind kind, ExtractState state, CancellationToken ct)
    {
        using var archive = ArchiveFactory.Open(path);
        string? gzipName = kind == ArchiveKind.GZip ? GzipEntryName(path) : null;

        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var name = gzipName ?? NormalizeEntryName(entry.Key ?? "");
            if (name.Length == 0 || !state.Includes(name)) continue;
            if (entry.IsEncrypted) throw new ArchiveException("不支持加密的压缩文件：" + name);

            if (entry.IsDirectory)
            {
                state.DirectoryEntry(name, entry.LastModifiedTime ?? DateTimeOffset.MinValue);
                continue;
            }

            using var stream = entry.OpenEntryStream();
            await state.FileAsync(name, entry.LastModifiedTime ?? DateTimeOffset.MinValue, stream, entry.Size, ct)
                .ConfigureAwait(false);
        }
    }

    private sealed class ExtractState
    {
        private readonly string _root;
        private readonly string _rootWithSeparator;
        private readonly HashSet<string>? _wanted;
        private readonly bool _overwrite;
        private readonly IProgress<ArchiveProgress>? _progress;
        private readonly int _total;
        private int _completed;

        public ExtractState(string root, HashSet<string>? wanted, bool overwrite,
            IProgress<ArchiveProgress>? progress, int total)
        {
            _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            _rootWithSeparator = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
            _wanted = wanted;
            _overwrite = overwrite;
            _progress = progress;
            _total = total;
        }

        public int FilesExtracted;
        public int DirectoriesCreated;
        public int SkippedExisting;
        public int SkippedUnsafe;
        public int SkippedUnsupported;
        public long BytesExtracted;
        public readonly List<string> Warnings = [];

        public bool Includes(string name) => _wanted is null || _wanted.Contains(name);

        public void SkipUnsupported(string name)
        {
            SkippedUnsupported++;
            Warnings.Add("跳过特殊条目：" + name);
            Report(name);
        }

        public void DirectoryEntry(string name, DateTimeOffset modified)
        {
            var target = SafeTarget(name);
            if (target is null)
            {
                SkippedUnsafe++;
                Warnings.Add("跳过不安全的路径：" + name);
                Report(name);
                return;
            }

            Directory.CreateDirectory(target);
            DirectoriesCreated++;
            TrySetTime(target, modified);
            Report(name);
        }

        public async Task FileAsync(string name, DateTimeOffset modified, Stream input, long declaredSize, CancellationToken ct)
        {
            var target = SafeTarget(name);
            if (target is null)
            {
                SkippedUnsafe++;
                Warnings.Add("跳过不安全的路径：" + name);
                Report(name);
                return;
            }

            if (!_overwrite && (File.Exists(target) || Directory.Exists(target)))
            {
                SkippedExisting++;
                Report(name);
                return;
            }

            try
            {
                var parent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ArchiveException("无法创建目标文件夹：" + ex.Message, ex);
            }

            var buffer = ArrayPool<byte>.Shared.Rent(81920);
            long total = 0;
            try
            {
                await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                while (true)
                {
                    var read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    total += read;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            BytesExtracted += total;
            FilesExtracted++;
            TrySetTime(target, modified);
            Report(name);
        }

        public ArchiveExtractResult ToResult() =>
            new(FilesExtracted, DirectoriesCreated, SkippedExisting, SkippedUnsafe, SkippedUnsupported,
                BytesExtracted, Warnings.ToArray());

        private string? SafeTarget(string name)
        {
            if (!IsSafeEntryName(name)) return null;
            try
            {
                var full = Path.GetFullPath(Path.Combine(_root, name.Replace('/', Path.DirectorySeparatorChar)));
                if (full != _root && !full.StartsWith(_rootWithSeparator, StringComparison.Ordinal)) return null;
                return full;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
        }

        private static void TrySetTime(string path, DateTimeOffset modified)
        {
            if (modified == default) return;
            try
            {
                if (modified.Year >= 1980) File.SetLastWriteTimeUtc(path, modified.UtcDateTime);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
            {
                // Timestamps are a courtesy, not a reason to fail an extraction.
            }
        }

        private void Report(string name)
        {
            _completed++;
            _progress?.Report(new ArchiveProgress(_completed, Math.Max(_total, _completed), name));
        }
    }

    public static IReadOnlyList<string> FindConflicts(
        ArchiveListing listing, string destinationDirectory, IReadOnlyCollection<string>? entryNames = null)
    {
        var destination = Path.GetFullPath(destinationDirectory);
        var wanted = entryNames is null ? null : new HashSet<string>(entryNames, StringComparer.Ordinal);
        var conflicts = new List<string>();

        foreach (var entry in listing.Entries)
        {
            if (entry.IsDirectory) continue;
            if (wanted is not null && !wanted.Contains(entry.Name)) continue;
            if (!IsSafeEntryName(entry.Name)) continue;

            var target = Path.GetFullPath(Path.Combine(destination, entry.Name.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(target) || Directory.Exists(target)) conflicts.Add(entry.Name);
        }
        return conflicts;
    }

    // ---------------------------------------------------------------- creating archives

    public static async Task<ArchiveCreateResult> CreateAsync(
        string archivePath,
        ArchiveKind kind,
        CompressionPreset preset,
        IReadOnlyList<string> sources,
        IProgress<ArchiveProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!ArchiveKinds.CanCreate(kind))
            throw new ArchiveException("不支持创建 " + ArchiveKinds.ShortName(kind) + " 压缩文件。");
        if (sources is null || sources.Count == 0)
            throw new ArchiveException("请先选择要压缩的文件或文件夹。");

        string target;
        try
        {
            target = Path.GetFullPath(archivePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArchiveException("压缩文件名无效：" + ex.Message, ex);
        }
        if (string.IsNullOrWhiteSpace(Path.GetFileName(target)))
            throw new ArchiveException("压缩文件名无效。");

        var parent = Path.GetDirectoryName(target) ?? "";
        try
        {
            if (parent.Length > 0) Directory.CreateDirectory(parent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ArchiveException("无法创建目标文件夹：" + ex.Message, ex);
        }

        List<WorkItem> items;
        try
        {
            items = await Task.Run(() => BuildWorkItems(target, sources, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ArchiveException("无法读取要压缩的内容：" + ex.Message, ex);
        }
        if (items.Count == 0) throw new ArchiveException("没有可压缩的文件。");

        var temp = Path.Combine(parent.Length > 0 ? parent : ".", ".zipster-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            ct.ThrowIfCancellationRequested();
            switch (kind)
            {
                case ArchiveKind.Zip:
                    await WriteZipAsync(temp, items, preset, progress, ct).ConfigureAwait(false);
                    break;
                case ArchiveKind.Tar:
                    await WriteTarAsync(temp, items, preset, gzip: false, progress, ct).ConfigureAwait(false);
                    break;
                case ArchiveKind.TarGz:
                    await WriteTarAsync(temp, items, preset, gzip: true, progress, ct).ConfigureAwait(false);
                    break;
            }

            File.Move(temp, target, overwrite: true);
            return new ArchiveCreateResult(
                items.Count(item => !item.IsDirectory),
                items.Count(item => item.IsDirectory),
                items.Where(item => !item.IsDirectory).Sum(item => item.Size),
                new FileInfo(target).Length);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ArchiveException("创建压缩文件失败：" + ex.Message, ex);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private sealed record WorkItem(string EntryName, string? FullPath, bool IsDirectory, DateTimeOffset Modified, long Size);

    private static List<WorkItem> BuildWorkItems(string target, IReadOnlyList<string> sources, CancellationToken ct)
    {
        var targetFull = Path.GetFullPath(target);
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<WorkItem>();

        foreach (var raw in sources)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(raw)) continue;

            string full;
            try
            {
                full = Path.GetFullPath(raw);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new ArchiveException("路径无效：" + raw, ex);
            }

            if (Directory.Exists(full))
            {
                var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(full));
                if (string.IsNullOrEmpty(name)) throw new ArchiveException("不能直接压缩磁盘根目录：" + raw);
                if (!roots.Add(name)) throw new ArchiveException("存在同名条目：" + name);

                items.Add(new WorkItem(name, null, true, new DirectoryInfo(full).LastWriteTime, 0));
                AddDirectory(items, full, name, targetFull, ct);
            }
            else if (File.Exists(full))
            {
                if (string.Equals(full, targetFull, StringComparison.Ordinal)) continue;
                var name = Path.GetFileName(full);
                if (!roots.Add(name)) throw new ArchiveException("存在同名条目：" + name);

                var info = new FileInfo(full);
                items.Add(new WorkItem(name, full, false, info.LastWriteTime, info.Length));
            }
            else
            {
                throw new ArchiveException("找不到要压缩的路径：" + raw);
            }
        }

        return items;
    }

    private static void AddDirectory(List<WorkItem> items, string directory, string prefix, string targetFull, CancellationToken ct)
    {
        FileSystemInfo[] children;
        try
        {
            children = new DirectoryInfo(directory).GetFileSystemInfos();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ArchiveException("无法读取文件夹：" + directory + "：" + ex.Message, ex);
        }

        foreach (var info in children)
        {
            ct.ThrowIfCancellationRequested();
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;

            var entryName = prefix + "/" + info.Name;
            if (info is DirectoryInfo childDirectory)
            {
                items.Add(new WorkItem(entryName, null, true, childDirectory.LastWriteTime, 0));
                AddDirectory(items, childDirectory.FullName, entryName, targetFull, ct);
            }
            else if (info is FileInfo childFile)
            {
                if (string.Equals(childFile.FullName, targetFull, StringComparison.Ordinal)) continue;
                items.Add(new WorkItem(entryName, childFile.FullName, false, childFile.LastWriteTime, childFile.Length));
            }
        }
    }

    private static CompressionLevel MapLevel(CompressionPreset preset) => preset switch
    {
        CompressionPreset.Store => CompressionLevel.NoCompression,
        CompressionPreset.Fast => CompressionLevel.Fastest,
        CompressionPreset.Smallest => CompressionLevel.SmallestSize,
        _ => CompressionLevel.Optimal,
    };

    private static async Task WriteZipAsync(string tempPath, List<WorkItem> items, CompressionPreset preset,
        IProgress<ArchiveProgress>? progress, CancellationToken ct)
    {
        var level = MapLevel(preset);
        await using var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);

        var completed = 0;
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var entry = zip.CreateEntry(item.IsDirectory ? item.EntryName + "/" : item.EntryName, level);
            if (item.Modified.Year is >= 1980 and <= 2107)
            {
                try { entry.LastWriteTime = item.Modified; }
                catch (ArgumentException) { }
            }

            if (!item.IsDirectory)
            {
                await using var input = new FileStream(item.FullPath!, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                await using var output = entry.Open();
                await input.CopyToAsync(output, ct).ConfigureAwait(false);
            }

            completed++;
            progress?.Report(new ArchiveProgress(completed, items.Count, item.EntryName));
        }
    }

    private static async Task WriteTarAsync(string tempPath, List<WorkItem> items, CompressionPreset preset, bool gzip,
        IProgress<ArchiveProgress>? progress, CancellationToken ct)
    {
        await using var file = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        GZipStream? gzipStream = gzip ? new GZipStream(file, MapLevel(preset), leaveOpen: true) : null;
        Stream output = gzipStream is not null ? gzipStream : file;

        try
        {
            await using var writer = new TarWriter(output, TarEntryFormat.Pax, leaveOpen: true);
            var completed = 0;
            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                if (item.IsDirectory)
                {
                    var entry = new PaxTarEntry(TarEntryType.Directory, item.EntryName + "/")
                    {
                        ModificationTime = item.Modified,
                    };
                    await writer.WriteEntryAsync(entry, ct).ConfigureAwait(false);
                }
                else
                {
                    await writer.WriteEntryAsync(item.FullPath!, item.EntryName, ct).ConfigureAwait(false);
                }

                completed++;
                progress?.Report(new ArchiveProgress(completed, items.Count, item.EntryName));
            }
        }
        finally
        {
            if (gzipStream is not null) await gzipStream.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // ---------------------------------------------------------------- deleting ZIP entries

    public static async Task<int> DeleteFromZipAsync(string archivePath, IReadOnlyCollection<string> names, CancellationToken ct = default)
    {
        if (names is null || names.Count == 0) return 0;

        var fullPath = Path.GetFullPath(archivePath);
        var listing = await OpenAsync(fullPath, ct).ConfigureAwait(false);
        if (listing.Kind != ArchiveKind.Zip) throw new ArchiveException("只有 ZIP 压缩文件支持删除条目。");

        var roots = new HashSet<string>(names, StringComparer.Ordinal);
        var remove = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in listing.Entries)
        {
            if (roots.Contains(entry.Name)) { remove.Add(entry.Name); continue; }
            foreach (var root in roots)
            {
                if (entry.Name.StartsWith(root + "/", StringComparison.Ordinal))
                {
                    remove.Add(entry.Name);
                    break;
                }
            }
        }
        if (remove.Count == 0) return 0;

        var temp = Path.Combine(Path.GetDirectoryName(fullPath) ?? ".",
            ".zipster-" + Guid.NewGuid().ToString("N") + ".tmp");
        var removed = 0;
        try
        {
            using (var source = ZipFile.OpenRead(fullPath))
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            using (var destination = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var entry in source.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var name = NormalizeEntryName(entry.FullName);
                    var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || entry.Name.Length == 0;
                    if (remove.Contains(name))
                    {
                        removed++;
                        continue;
                    }

                    ZipArchiveEntry target;
                    if (isDirectory)
                    {
                        target = destination.CreateEntry(entry.FullName);
                        try { target.LastWriteTime = entry.LastWriteTime; }
                        catch (ArgumentException) { }
                    }
                    else
                    {
                        target = destination.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                        // ZipArchive only allows setting the timestamp before the entry is opened for writing.
                        try { target.LastWriteTime = entry.LastWriteTime; }
                        catch (ArgumentException) { }
                        await using var input = entry.Open();
                        await using var output = target.Open();
                        await input.CopyToAsync(output, ct).ConfigureAwait(false);
                    }
                }
            }

            if (removed > 0) File.Move(temp, fullPath, overwrite: true);
            return removed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ArchiveException("删除条目失败：" + ex.Message, ex);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    // ---------------------------------------------------------------- testing / CRC

    public static async Task<ArchiveTestResult> TestAsync(string archivePath,
        IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var files = 0;
        long bytes = 0;

        try
        {
            var listing = await OpenAsync(archivePath, ct).ConfigureAwait(false);
            var total = Math.Max(listing.FileCount, 1);

            switch (listing.Kind)
            {
                case ArchiveKind.Zip:
                {
                    using var zip = ZipFile.OpenRead(listing.Path);
                    foreach (var entry in zip.Entries)
                    {
                        ct.ThrowIfCancellationRequested();
                        var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || entry.Name.Length == 0;
                        if (isDirectory) continue;

                        await using var stream = entry.Open();
                        var (size, crc) = await ReadAllAsync(stream, ct).ConfigureAwait(false);
                        files++;
                        bytes += size;
                        if (entry.Crc32 != crc)
                            return new ArchiveTestResult(false, files, bytes, "CRC 校验失败：" + entry.FullName, stopwatch.Elapsed);
                        progress?.Report(new ArchiveProgress(files, total, NormalizeEntryName(entry.FullName)));
                    }
                    break;
                }
                case ArchiveKind.Tar:
                case ArchiveKind.TarGz:
                {
                    await using var file = new FileStream(listing.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    Stream source = listing.Kind == ArchiveKind.TarGz ? new GZipStream(file, CompressionMode.Decompress) : file;
                    try
                    {
                        using var reader = new TarReader(source, leaveOpen: false);
                        TarEntry? entry;
                        while ((entry = await reader.GetNextEntryAsync(false, ct).ConfigureAwait(false)) is not null)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (!IsRegularTarEntry(entry.EntryType) || entry.DataStream is null) continue;

                            var (size, _) = await ReadAllAsync(entry.DataStream, ct).ConfigureAwait(false);
                            files++;
                            bytes += size;
                            progress?.Report(new ArchiveProgress(files, total, NormalizeEntryName(entry.Name ?? "")));
                        }
                    }
                    finally
                    {
                        if (listing.Kind == ArchiveKind.TarGz) await source.DisposeAsync().ConfigureAwait(false);
                    }
                    break;
                }
                default:
                {
                    using var archive = ArchiveFactory.Open(listing.Path);
                    foreach (var entry in archive.Entries)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (entry.IsDirectory) continue;

                        using var stream = entry.OpenEntryStream();
                        var (size, crc) = await ReadAllAsync(stream, ct).ConfigureAwait(false);
                        files++;
                        bytes += size;
                        if (entry.Crc > 0 && unchecked((uint)entry.Crc) != crc)
                        {
                            var name = listing.Kind == ArchiveKind.GZip ? GzipEntryName(listing.Path) : NormalizeEntryName(entry.Key ?? "");
                            return new ArchiveTestResult(false, files, bytes, "CRC 校验失败：" + name, stopwatch.Elapsed);
                        }
                        progress?.Report(new ArchiveProgress(files, total,
                            listing.Kind == ArchiveKind.GZip ? GzipEntryName(listing.Path) : NormalizeEntryName(entry.Key ?? "")));
                    }
                    break;
                }
            }

            return new ArchiveTestResult(true, files, bytes, null, stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ArchiveTestResult(false, files, bytes, ex.Message, stopwatch.Elapsed);
        }
    }

    private static async Task<(long Size, uint Crc)> ReadAllAsync(Stream stream, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            var state = Crc32.Initial;
            long total = 0;
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
                if (read == 0) break;
                state = Crc32.Update(state, buffer.AsSpan(0, read));
                total += read;
            }
            return (total, Crc32.Complete(state));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // ---------------------------------------------------------------- preview

    public static async Task<ArchivePreview> PreviewAsync(string archivePath, ArchiveEntryInfo entry,
        int maxBytes = DefaultPreviewBytes, CancellationToken ct = default)
    {
        if (entry.IsDirectory) return new ArchivePreview(false, "", false, 0);
        if (entry.IsEncrypted) throw new ArchiveException("不支持加密的压缩文件。");
        if (maxBytes < 0) maxBytes = 0;

        try
        {
            return await PreviewCoreAsync(Path.GetFullPath(archivePath), entry, maxBytes, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ArchiveException("无法预览条目：" + ex.Message, ex);
        }
    }

    private static async Task<ArchivePreview> PreviewCoreAsync(string path, ArchiveEntryInfo entry, int maxBytes, CancellationToken ct)
    {
        var kind = DetectKind(path);
        switch (kind)
        {
            case ArchiveKind.Zip:
            {
                using var zip = ZipFile.OpenRead(path);
                foreach (var item in zip.Entries)
                {
                    if (NormalizeEntryName(item.FullName) != entry.Name) continue;
                    await using var stream = item.Open();
                    return await MakePreviewAsync(stream, entry.Size, maxBytes, ct).ConfigureAwait(false);
                }
                break;
            }
            case ArchiveKind.Tar:
            case ArchiveKind.TarGz:
            {
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                Stream source = kind == ArchiveKind.TarGz ? new GZipStream(file, CompressionMode.Decompress) : file;
                try
                {
                    using var reader = new TarReader(source, leaveOpen: false);
                    TarEntry? item;
                    while ((item = await reader.GetNextEntryAsync(false, ct).ConfigureAwait(false)) is not null)
                    {
                        if (NormalizeEntryName(item.Name ?? "") != entry.Name) continue;
                        if (!IsRegularTarEntry(item.EntryType) || item.DataStream is null) break;
                        return await MakePreviewAsync(item.DataStream, entry.Size, maxBytes, ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    if (kind == ArchiveKind.TarGz) await source.DisposeAsync().ConfigureAwait(false);
                }
                break;
            }
            default:
            {
                using var archive = ArchiveFactory.Open(path);
                string? gzipName = kind == ArchiveKind.GZip ? GzipEntryName(path) : null;
                foreach (var item in archive.Entries)
                {
                    var name = gzipName ?? NormalizeEntryName(item.Key ?? "");
                    if (name != entry.Name) continue;
                    if (item.IsDirectory) break;
                    using var stream = item.OpenEntryStream();
                    return await MakePreviewAsync(stream, entry.Size, maxBytes, ct).ConfigureAwait(false);
                }
                break;
            }
        }

        throw new ArchiveException("找不到条目：" + entry.Name);
    }

    public static async Task<ArchivePreview> PreviewFileAsync(string path, int maxBytes = DefaultPreviewBytes,
        CancellationToken ct = default)
    {
        var info = new FileInfo(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true);
        return await MakePreviewAsync(stream, info.Length, maxBytes, ct).ConfigureAwait(false);
    }

    private static async Task<ArchivePreview> MakePreviewAsync(Stream stream, long totalSize, int maxBytes, CancellationToken ct)
    {
        var limit = Math.Min(maxBytes, 1024 * 1024);
        var wanted = limit + 1;
        var buffer = new byte[wanted];
        var read = 0;
        while (read < wanted)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, wanted - read), ct).ConfigureAwait(false);
            if (n == 0) break;
            read += n;
        }

        var truncated = read > limit;
        if (truncated) read = limit;

        if (TryDecodeText(buffer.AsSpan(0, read), out var text))
            return new ArchivePreview(true, text, truncated, totalSize);
        return new ArchivePreview(false, "", truncated, totalSize);
    }

    private static bool TryDecodeText(ReadOnlySpan<byte> bytes, out string text)
    {
        text = "";
        var data = bytes;

        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) data = data[3..];

        if (data.Length >= 2 && ((data[0] == 0xFF && data[1] == 0xFE) || (data[0] == 0xFE && data[1] == 0xFF)))
        {
            try
            {
                var bigEndian = data[0] == 0xFE;
                var encoding = new UnicodeEncoding(bigEndian, byteOrderMark: false, throwOnInvalidBytes: true);
                text = encoding.GetString(data[2..]);
                return true;
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
        }

        if (data.IndexOf((byte)0) >= 0) return false;

        var control = 0;
        foreach (var b in data)
        {
            if (b < 0x20 && b != (byte)'\t' && b != (byte)'\n' && b != (byte)'\r' && b != (byte)'\f') control++;
        }
        if (data.Length > 0 && control * 100 > data.Length * 5) return false;

        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(data);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
