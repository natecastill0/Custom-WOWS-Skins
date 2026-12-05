using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace WorldOfSkins.Core;

/// <summary>A file held in a package of the game.</summary>
/// <param name="Path">Path inside the game, with forward slashes and no leading slash.</param>
/// <param name="Package">File name of the package in <c>res_packages</c>.</param>
/// <param name="Offset">Where the bytes of the file start in the package.</param>
/// <param name="Size">Number of bytes the file takes in the package.</param>
/// <param name="UnpackedSize">Number of bytes of the file itself.</param>
/// <param name="Checksum">Checksum of the file as the index of the game states it.</param>
/// <param name="IsCompressed">True when the bytes in the package are deflated.</param>
public sealed record PackedFile(string Path, string Package, long Offset, int Size, int UnpackedSize, uint Checksum, bool IsCompressed);

/// <summary>
/// One index file of the game (<c>.idx</c>): the names of files and folders, where each file lies in a package,
/// and the names of the packages. The layout follows the reader of WoWS Toolkit (wowsunpack, MIT licence).
/// </summary>
public sealed class PackageIndex
{
    /// <summary>The first four bytes of an index file, <c>ISFP</c>.</summary>
    public const uint Magic = 0x50465349;

    /// <summary>The layout of current clients.</summary>
    public const uint CurrentVersion = 0x02000000;

    /// <summary>The layout of older clients.</summary>
    public const uint LegacyVersion = 0x01010004;

    /// <summary>The parent of an entry at the top of the tree.</summary>
    public const ulong RootParent = 0xdbb1a1d1b108b927;

    /// <summary>Where the tables start; the pointers of the table list count from here.</summary>
    internal const int TablesStart = 16;

    public sealed record Entry(ulong Id, ulong Parent, string Name);

    public sealed record Location(ulong Entry, ulong Volume, long Offset, int Size, int UnpackedSize, uint Checksum, ulong Compression);

    public sealed record Volume(ulong Id, string Name);

    private PackageIndex(List<Entry> entries, List<Location> locations, List<Volume> volumes)
    {
        Entries = entries;
        Locations = locations;
        Volumes = volumes;
    }

    public IReadOnlyList<Entry> Entries { get; }
    public IReadOnlyList<Location> Locations { get; }
    public IReadOnlyList<Volume> Volumes { get; }

