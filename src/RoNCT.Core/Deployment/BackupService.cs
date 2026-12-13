using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoNCT.Core.Selection;

namespace RoNCT.Core.Deployment;

/// <summary>
/// One entry of the mod-folder snapshot taken before a test run.
/// </summary>
public sealed class ModDirEntry
{
    public long Size { get; set; }
    /// <summary>Unix seconds; same-size rewrites are detected through this field.</summary>
    public long Mtime { get; set; }
    public bool IsDir { get; set; }
    /// <summary>Content hash; only recorded for backed-up mod paks, null otherwise.</summary>
    public string? Sha256 { get; set; }
}

/// <summary>
/// Persisted description of what the mod folder contained when a backup was
/// taken. <see cref="RestoreBackup"/> uses it to put the folder back and to
/// decide which newer files were added by the test run.
/// </summary>
public sealed class BackupManifest
{
    public string CreatedAt { get; set; } = string.Empty;
    public string ModDir { get; set; } = string.Empty;
    public bool BackupEnabled { get; set; }
    public Dictionary<string, ModDirEntry> Files { get; set; } = new();
}

/// <summary>
/// Single-slot backup of the game mod folder: the newest snapshot replaces
/// the previous one. Only mod paks (never base-game paks) are copied; every
/// folder entry is recorded in the manifest so restore can distinguish
/// test-added files from pre-existing ones.
/// </summary>
public static class BackupService
{
    public const string ManifestName = "manifest.json";

    /// <summary>
    /// Names/sizes/timestamps of everything in the mod folder (not its
    /// contents). Used as the cheap before-state for post-run verification.
    /// </summary>
    public static Dictionary<string, ModDirEntry> SnapshotModDir(string modDir)
    {
        var snapshot = new Dictionary<string, ModDirEntry>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(modDir))
        {
            return snapshot;
        }

