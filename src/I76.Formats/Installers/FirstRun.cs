using System.Globalization;
using I76.Formats.Vfs;

namespace I76.Formats.Installers;

/// <summary>A folder the player picked on the no-install screen: the installs in it (or one level down), else what is wrong, in plain words.</summary>
public sealed record FolderCheck(string Picked, IReadOnlyList<(string Dir, GogGame Game)> Found, string? Problem)
{
    public bool Ok => Found.Count > 0;
}

/// <summary>
/// "I have the game in a folder...": checks a picked folder (read only, never written to). An install is a folder holding
/// I76.ZFS (or nitro.zfs) whose archive header reads; the picked folder itself counts, else its subfolders, so picking the
/// folder above the game ("Games", "GOG Galaxy\Games") works too.
/// </summary>
public static class GameFolder
{
    public static FolderCheck Inspect(string picked)
    {
        var found = new List<(string, GogGame)>();
        if (string.IsNullOrEmpty(picked) || !Directory.Exists(picked))
            return new(picked, found, "That folder isn't there.");
        string? damaged = null;
        void Try(string dir)
        {
            if (GameDiscovery.InstallKind(dir) is not { } g) return;
            if (ArchiveProblem(dir, g) is { } p) { damaged ??= p; return; }
            if (!found.Any(f => f.Item2 == g)) found.Add((dir, g));
        }
        Try(picked);
        List<string> subs;
        try { subs = Directory.EnumerateDirectories(picked).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(picked, found, found.Count > 0 ? null : $"I26 can't look inside that folder: {ex.Message}");
        }
        if (found.Count == 0) foreach (var d in subs) Try(d);
        found.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        if (found.Count > 0) return new(picked, found, null);
        if (damaged is not null) return new(picked, found, damaged);
        return new(picked, found, Explain(picked));
    }

    /// <summary>The archive's header and directory read (a truncated or half-copied I76.ZFS fails here); null when fine.</summary>
    public static string? ArchiveProblem(string dir, GogGame g)
    {
        var name = g == GogGame.Nitro ? "nitro.zfs" : "I76.ZFS";
        try
        {
            var path = new GameInstall(dir).FindFile(name);
            if (path is null) return null;   // (a Nitro folder found by nitshell.dll)
            _ = new ZfsArchive(path);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return $"{name} is in {dir} but can't be read (damaged, or not completely copied).";
        }
    }