    /// <summary>Reads an index file. Throws <see cref="InvalidDataException"/> when the bytes are not one.</summary>
    public static PackageIndex Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < TablesStart + 24) throw new InvalidDataException($"{data.Length} bytes are too few for an index file.");
        if (U32(data, 0) != Magic) throw new InvalidDataException("The file does not start with ISFP.");
        uint version = U32(data, 4);
        return version switch
        {
            CurrentVersion => ParseCurrent(data),
            LegacyVersion => ParseLegacy(data),
            _ => throw new InvalidDataException($"The index has the version 0x{version:X8}, which is not known."),
        };
    }

    private static PackageIndex ParseCurrent(ReadOnlySpan<byte> data)
    {
        int entryCount = Count(data, TablesStart), locationCount = Count(data, TablesStart + 4), volumeCount = Count(data, TablesStart + 8);
        int entryTable = Table(data, U64(data, TablesStart + 16), entryCount, 32);
        int locationTable = Table(data, U64(data, TablesStart + 24), locationCount, 48);
        int volumeTable = Table(data, U64(data, TablesStart + 32), volumeCount, 24);

        var entries = new List<Entry>(entryCount);
        for (int i = 0; i < entryCount; i++)
        {
            int at = entryTable + i * 32;
            // The name is found from the start of its own record.
            entries.Add(new Entry(U64(data, at + 16), U64(data, at + 24), Text(data, Add(at, U64(data, at + 8)), int.MaxValue)));
        }
        var locations = new List<Location>(locationCount);
        for (int i = 0; i < locationCount; i++)
        {
            int at = locationTable + i * 48;
            locations.Add(new Location(U64(data, at), U64(data, at + 8), Offset(U64(data, at + 16)), Size(data, at + 32),
                Size(data, at + 40), U32(data, at + 36), U64(data, at + 24)));
        }
        var volumes = new List<Volume>(volumeCount);
        for (int i = 0; i < volumeCount; i++)
        {
            int at = volumeTable + i * 24;
            volumes.Add(new Volume(U64(data, at + 16), VolumeName(Text(data, Add(at, U64(data, at + 8)), int.MaxValue))));
        }
        return new PackageIndex(entries, locations, volumes);
    }

    private static PackageIndex ParseLegacy(ReadOnlySpan<byte> data)
    {
        int entryCount = Count(data, TablesStart), locationCount = Count(data, TablesStart + 8), volumeCount = Count(data, TablesStart + 16);
        int entryTable = Table(data, U32(data, TablesStart + 4), entryCount, 24);
        int locationTable = Table(data, U32(data, TablesStart + 12), locationCount, 48);
        int volumeTable = Table(data, U32(data, TablesStart + 20), volumeCount, 16);

        var entries = new List<Entry>(entryCount);
        for (int i = 0; i < entryCount; i++)
        {
            int at = entryTable + i * 24;
            // The name is found from the field that points to it.
            entries.Add(new Entry(U64(data, at), U64(data, at + 8), Text(data, Add(at + 16, U32(data, at + 20)), Count(data, at + 16))));
        }
        var locations = new List<Location>(locationCount);
        for (int i = 0; i < locationCount; i++)
        {
            int at = locationTable + i * 48;
            locations.Add(new Location(U64(data, at + 32), U64(data, at + 40), Offset(U64(data, at)), Size(data, at + 12),
                Size(data, at + 20), U32(data, at + 16), U64(data, at + 24)));
        }
        var volumes = new List<Volume>(volumeCount);
        for (int i = 0; i < volumeCount; i++)
        {
            int at = volumeTable + i * 16;
            volumes.Add(new Volume(U64(data, at), VolumeName(Text(data, Add(at + 8, U32(data, at + 12)), Count(data, at + 8)))));
        }
        return new PackageIndex(entries, locations, volumes);
    }

    /// <summary>Older indexes name a package as <c>//.//name.pkg</c>.</summary>
    private static string VolumeName(string name) => name.StartsWith("//.//", StringComparison.Ordinal) ? name[5..] : name;

    private static uint U32(ReadOnlySpan<byte> data, int at)
    {
        if (at < 0 || at > data.Length - 4) throw new InvalidDataException($"The index ends before the field at byte {at}.");
        return BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
    }

    private static ulong U64(ReadOnlySpan<byte> data, int at)
    {
        if (at < 0 || at > data.Length - 8) throw new InvalidDataException($"The index ends before the field at byte {at}.");
        return BinaryPrimitives.ReadUInt64LittleEndian(data[at..]);
    }

    private static int Count(ReadOnlySpan<byte> data, int at)
    {
        uint value = U32(data, at);
        return value <= int.MaxValue ? (int)value : throw new InvalidDataException($"The count {value} at byte {at} is too large.");
    }

    private static int Size(ReadOnlySpan<byte> data, int at)
    {
        uint value = U32(data, at);
        return value <= int.MaxValue ? (int)value : throw new InvalidDataException($"The file size {value} at byte {at} is too large.");
    }

    private static long Offset(ulong value) =>
        value <= long.MaxValue ? (long)value : throw new InvalidDataException($"The package offset {value} is too large.");

    private static int Add(int start, ulong pointer) =>
        pointer <= int.MaxValue && start <= int.MaxValue - (int)pointer
            ? start + (int)pointer
            : throw new InvalidDataException($"The pointer {pointer} at byte {start} leads out of the index.");

    /// <summary>The start of a table whose pointer counts from the start of the tables.</summary>
    private static int Table(ReadOnlySpan<byte> data, ulong pointer, int count, int recordSize)
    {
        int start = Add(TablesStart, pointer);
        if ((long)start + (long)count * recordSize > data.Length)
            throw new InvalidDataException($"A table of {count} records at byte {start} does not fit into the {data.Length} bytes of the index.");
        return start;
    }

    /// <summary>Text up to its zero byte, or up to <paramref name="most"/> bytes.</summary>
    private static string Text(ReadOnlySpan<byte> data, int at, int most)
    {
        if (at < 0 || at > data.Length) throw new InvalidDataException($"A name at byte {at} lies outside the index.");
        var rest = data[at..];
        if (most < rest.Length) rest = rest[..most];
        int end = rest.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? rest : rest[..end]);
    }
}

