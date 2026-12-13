namespace RoNCT.Core.Selection;

public sealed record ModItem(string FilePath, string FileName, long SizeBytes);

public static class PakSource
{
    private static readonly string[] ModSubFolders = { "mod.io", "~Mods", "Mods" };

    public static IReadOnlyList<ModItem> FromFolder(string folderPath)
    {
        if (!Directory.Exists(folderPath))
        {
            return Array.Empty<ModItem>();
        }

        var root = Path.GetFullPath(folderPath);
        var pending = new Stack<string>();
        pending.Push(root);
        var files = new List<string>();

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(current))
                {
                    var attributes = File.GetAttributes(sub);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        // Never follow junctions/symlinks outside the folder.
                        continue;
                    }
                    var fullSub = Path.GetFullPath(sub);
                    if (fullSub.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        pending.Push(fullSub);
                    }
                }
                files.AddRange(
                    Directory.EnumerateFiles(current, "*.pak"));
            }
            catch (IOException)
            {
                // Skip a directory that cannot be read.
            }
            catch (UnauthorizedAccessException)
            {
                // Skip access-denied directories.
            }
        }

        return DedupByFileName(ToEntries(
                files.Where(path => IsModPak(Path.GetFileName(path))))
            .ToList())
            .OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IReadOnlyList<ModItem> FromFiles(IEnumerable<string> filePaths)
    {
        return DedupByFileName(ToEntries(filePaths
                .Where(File.Exists)
                .Where(path => string.Equals(
                    Path.GetExtension(path), ".pak", StringComparison.OrdinalIgnoreCase))
                .Where(path => IsModPak(Path.GetFileName(path)))
                .ToList()))
            .ToArray();
    }

    public static IReadOnlyList<ModItem> FromGamePaksFolder(string gamePaksPath)
    {
        if (!Directory.Exists(gamePaksPath))
        {
            return Array.Empty<ModItem>();
        }

        var mods = Directory
            .EnumerateFiles(gamePaksPath, "*.pak", SearchOption.TopDirectoryOnly)
            .Where(path => IsModPak(Path.GetFileName(path)));

        foreach (var subFolder in ModSubFolders)
        {
            var subPath = Path.Combine(gamePaksPath, subFolder);
            if (!Directory.Exists(subPath))
            {
                continue;
            }

            mods = mods.Concat(
                Directory.EnumerateFiles(subPath, "*.pak", SearchOption.TopDirectoryOnly));
        }

        return DedupByFileName(ToEntries(mods).ToList())
            .OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static bool IsModPak(string fileName)
    {
        return fileName.EndsWith(".pak", StringComparison.OrdinalIgnoreCase) &&
            !System.Text.RegularExpressions.Regex.IsMatch(
                fileName,
                @"^pakchunk[0-9]+-Windows(?:NoEditor)?(?:_.*)?\.pak$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private sealed record PakEntry(string FilePath, string FileName, long SizeBytes, DateTime MtimeUtc);

    private static List<PakEntry> ToEntries(IEnumerable<string> paths)
    {
        var entries = new List<PakEntry>();
        foreach (var path in paths)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists)
                {
                    entries.Add(new PakEntry(
                        info.FullName, info.Name, info.Length, info.LastWriteTimeUtc));
                }
            }
            catch (IOException)
            {
                // unreadable metadata: skip this candidate
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return entries;
    }

    /// <summary>
    /// Recursive folder scans can meet the same mod name twice (an extracted
    /// copy, a backup subfolder). Two files named X.pak would arrive as a
    /// duplicate-name conflict; the most recently written copy wins instead.
    /// </summary>
    private static IEnumerable<ModItem> DedupByFileName(IReadOnlyList<PakEntry> entries)
    {
        var byName = new Dictionary<string, PakEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (!byName.TryGetValue(entry.FileName, out var best) ||
                entry.MtimeUtc > best.MtimeUtc)
            {
                byName[entry.FileName] = entry;
            }
        }
        return byName.Values
            .Select(entry => new ModItem(entry.FilePath, entry.FileName, entry.SizeBytes));
    }
}