    /// <summary>Why a folder with no install in it isn't one: an installer, the game's program without its data, or nothing of the game.</summary>
    static string Explain(string dir)
    {
        List<string> names;
        try { names = Directory.EnumerateFiles(dir).Select(f => Path.GetFileName(f)).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { names = []; }
        bool Has(string n) => names.Any(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (names.FirstOrDefault(n => GameDiscovery.InstallerKindByName(n) is not null) is { } setup)
            return $"This folder holds the GOG installer ({setup}), not the installed game. Use \"I have the GOG installer...\" for it.";
        if (Has("I76.EXE") || Has("nitro.exe"))
            return "The game's program is here but its data (I76.ZFS) is not, so this copy is incomplete. Pick the folder the game was installed into.";
        return "No Interstate '76 here. The game's folder holds a file called I76.ZFS (nitro.zfs for the Nitro Pack). Pick that folder, or the one just above it.";
    }
}

/// <summary>
/// The private copy of a picked game folder: into I26's own folder in the local user data (i76/ or nitro/, where the search
/// looks at every start), so the game is found next time without remembering any path. The source is only read. The same
/// files are kept as an installer extraction keeps (<see cref="GogInstaller.SkipReason"/>); each is written as *.i26part
/// and renamed when complete, the archive last, so an interrupted copy is never taken for an install.
/// </summary>
public static class GameCopy
{
    /// <summary>The files to copy (relative paths with '/', sizes); the source's own I26 marker left out.</summary>
    public static List<(string Rel, long Bytes)> Plan(string src)
    {
        var list = new List<(string, long)>();
        void Walk(string dir, string prefix)
        {
            foreach (var f in Directory.EnumerateFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
            {
                var rel = prefix + Path.GetFileName(f);
                if (rel.Equals(GogInstaller.MarkerName, StringComparison.OrdinalIgnoreCase) || GogInstaller.SkipReason(rel) is not null) continue;
                list.Add((rel, new FileInfo(f).Length));
            }
            foreach (var d in Directory.EnumerateDirectories(dir).OrderBy(x => x, StringComparer.Ordinal))
            {
                if (new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;   // no loops through junctions
                Walk(d, prefix + Path.GetFileName(d) + "/");
            }
        }
        Walk(Path.GetFullPath(src), "");
        return list;
    }

    static bool Inside(string a, string b)
    {
        var cmp = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        a = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        b = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return a.StartsWith(b, cmp);
    }

    /// <summary>Why the copy can't be made into <paramref name="dst"/> (null: it can): the two folders overlap, or the destination holds something else.</summary>
    public static string? Refusal(string src, string dst)
    {
        if (Inside(dst, src) || Inside(src, dst)) return "The game is already in I26's folder.";
        if (!ExtractionPlaces.IsFreeOrOurs(dst)) return $"{dst} already holds other files; I26 won't overwrite them.";
        return null;
    }

    public static GogExtractResult CopyTo(string src, string dst, Action<InnoProgress>? progress = null, CancellationToken cancel = default)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        src = Path.GetFullPath(src);
        dst = Path.GetFullPath(dst);
        if (Refusal(src, dst) is { } why) throw new InstallerException(InstallerError.TargetInUse, why);
        var plan = Plan(src);
        long need = plan.Sum(p => p.Bytes);
        Directory.CreateDirectory(dst);
        if (GogInstaller.FreeSpace(dst) is { } free && free < need + (16L << 20))
            throw new InstallerException(InstallerError.NoSpace, $"not enough disk space in {dst}: {GogInstaller.Mb(need)} needed, {GogInstaller.Mb(free)} free.");
        // the marker first: an interrupted copy stays ours to copy over again (it is no install until the archive is in place)
        var marker = Path.Combine(dst, GogInstaller.MarkerName);
        File.WriteAllLines(marker, ["Being copied by I26 from a game folder (incomplete until this line is replaced).", $"from: {src}"]);
        // the archives last: until they are in place the folder is no install
        var order = plan.OrderBy(p => IsArchive(p.Rel) ? 1 : 0).ToList();
        long bytes = 0;
        int files = 0;
        var buf = new byte[1 << 20];
        string? part = null;
        try
        {
            foreach (var (rel, size) in order)
            {
                cancel.ThrowIfCancellationRequested();
                var from = Path.Combine(src, rel.Replace('/', Path.DirectorySeparatorChar));
                var to = Path.Combine(dst, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                part = to + ".i26part";
                using (var i = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                using (var o = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    int n;
                    while ((n = i.Read(buf, 0, buf.Length)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        o.Write(buf, 0, n);
                        bytes += n;
                        progress?.Invoke(new InnoProgress(files, order.Count, bytes, need, rel));
                    }
                }
                try { File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(from)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                File.Move(part, to, true);
                part = null;
                files++;
                progress?.Invoke(new InnoProgress(files, order.Count, bytes, need, rel));
            }
            File.WriteAllLines(marker,
            [
                "Copied by I26 from a game folder.",
                $"from: {src}",
                $"date: {DateTime.UtcNow.ToString("u", CultureInfo.InvariantCulture)}",
            ]);
        }
        catch
        {
            if (part is not null) { try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
            throw;
        }
        return new GogExtractResult(dst, files, bytes, started.Elapsed);
    }

    static bool IsArchive(string rel) => rel.EndsWith(".zfs", StringComparison.OrdinalIgnoreCase) && !rel.Contains('/');
}

/// <summary>A GOG offline installer found in the player's Downloads folder.</summary>
public sealed record FoundInstaller(GogGame Game, string Path, long Bytes)
{
    public string Title => Game == GogGame.Nitro ? "Interstate '76 Nitro Pack" : "Interstate '76";
}

/// <summary>
/// The player's Downloads folder(s), where a browser puts GOG's offline installer, looked through for it by name only
/// (setup_interstate76_*.exe and the like; <see cref="GameDiscovery.InstallerKindByName"/>), the folder and one level below,
/// time-boxed as the GOG search is. Read only. I76_DOWNLOADS (folders separated by the path separator, or "none") replaces
/// the system's for tests and captures.
/// </summary>
public static class DownloadsScan
{
    public const string EnvVar = "I76_DOWNLOADS";
    const string WinDownloadsId = "{374DE290-123F-4565-9164-39C4925E467B}";

    public enum Os { Windows, MacOS, Linux }

    /// <summary>XDG_DOWNLOAD_DIR from a user-dirs.dirs text ("$HOME/Downloads" or an absolute path); null when absent or "$HOME/" alone (XDG's "disabled").</summary>
    public static string? XdgDownloadDir(string? userDirs, string home)
    {
        if (string.IsNullOrEmpty(userDirs)) return null;
        foreach (var raw in userDirs.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("XDG_DOWNLOAD_DIR=", StringComparison.Ordinal)) continue;
            var v = line["XDG_DOWNLOAD_DIR=".Length..].Trim().Trim('"');
            if (v.StartsWith("$HOME", StringComparison.Ordinal)) v = home.TrimEnd('/') + v["$HOME".Length..];
            if (!v.StartsWith('/')) return null;
            v = v.TrimEnd('/');
            return v == home.TrimEnd('/') ? null : v;
        }
        return null;
    }

    /// <summary>
    /// The Downloads folders of a system, pure path logic: Windows the known folder (where the player may have moved it) then
    /// home\Downloads; Linux XDG_DOWNLOAD_DIR from user-dirs.dirs then ~/Downloads; macOS ~/Downloads.
    /// </summary>
    public static List<string> SystemFolders(Os os, string home, string? windowsKnownFolder = null, string? xdgUserDirs = null)
    {
        var l = new List<string>();
        void Add(string? p) { if (!string.IsNullOrEmpty(p) && !l.Contains(p)) l.Add(p); }
        switch (os)
        {
            case Os.Windows:
                Add(windowsKnownFolder);
                Add(Path.Combine(home, "Downloads"));
                break;
            case Os.Linux:
                Add(XdgDownloadDir(xdgUserDirs, home));
                Add(home.TrimEnd('/') + "/Downloads");
                break;
            default:
                Add(home.TrimEnd('/') + "/Downloads");
                break;
        }
        return l;
    }

    /// <summary>The folders to look in: <paramref name="envValue"/> (I76_DOWNLOADS) when set ("none": no folder), else this system's.</summary>
    public static List<string> Folders(string? envValue = null)
    {
        envValue ??= Environment.GetEnvironmentVariable(EnvVar);
        if (envValue is { Length: > 0 })
            return envValue.Equals("none", StringComparison.OrdinalIgnoreCase) ? []
                : envValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home)) return [];
        if (OperatingSystem.IsWindows()) return SystemFolders(Os.Windows, home, WindowsKnownDownloads());
        if (OperatingSystem.IsMacOS()) return SystemFolders(Os.MacOS, home);
        string? dirs = null;
        try
        {
            var cfg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } x ? x : Path.Combine(home, ".config");
            var f = Path.Combine(cfg, "user-dirs.dirs");
            if (File.Exists(f)) dirs = File.ReadAllText(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return SystemFolders(Os.Linux, home, xdgUserDirs: dirs);
    }

    static string? WindowsKnownDownloads()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
            if (k?.GetValue(WinDownloadsId) is string v && v.Length > 0) return Environment.ExpandEnvironmentVariables(v);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>The installers in these folders and their direct subfolders, per game the newest by name (Interstate '76 first). No time limit: see <see cref="FindTimed"/>.</summary>
    public static List<FoundInstaller> Find(IEnumerable<string> folders)
    {
        var best = new Dictionary<GogGame, string>();
        void Look(string dir)
        {
            List<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.exe").ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            foreach (var f in files)
            {
                if (GameDiscovery.InstallerKindByName(f) is not { } g) continue;
                if (!best.TryGetValue(g, out var prev) || StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(f), Path.GetFileName(prev)) > 0) best[g] = f;
            }
        }
        foreach (var folder in folders.Where(f => !string.IsNullOrEmpty(f)).Distinct())
        {
            if (!Directory.Exists(folder)) continue;
            Look(folder);
            List<string> subs;
            try { subs = Directory.EnumerateDirectories(folder).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var s in subs) Look(s);
        }
        var list = new List<FoundInstaller>();
        foreach (var g in new[] { GogGame.I76, GogGame.Nitro })
            if (best.TryGetValue(g, out var p))
            {
                long size = 0;
                try { size = new FileInfo(p).Length; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                list.Add(new FoundInstaller(g, p, size));
            }
        return list;
    }

    /// <summary><see cref="Find"/> given at most <paramref name="timeoutMs"/> (a sleeping network drive must not hold the screen up); empty when it ran out.</summary>
    public static List<FoundInstaller> FindTimed(IEnumerable<string> folders, Action<string>? log = null, int timeoutMs = 3000)
    {
        var list = folders.ToList();
        var task = Task.Run(() => Find(list));
        if (task.Wait(timeoutMs))
        {
            log?.Invoke($"downloads: {string.Join(", ", list)} -> {(task.Result.Count == 0 ? "no GOG installer" : string.Join(", ", task.Result.Select(r => Path.GetFileName(r.Path))))}");
            return task.Result;
        }
        log?.Invoke($"downloads: gave up after {timeoutMs} ms");
        return [];
    }
}