/// <summary>
/// The packages of an installed game: the index files of a build (<c>bin\&lt;build&gt;\idx</c>) and the package
/// files they point into (<c>res_packages</c>).
/// </summary>
public sealed class GamePackages
{
    private GamePackages(string packageFolder, List<PackedFile> files, List<string> faults)
    {
        PackageFolder = packageFolder;
        Files = files;
        Faults = faults;
    }

    /// <summary>The folder of the package files.</summary>
    public string PackageFolder { get; }

    /// <summary>Every file the indexes name, sorted by path.</summary>
    public IReadOnlyList<PackedFile> Files { get; }

    /// <summary>The index files that could not be read, each with the reason.</summary>
    public IReadOnlyList<string> Faults { get; }

    /// <summary>The folder of the index files of a build.</summary>
    public static string IndexFolder(string gameRoot, string build) => Path.Combine(gameRoot, "bin", build, "idx");

    /// <summary>Reads the indexes of the build of an installed game. See <see cref="Open(string, string, Func{string, bool}?)"/>.</summary>
    public static GamePackages Open(GameInstall install, Func<string, bool>? wanted = null) =>
        Open(IndexFolder(install.Root, install.Build), Path.Combine(install.Root, "res_packages"), wanted);

    /// <summary>
    /// Reads every index file of a folder. An index that cannot be read is listed in <see cref="Faults"/>.
    /// With <paramref name="wanted"/>, only the files whose path it accepts are kept.
    /// </summary>
    public static GamePackages Open(string indexFolder, string packageFolder, Func<string, bool>? wanted = null)
    {
        if (!Directory.Exists(indexFolder)) throw new DirectoryNotFoundException($"The game has no index folder at {indexFolder}.");
        var indexes = new List<PackageIndex>();
        var faults = new List<string>();
        foreach (string file in Directory.EnumerateFiles(indexFolder, "*.idx").Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                indexes.Add(PackageIndex.Parse(File.ReadAllBytes(file)));
            }
            catch (InvalidDataException ex)
            {
                faults.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }
        return new GamePackages(packageFolder, Combine(indexes, wanted), faults);
    }

    /// <summary>
    /// The files of a set of indexes with their full paths. An entry named again by a later index replaces the
    /// earlier one. A file whose name or package would lead out of a folder is left out.
    /// </summary>
    public static List<PackedFile> Combine(IEnumerable<PackageIndex> indexes, Func<string, bool>? wanted = null)
    {
        var entries = new Dictionary<ulong, PackageIndex.Entry>();
        var locations = new Dictionary<ulong, PackageIndex.Location>();
        var volumes = new Dictionary<ulong, string>();
        foreach (var index in indexes)
        {
            foreach (var entry in index.Entries) entries[entry.Id] = entry;
            foreach (var location in index.Locations) locations[location.Entry] = location;
            foreach (var volume in index.Volumes) volumes[volume.Id] = volume.Name;
        }

        var folders = new Dictionary<ulong, string?>();
        var files = new Dictionary<string, PackedFile>(StringComparer.Ordinal);
        foreach (var (id, location) in locations)
        {
            if (!entries.TryGetValue(id, out var entry) || !volumes.TryGetValue(location.Volume, out string? package)) continue;
            if (!IsFileName(package) || !IsSafeName(entry.Name)) continue;
            string? folder = entry.Parent == PackageIndex.RootParent ? "" : FolderPath(entry.Parent, entries, folders, 0);
            if (folder is null) continue;
            string path = folder.Length == 0 ? entry.Name : $"{folder}/{entry.Name}";
            if (wanted is not null && !wanted(path)) continue;
            files[path] = new PackedFile(path, package, location.Offset, location.Size, location.UnpackedSize, location.Checksum, location.Compression != 0);
        }
        return [.. files.Values.OrderBy(f => f.Path, StringComparer.Ordinal)];
    }