        foreach (var path in Directory.EnumerateFileSystemEntries(modDir))
        {
            var name = Path.GetFileName(path);
            if (Directory.Exists(path))
            {
                snapshot[name + "/"] = new ModDirEntry { IsDir = true };
            }
            else
            {
                var info = new FileInfo(path);
                snapshot[name] = new ModDirEntry
                {
                    Size = info.Length,
                    Mtime = (long)(info.LastWriteTimeUtc - DateTime.UnixEpoch).TotalSeconds,
                };
            }
        }
        return snapshot;
    }

    /// <summary>
    /// Snapshots the mod folder into <paramref name="backupRoot"/>, replacing
    /// the previous backup. Files over the per-file or total budget are still
    /// recorded in the manifest but not copied — a restore then cannot bring
    /// them back, which callers surface by reporting the manifest path.
    /// </summary>
    public static (string BackupDir, string ManifestPath) CreateBackup(
        string modDir,
        string backupRoot,
        bool backupEnabled,
        long maxFileBytes = 1_500_000_000,
        long maxTotalBytes = 10_000_000_000)
    {
        Directory.CreateDirectory(backupRoot);

        if (backupEnabled)
        {
            foreach (var old in Directory.EnumerateFileSystemEntries(backupRoot))
            {
                try
                {
                    if (File.Exists(old))
                    {
                        File.Delete(old);
                    }
                }
                catch
                {
                    // best effort
                }
            }
        }

        var manifest = new BackupManifest
        {
            CreatedAt = DateTime.Now.ToString("s"),
            ModDir = modDir,
            BackupEnabled = backupEnabled,
            Files = new Dictionary<string, ModDirEntry>(StringComparer.OrdinalIgnoreCase),
        };

        if (Directory.Exists(modDir))
        {
            long total = 0;
            foreach (var path in Directory.EnumerateFileSystemEntries(modDir).ToArray())
            {
                try
                {
                    var name = Path.GetFileName(path);
                    if (Directory.Exists(path))
                    {
                        manifest.Files[name + "/"] = new ModDirEntry { IsDir = true };
                        continue;
                    }
                    if (!SafeBasename(name))
                    {
                        continue;
                    }

                    var info = new FileInfo(path);
                    var entry = new ModDirEntry
                    {
                        Size = info.Length,
                        Mtime = (long)(info.LastWriteTimeUtc - DateTime.UnixEpoch).TotalSeconds,
                    };
                    manifest.Files[name] = entry;

                    if (backupEnabled && PakSource.IsModPak(name) &&
                        info.Length <= maxFileBytes &&
                        total + info.Length <= maxTotalBytes)
                    {
                        File.Copy(path, Path.Combine(backupRoot, name), overwrite: true);
                        using var stream = File.OpenRead(path);
                        entry.Sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
                        total += info.Length;
                    }
                }
                catch (IOException)
                {
                    // skip a file that cannot be read; continue the rest
                }
                catch (UnauthorizedAccessException)
                {
                    // skip access-denied files
                }
            }
        }

        var manifestPath = Path.Combine(backupRoot, ManifestName);
        File.WriteAllText(
            manifestPath,
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        return (backupRoot, manifestPath);
    }

    /// <summary>
    /// Copies every backed-up file from the manifest back into the mod
    /// folder and, when <paramref name="removeNew"/> is set, deletes mod
    /// paks the manifest does not know about (files added since the
    /// snapshot). Files that were skipped by the copy budget are reported
    /// in neither list — they cannot be restored.
    /// </summary>
    public static (List<string> Restored, List<string> Removed) RestoreBackup(
        string backupDir,
        string modDir,
        bool removeNew)
    {
        var manifestPath = Path.Combine(backupDir, ManifestName);
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException($"Backup manifest not found: {manifestPath}");
        }

        var manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifestPath))
            ?? new BackupManifest();
        Directory.CreateDirectory(modDir);

        var restored = new List<string>();
        foreach (var (name, entry) in manifest.Files)
        {
            if (entry.IsDir || !SafeBasename(name))
            {
                continue;
            }
            var source = Path.Combine(backupDir, name);
            if (File.Exists(source))
            {
                try
                {
                    File.Copy(source, Path.Combine(modDir, name), overwrite: true);
                    restored.Add(name);
                }
                catch (IOException)
                {
                    // skip
                }
            }
        }

        var removed = new List<string>();
        if (removeNew && Directory.Exists(modDir))
        {
            foreach (var path in Directory.EnumerateFiles(modDir, "*.pak"))
            {
                var name = Path.GetFileName(path);
                if (PakSource.IsModPak(name) &&
                    !manifest.Files.ContainsKey(name))
                {
                    try
                    {
                        File.Delete(path);
                        removed.Add(name);
                    }
                    catch (IOException)
                    {
                        // skip
                    }
                }
            }
        }
        return (restored, removed);
    }

    /// <summary>
    /// Compares the folder's current state against a prior
    /// <see cref="SnapshotModDir"/> and returns human-readable diffs
    /// ("added:", "missing:", "size-changed:", "modified:", "type-changed:").
    /// "modified:" catches same-size rewrites via mtime only; content-level
    /// drift without an mtime change is not detected.
    /// </summary>
    public static List<string> VerifyDirState(
        string modDir,
        IReadOnlyDictionary<string, ModDirEntry> before)
    {
        var after = SnapshotModDir(modDir);
        var diffs = new List<string>();
        foreach (var name in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (!before.ContainsKey(name))
            {
                diffs.Add($"added: {name}");
            }
            else if (!after.ContainsKey(name))
            {
                diffs.Add($"missing: {name}");
            }
            else
            {
                var b = before[name];
                var a = after[name];
                if (b.IsDir || a.IsDir)
                {
                    if (b.IsDir != a.IsDir)
                    {
                        diffs.Add($"type-changed: {name}");
                    }
                    continue;
                }
                if (b.Size != a.Size)
                {
                    diffs.Add($"size-changed: {name}");
                }
                else if (b.Mtime != a.Mtime)
                {
                    diffs.Add($"modified: {name}");
                }
            }
        }
        return diffs;
    }

    /// <summary>
    /// True when the name is safe to join onto a directory without escaping
    /// it (guards manifest contents and parked file names against path
    /// traversal like "../escape.pak").
    /// </summary>
    public static bool SafeBasename(string name) =>
        !string.IsNullOrEmpty(name) &&
        name is not "." and not ".." &&
        !name.Contains('/') &&
        !name.Contains('\\') &&
        !name.Contains("..");

    public static string Sha256(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
