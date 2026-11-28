using System.Buffers.Binary;
using I76.Formats.Installers;
using I76.Formats.Vfs;
using Xunit;

namespace I76.Formats.Tests;

/// <summary>The no-install screen's logic: a picked folder checked, the private copy, the Downloads scan (all on temp folders).</summary>
public class FirstRunTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "i26-first-" + Guid.NewGuid().ToString("N"));

    public FirstRunTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private string Dir(string name) { var d = Path.Combine(_root, name); Directory.CreateDirectory(d); return d; }
    private static string File_(string dir, string name, int bytes = 10) { var p = Path.Combine(dir, name); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, new byte[bytes]); return p; }

    /// <summary>An empty but well-formed archive: the header with no directory table.</summary>
    private static byte[] EmptyZfs()
    {
        var b = new byte[ZfsArchive.HeaderSize];
        "ZFSF"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), 16);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), 100);
        return b;
    }

    private string Game(string name, bool nitro = false)
    {
        var d = Dir(name);
        File.WriteAllBytes(Path.Combine(d, nitro ? "nitro.zfs" : "I76.ZFS"), EmptyZfs());
        File.WriteAllText(Path.Combine(d, nitro ? "nitro.zix" : "I76.ZIX"), "index");
        File_(d, "miss16/t01.msn", 300);
        File_(d, "music/02.mp3", 2000);
        File_(d, "I76.EXE", 50);
        File_(d, "I76SHELL.DLL", 40);
        File_(d, "unins000.exe", 30);
        File_(d, "goggame-1207661003.info", 5);
        File_(d, "Manual.pdf", 70);
        File_(d, "SP256/SCREEN.BMP", 60);
        return d;
    }

    // --- the picked folder

    [Fact]
    public void TheGameFolderItselfIsAccepted()
    {
        var g = Game("I76");
        var c = GameFolder.Inspect(g);
        Assert.True(c.Ok);
        Assert.Equal((g, GogGame.I76), Assert.Single(c.Found));
    }

    [Fact]
    public void TheFolderAboveTheGamesFindsBoth()
    {
        var games = Dir("GOG Games");
        var nitro = Game("GOG Games/Interstate 76 Nitro Pack", nitro: true);
        var i76 = Game("GOG Games/Interstate 76");
        Dir("GOG Games/Something Else");
        var c = GameFolder.Inspect(games);
        Assert.Equal([(Path.GetFullPath(i76), GogGame.I76), (Path.GetFullPath(nitro), GogGame.Nitro)], c.Found.Select(f => (Path.GetFullPath(f.Dir), f.Game)));
    }

    [Fact]
    public void TwoLevelsDownIsNotLookedAt()
    {
        Game("deep/a/I76");
        var c = GameFolder.Inspect(Path.Combine(_root, "deep"));
        Assert.False(c.Ok);
        Assert.Contains("I76.ZFS", c.Problem);
    }

    [Fact]
    public void AnEmptyFolderSaysWhatToLookFor()
    {
        var c = GameFolder.Inspect(Dir("empty"));
        Assert.False(c.Ok);
        Assert.StartsWith("No Interstate '76 here", c.Problem);
    }

    [Fact]
    public void AMissingFolder() => Assert.Equal("That folder isn't there.", GameFolder.Inspect(Path.Combine(_root, "gone")).Problem);

    [Fact]
    public void AnInstallerFolderPointsToTheInstallerButton()
    {
        var d = Dir("dl");
        File_(d, "setup_interstate76_2.1.0.17.exe");
        var c = GameFolder.Inspect(d);
        Assert.False(c.Ok);
        Assert.Contains("setup_interstate76_2.1.0.17.exe", c.Problem);
        Assert.Contains("I have the GOG installer", c.Problem);
    }

    [Fact]
    public void TheProgramWithoutItsDataIsIncomplete()
    {
        var d = Dir("cd-install");
        File_(d, "I76.EXE");
        Assert.Contains("incomplete", GameFolder.Inspect(d).Problem);
    }

    [Fact]
    public void ADamagedArchiveIsNamed()
    {
        var d = Dir("broken");
        File.WriteAllText(Path.Combine(d, "I76.ZFS"), "not an archive");
        var c = GameFolder.Inspect(d);
        Assert.False(c.Ok);
        Assert.Contains("can't be read", c.Problem);
    }

    [Fact]
    public void InspectingWritesNothing()
    {
        var g = Game("ro");
        var before = Directory.EnumerateFileSystemEntries(g, "*", SearchOption.AllDirectories).Count();
        GameFolder.Inspect(g);
        GameFolder.Inspect(_root);
        Assert.Equal(before, Directory.EnumerateFileSystemEntries(g, "*", SearchOption.AllDirectories).Count());
    }

    // --- the private copy

    [Fact]
    public void TheCopyKeepsTheGameDataAndIsAnInstall()
    {
        var src = Game("src");
        var dst = ExtractionPlaces.Local(Dir("local"), GogGame.I76);
        var seen = new List<InnoProgress>();
        var r = GameCopy.CopyTo(src, dst, seen.Add);
        Assert.True(InstallSearch.IsInstall(dst));
        Assert.Equal(GogGame.I76, GameDiscovery.InstallKind(dst));
        Assert.True(File.Exists(Path.Combine(dst, "miss16", "t01.msn")));
        Assert.True(File.Exists(Path.Combine(dst, "music", "02.mp3")));
        Assert.True(File.Exists(Path.Combine(dst, "I76.EXE")));          // kept, as an extraction keeps it
        Assert.True(File.Exists(Path.Combine(dst, "I76SHELL.DLL")));
        Assert.False(File.Exists(Path.Combine(dst, "unins000.exe")));
        Assert.False(File.Exists(Path.Combine(dst, "goggame-1207661003.info")));
        Assert.False(File.Exists(Path.Combine(dst, "Manual.pdf")));
        Assert.False(Directory.Exists(Path.Combine(dst, "SP256")));
        Assert.True(File.Exists(Path.Combine(dst, GogInstaller.MarkerName)));
        Assert.Empty(Directory.EnumerateFiles(dst, "*.i26part", SearchOption.AllDirectories));
        Assert.Equal(GameCopy.Plan(src).Count, r.Files);
        Assert.Equal(r.Bytes, seen[^1].Bytes);
        Assert.Equal(seen[^1].BytesTotal, seen[^1].Bytes);
        // the archive is the last file in place
        Assert.EndsWith("I76.ZFS", seen.Last(p => p.Files < p.FilesTotal).Current);
        // and the search's places see it next time
        Assert.Equal(dst, InstallSearch.Find(null, null, null, null, ExtractionPlaces.All(null, Path.Combine(_root, "local"))));
    }

    [Fact]
    public void TheSourceIsUntouched()
    {
        var src = Game("src2");
        var before = Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).Select(f => (f, new FileInfo(f).Length, File.GetLastWriteTimeUtc(f))).OrderBy(x => x.f).ToList();
        GameCopy.CopyTo(src, Path.Combine(_root, "local2", "i76"));
        var after = Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).Select(f => (f, new FileInfo(f).Length, File.GetLastWriteTimeUtc(f))).OrderBy(x => x.f).ToList();
        Assert.Equal(before, after);
    }

    [Fact]
    public void ACancelledCopyIsNoInstall()
    {
        var src = Game("src3");
        File_(src, "big.dat", 5 << 20);
        var dst = Path.Combine(_root, "local3", "i76");
        using var cts = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => GameCopy.CopyTo(src, dst, p => { if (p.Bytes > 1 << 20) cts.Cancel(); }, cts.Token));
        Assert.False(InstallSearch.IsInstall(dst));
        Assert.Empty(Directory.EnumerateFiles(dst, "*.i26part", SearchOption.AllDirectories));
        Assert.True(ExtractionPlaces.IsFreeOrOurs(dst));
        // and copying again goes ahead over it
        GameCopy.CopyTo(src, dst);
        Assert.True(InstallSearch.IsInstall(dst));
    }

    [Fact]
    public void ACopyNeverGoesOverSomethingElse()
    {
        var src = Game("src4");
        var dst = Dir("local4/i76");
        File_(dst, "notes.txt");
        Assert.NotNull(GameCopy.Refusal(src, dst));
        Assert.Throws<InstallerException>(() => GameCopy.CopyTo(src, dst));
        Assert.Equal(["notes.txt"], Directory.EnumerateFileSystemEntries(dst).Select(Path.GetFileName));
    }

    [Fact]
    public void ACopyIntoOrOutOfItselfIsRefused()
    {
        var src = Game("src5");
        Assert.NotNull(GameCopy.Refusal(src, Path.Combine(src, "i76")));
        Assert.NotNull(GameCopy.Refusal(src, src));
        Assert.NotNull(GameCopy.Refusal(src, Path.GetDirectoryName(src)!));
        Assert.Null(GameCopy.Refusal(src, Path.Combine(_root, "elsewhere", "i76")));
    }

    // --- Downloads

    [Fact]
    public void DownloadsFindsTheInstallersByNameAndOneLevelDown()
    {
        var dl = Dir("Downloads");
        File_(dl, "setup_interstate76_2.0.exe", 100);
        File_(dl, "setup_interstate76_2.1.0.17.exe", 200);
        File_(dl, "setup_interstate82_2.0.0.8.exe", 300);        // another game
        File_(dl, "setup_other_game_1.0.exe");
        File_(dl, "setup_galaxy_2.0.exe");
        File_(dl, "setup_interstate76_3.0.exe.crdownload");      // still downloading
        File_(Dir("Downloads/GOG"), "setup_interstate_76_nitro_pack_2.1.exe", 50);
        File_(Dir("Downloads/a/b"), "setup_interstate76_9.9.exe");    // two levels down: not looked at
        var found = DownloadsScan.Find([dl]);
        Assert.Equal(2, found.Count);
        Assert.Equal(GogGame.I76, found[0].Game);
        Assert.EndsWith("setup_interstate76_2.1.0.17.exe", found[0].Path);
        Assert.Equal(200, found[0].Bytes);
        Assert.Equal(GogGame.Nitro, found[1].Game);
        Assert.Equal("Interstate '76 Nitro Pack", found[1].Title);
    }

    [Fact]
    public void DownloadsWithNothingOrMissingFolders()
    {
        Assert.Empty(DownloadsScan.Find([Dir("empty-dl"), Path.Combine(_root, "nope"), ""]));
        Assert.Empty(DownloadsScan.FindTimed([Dir("empty-dl2")]));
    }

    [Theory]
    [InlineData("setup_interstate_76_2.1.0.17.exe", GogGame.I76)]
    [InlineData("setup_interstate_76_arsenal_1.0.exe", GogGame.I76)]
    [InlineData("setup_interstate_76_nitro_pack_2.1.0.17.exe", GogGame.Nitro)]
    public void TheOtherGogSpellings(string name, GogGame game) => Assert.Equal(game, GameDiscovery.InstallerKindByName(name));

    [Fact]
    public void TheEnvironmentReplacesTheSystemsFolders()
    {
        var sep = Path.PathSeparator;
        Assert.Equal(["/a", "/b"], DownloadsScan.Folders($"/a{sep}/b"));
        Assert.Empty(DownloadsScan.Folders("none"));
    }

    [Fact]
    public void WindowsTakesTheKnownFolderFirst()
    {
        var l = DownloadsScan.SystemFolders(DownloadsScan.Os.Windows, @"C:\Users\p", @"D:\Downloads");
        Assert.Equal([@"D:\Downloads", Path.Combine(@"C:\Users\p", "Downloads")], l);
        Assert.Equal([Path.Combine(@"C:\Users\p", "Downloads")], DownloadsScan.SystemFolders(DownloadsScan.Os.Windows, @"C:\Users\p"));
    }

    [Fact]
    public void MacOsIsTheHomesDownloads() =>
        Assert.Equal(["/Users/p/Downloads"], DownloadsScan.SystemFolders(DownloadsScan.Os.MacOS, "/Users/p"));

    [Fact]
    public void LinuxReadsXdgUserDirs()
    {
        const string dirs = "# written by xdg-user-dirs-update\nXDG_DESKTOP_DIR=\"$HOME/Desktop\"\nXDG_DOWNLOAD_DIR=\"$HOME/Téléchargements\"\n";
        Assert.Equal(["/home/p/Téléchargements", "/home/p/Downloads"], DownloadsScan.SystemFolders(DownloadsScan.Os.Linux, "/home/p", xdgUserDirs: dirs));
        Assert.Equal("/data/dl", DownloadsScan.XdgDownloadDir("XDG_DOWNLOAD_DIR=\"/data/dl/\"", "/home/p"));
        Assert.Null(DownloadsScan.XdgDownloadDir("XDG_DOWNLOAD_DIR=\"$HOME/\"", "/home/p"));   // XDG's way of switching it off
        Assert.Null(DownloadsScan.XdgDownloadDir("XDG_DOWNLOAD_DIR=\"relative\"", "/home/p"));
        Assert.Equal(["/home/p/Downloads"], DownloadsScan.SystemFolders(DownloadsScan.Os.Linux, "/home/p"));
        Assert.Equal(["/home/p/Downloads"], DownloadsScan.SystemFolders(DownloadsScan.Os.Linux, "/home/p", xdgUserDirs: "XDG_DOWNLOAD_DIR=\"$HOME/Downloads\""));
    }
}