    /// <summary>The path of a folder entry, or null when its chain of parents is broken or has an unsafe name.</summary>
    private static string? FolderPath(ulong id, Dictionary<ulong, PackageIndex.Entry> entries, Dictionary<ulong, string?> known, int depth)
    {
        if (known.TryGetValue(id, out string? path)) return path;
        // A chain of parents that never reaches the top is a loop.
        if (depth > 128 || !entries.TryGetValue(id, out var entry) || !IsSafeName(entry.Name)) return known[id] = null;
        string? parent = entry.Parent == PackageIndex.RootParent ? "" : FolderPath(entry.Parent, entries, known, depth + 1);
        return known[id] = parent is null ? null : parent.Length == 0 ? entry.Name : $"{parent}/{entry.Name}";
    }

    /// <summary>True for a name whose parts, split at slashes, are plain file or folder names.</summary>
    private static bool IsSafeName(string name)
    {
        if (name.Length == 0) return false;
        foreach (string part in name.Split('/', '\\'))
        {
            if (part.Length == 0 || part is "." or ".." || part.AsSpan().IndexOfAny(Forbidden) >= 0 || part.EndsWith(' ') || part.EndsWith('.')) return false;
        }
        return true;
    }

    private static bool IsFileName(string name) => !name.Contains('/') && !name.Contains('\\') && IsSafeName(name);

    private static readonly System.Buffers.SearchValues<char> Forbidden = System.Buffers.SearchValues.Create(
        [':', '*', '?', '"', '<', '>', '|', .. Enumerable.Range(0, 32).Select(i => (char)i)]);

    /// <summary>True for the model file of a ship: a <c>.geometry</c> file in the <c>ship</c> folder of a nation.</summary>
    public static bool IsShipGeometry(string path)
    {
        if (!IsGameplayGeometry(path)) return false;
        string[] parts = path.Split('/');
        return parts.Length > 4 && parts[3].Equals("ship", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True for a <c>.geometry</c> file of ships, guns, aircraft, and other equipment.</summary>
    public static bool IsGameplayGeometry(string path) =>
        path.StartsWith("content/gameplay/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".geometry", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a file out of its package. Throws <see cref="InvalidDataException"/> when the package does not hold it.</summary>
    public byte[] Read(PackedFile file)
    {
        string package = Path.Combine(PackageFolder, file.Package);
        using var stream = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Offset < 0 || file.Size < 0 || file.Offset + file.Size > stream.Length)
            throw new InvalidDataException($"{file.Package} ends before the {file.Size} bytes at {file.Offset} of {file.Path}.");
        var packed = new byte[file.Size];
        stream.Position = file.Offset;
        stream.ReadExactly(packed);
        if (!file.IsCompressed) return packed;

        using var unpacked = new MemoryStream(Math.Max(file.UnpackedSize, 0));
        using (var deflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress))
        {
            deflate.CopyTo(unpacked);
        }
        return unpacked.ToArray();
    }
}

/// <summary>Counts of a run of <see cref="PackageExport"/>.</summary>
/// <param name="Written">Files written to the folder.</param>
/// <param name="Unchanged">Files left as they were: the folder holds them from an earlier run and the game did not change them.</param>
/// <param name="Bytes">Bytes written.</param>
/// <param name="Failed">Files that could not be read or written, each with the reason.</param>
/// <param name="SizeDiffers">Files written with a size other than the index states.</param>
/// <param name="Cancelled">True when the run was stopped before the last file.</param>
public sealed record PackageExportResult(int Written, int Unchanged, long Bytes, IReadOnlyList<string> Failed, IReadOnlyList<string> SizeDiffers, bool Cancelled);

/// <summary>State of a run of <see cref="PackageExport"/>.</summary>
public readonly record struct PackageExportProgress(int Done, int Total, string Path);

/// <summary>Copies files out of the packages of the game into a folder, with the folders of the game.</summary>
public static class PackageExport
{
    /// <summary>The list of the files a folder holds from earlier runs, with size and checksum of each.</summary>
    public const string ListName = "worldofskins-files.json";

    private sealed record Listed(int Size, uint Checksum);

    /// <summary>The files of <paramref name="files"/> an earlier run left in the folder and the game did not change.</summary>
    public static int CountUnchanged(IReadOnlyCollection<PackedFile> files, string folder)
    {
        var list = LoadList(folder);
        return files.Count(f => IsUnchanged(f, folder, list));
    }

    /// <summary>
    /// Writes each file to <paramref name="folder"/> under its path in the game. A file an earlier run wrote is
    /// left alone while the index states the same size and checksum for it. A file that fails is listed and the
    /// run goes on.
    /// </summary>
    public static PackageExportResult Extract(GamePackages packages, IReadOnlyList<PackedFile> files, string folder,
        IProgress<PackageExportProgress>? progress = null, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(folder);
        string root = Path.GetFullPath(folder);
        var list = LoadList(root);
        var failed = new List<string>();
        var differs = new List<string>();
        int written = 0, unchanged = 0, done = 0;
        long bytes = 0;
        bool cancelled = false;
        try
        {
            foreach (var file in files)
            {
                if (cancel.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }
                progress?.Report(new PackageExportProgress(done, files.Count, file.Path));
                done++;
                if (IsUnchanged(file, root, list))
                {
                    unchanged++;
                    continue;
                }
                try
                {
                    string target = Target(root, file.Path);
                    byte[] data = packages.Read(file);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    // Written beside the target first, so that a stopped run leaves no cut-off file under the real name.
                    string partial = target + ".part";
                    File.WriteAllBytes(partial, data);
                    File.Move(partial, target, overwrite: true);
                    written++;
                    bytes += data.Length;
                    if (data.Length == file.UnpackedSize) list[file.Path] = new Listed(file.UnpackedSize, file.Checksum);
                    else
                    {
                        list.Remove(file.Path);
                        differs.Add($"{file.Path}: {data.Length} bytes, the index states {file.UnpackedSize}");
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    failed.Add($"{file.Path}: {ex.Message}");
                }
            }
        }
        finally
        {
            SaveList(root, list);
        }
        progress?.Report(new PackageExportProgress(done, files.Count, ""));
        return new PackageExportResult(written, unchanged, bytes, failed, differs, cancelled);
    }

    /// <summary>The place of a game path below the folder. The path was checked when the indexes were read.</summary>
    private static string Target(string root, string path)
    {
        string target = Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
        string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return target.StartsWith(prefix, StringComparison.Ordinal) ? target : throw new InvalidDataException("The path leads out of the folder.");
    }

    private static bool IsUnchanged(PackedFile file, string folder, Dictionary<string, Listed> list)
    {
        if (!list.TryGetValue(file.Path, out var listed) || listed.Size != file.UnpackedSize || listed.Checksum != file.Checksum) return false;
        try
        {
            var info = new FileInfo(Target(Path.GetFullPath(folder), file.Path));
            return info.Exists && info.Length == file.UnpackedSize;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static Dictionary<string, Listed> LoadList(string folder)
    {
        try
        {
            string file = Path.Combine(folder, ListName);
            if (File.Exists(file) && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Listed>>(File.ReadAllText(file)) is { } list)
                return new Dictionary<string, Listed>(list.Where(pair => pair.Value is not null), StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // A list that cannot be read counts as empty: every file is written again.
        }
        return new Dictionary<string, Listed>(StringComparer.Ordinal);
    }

    private static void SaveList(string folder, Dictionary<string, Listed> list)
    {
        try
        {
            var sorted = new SortedDictionary<string, Listed>(list, StringComparer.Ordinal);
            File.WriteAllText(Path.Combine(folder, ListName), System.Text.Json.JsonSerializer.Serialize(sorted));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the list the next run writes every file again.
        }
    }
}

/// <summary>
/// Writes an index file and its package in the layout of the game. The tests and the smoke test make a game
/// folder with it; the app does not write packages of the game.
/// </summary>
public static class PackageWriter
{
    /// <summary>
    /// Writes <paramref name="files"/> (game path and content) into one package, and returns the bytes of the
    /// index that names them. A file whose path ends in <c>.raw</c> is stored as it is, every other one deflated.
    /// The ids of files, folders, and the package come from their names, as in the game: the same path has the
    /// same id in every index, and different paths do not share one.
    /// </summary>
    public static byte[] Write(string packageFile, IReadOnlyList<(string Path, byte[] Data)> files, bool legacy = false)
    {
        ulong volumeId = Id("package:" + Path.GetFileName(packageFile));
        var entries = new List<PackageIndex.Entry>();
        var folderIds = new Dictionary<string, ulong>(StringComparer.Ordinal);
        var locations = new List<PackageIndex.Location>();
        using (var package = new FileStream(packageFile, FileMode.Create, FileAccess.Write))
        {
            foreach (var (path, data) in files)
            {
                string[] parts = path.Split('/');
                ulong parent = PackageIndex.RootParent;
                string folder = "";
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    folder = folder.Length == 0 ? parts[i] : $"{folder}/{parts[i]}";
                    if (!folderIds.TryGetValue(folder, out ulong id))
                    {
                        id = Id(folder);
                        folderIds[folder] = id;
                        entries.Add(new PackageIndex.Entry(id, parent, parts[i]));
                    }
                    parent = id;
                }
                ulong fileId = Id(path);
                entries.Add(new PackageIndex.Entry(fileId, parent, parts[^1]));
                bool stored = path.EndsWith(".raw", StringComparison.Ordinal);
                byte[] packed = stored ? data : Deflate(data);
                locations.Add(new PackageIndex.Location(fileId, volumeId, package.Position, packed.Length, data.Length, Checksum(data), stored ? 0UL : 5UL));
                package.Write(packed);
            }
        }
        string packageName = Path.GetFileName(packageFile);
        return legacy ? LegacyIndex(entries, locations, volumeId, packageName) : CurrentIndex(entries, locations, volumeId, packageName);
    }

    private static byte[] CurrentIndex(List<PackageIndex.Entry> entries, List<PackageIndex.Location> locations, ulong volumeId, string packageName)
    {
        // Tables: entries (32 bytes each), their names, locations (48 each), the volume (24), its name.
        int entryTable = PackageIndex.TablesStart + 40;
        int names = entryTable + entries.Count * 32;
        var nameBytes = entries.Select(e => Encoding.UTF8.GetBytes(e.Name + "\0")).ToList();
        int locationTable = names + nameBytes.Sum(n => n.Length);
        int volumeTable = locationTable + locations.Count * 48;
        byte[] volumeName = Encoding.UTF8.GetBytes(packageName + "\0");
        var data = new byte[volumeTable + 24 + volumeName.Length];
        var span = data.AsSpan();
        Header(span, PackageIndex.CurrentVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], (uint)entries.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], (uint)locations.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], 1);
        BinaryPrimitives.WriteUInt64LittleEndian(span[32..], (ulong)(entryTable - PackageIndex.TablesStart));
        BinaryPrimitives.WriteUInt64LittleEndian(span[40..], (ulong)(locationTable - PackageIndex.TablesStart));
        BinaryPrimitives.WriteUInt64LittleEndian(span[48..], (ulong)(volumeTable - PackageIndex.TablesStart));
        int nameAt = names;
        for (int i = 0; i < entries.Count; i++)
        {
            int at = entryTable + i * 32;
            BinaryPrimitives.WriteUInt64LittleEndian(span[at..], (ulong)nameBytes[i].Length);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 8)..], (ulong)(nameAt - at));
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 16)..], entries[i].Id);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 24)..], entries[i].Parent);
            nameBytes[i].CopyTo(span[nameAt..]);
            nameAt += nameBytes[i].Length;
        }
        for (int i = 0; i < locations.Count; i++)
        {
            int at = locationTable + i * 48;
            var l = locations[i];
            BinaryPrimitives.WriteUInt64LittleEndian(span[at..], l.Entry);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 8)..], l.Volume);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 16)..], (ulong)l.Offset);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 24)..], l.Compression);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 32)..], (uint)l.Size);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 36)..], l.Checksum);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 40)..], (uint)l.UnpackedSize);
        }
        BinaryPrimitives.WriteUInt64LittleEndian(span[volumeTable..], (ulong)volumeName.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(span[(volumeTable + 8)..], 24);
        BinaryPrimitives.WriteUInt64LittleEndian(span[(volumeTable + 16)..], volumeId);
        volumeName.CopyTo(span[(volumeTable + 24)..]);
        return data;
    }

    private static byte[] LegacyIndex(List<PackageIndex.Entry> entries, List<PackageIndex.Location> locations, ulong volumeId, string packageName)
    {
        // Tables: entries (24 bytes each), their names, locations (48 each), the volume (16), its name.
        int entryTable = PackageIndex.TablesStart + 24;
        int names = entryTable + entries.Count * 24;
        var nameBytes = entries.Select(e => Encoding.UTF8.GetBytes(e.Name + "\0")).ToList();
        int locationTable = names + nameBytes.Sum(n => n.Length);
        int volumeTable = locationTable + locations.Count * 48;
        byte[] volumeName = Encoding.UTF8.GetBytes("//.//" + packageName + "\0");
        var data = new byte[volumeTable + 16 + volumeName.Length];
        var span = data.AsSpan();
        Header(span, PackageIndex.LegacyVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], (uint)entries.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], (uint)(entryTable - PackageIndex.TablesStart));
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)locations.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)(locationTable - PackageIndex.TablesStart));
        BinaryPrimitives.WriteUInt32LittleEndian(span[32..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[36..], (uint)(volumeTable - PackageIndex.TablesStart));
        int nameAt = names;
        for (int i = 0; i < entries.Count; i++)
        {
            int at = entryTable + i * 24;
            BinaryPrimitives.WriteUInt64LittleEndian(span[at..], entries[i].Id);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 8)..], entries[i].Parent);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 16)..], (uint)nameBytes[i].Length);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 20)..], (uint)(nameAt - (at + 16)));
            nameBytes[i].CopyTo(span[nameAt..]);
            nameAt += nameBytes[i].Length;
        }
        for (int i = 0; i < locations.Count; i++)
        {
            int at = locationTable + i * 48;
            var l = locations[i];
            BinaryPrimitives.WriteUInt64LittleEndian(span[at..], (ulong)l.Offset);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 12)..], (uint)l.Size);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 16)..], l.Checksum);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 20)..], (uint)l.UnpackedSize);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 24)..], l.Compression);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 32)..], l.Entry);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(at + 40)..], l.Volume);
        }
        BinaryPrimitives.WriteUInt64LittleEndian(span[volumeTable..], volumeId);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(volumeTable + 8)..], (uint)volumeName.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(volumeTable + 12)..], 8);
        volumeName.CopyTo(span[(volumeTable + 16)..]);
        return data;
    }

    private static void Header(Span<byte> span, uint version)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(span, PackageIndex.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], version);
        // Bytes 8 to 15 hold a hash of the tables and the word size, which the reader does not use.
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], 0x00400002);
    }

    private static byte[] Deflate(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflate.Write(data);
        }
        return packed.ToArray();
    }

    /// <summary>An id for a name. The game has ids of its own, which the reader takes as they are.</summary>
    private static ulong Id(string name)
    {
        ulong hash = 14695981039346656037;
        foreach (byte b in Encoding.UTF8.GetBytes(name)) hash = (hash ^ b) * 1099511628211;
        return hash;
    }

    /// <summary>A stand-in for the checksum of the game: it changes when the content does.</summary>
    private static uint Checksum(byte[] data)
    {
        uint hash = 2166136261;
        foreach (byte b in data) hash = (hash ^ b) * 16777619;
        return hash;
    }
}
