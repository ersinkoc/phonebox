using PhoneBox.Agent;
using Xunit;

/// <summary>An agent update puts every file in place or none: never a folder half new, half old.</summary>
public sealed class AgentSwapTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("agent-swap").FullName;
    private string Install => Path.Combine(_root, "install");
    private string Staging => Path.Combine(_root, "staging");

    public AgentSwapTests()
    {
        Write(Install, "PhoneBoxAgent.exe", "old exe");
        Write(Install, "a.dll", "old a");
        Write(Install, "b.dll", "old b");
        Write(Install, "keep.json", "user file");
        Stage();
    }

    private void Stage()
    {
        if (Directory.Exists(Staging)) Directory.Delete(Staging, true);
        Write(Staging, "PhoneBoxAgent.exe", "new exe");
        Write(Staging, "a.dll", "new a");
        Write(Staging, "b.dll", "new b");
        Write(Staging, "sub/c.dll", "new c");
    }

    private static void Write(string dir, string rel, string text)
    {
        var path = Path.Combine(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Read(string rel) => File.ReadAllText(Path.Combine(Install, rel));

    [Fact]
    public void EveryFileIsSwappedAndTheOldOnesPutAside()
    {
        AgentSwap.Apply(Staging, Install);
        Assert.Equal("new exe", Read("PhoneBoxAgent.exe"));
        Assert.Equal("new c", Read("sub/c.dll"));
        Assert.Equal("old a", Read("a.dll.old"));
        Assert.Equal("user file", Read("keep.json"));
    }

    [Fact]
    public void AFileThatCannotBeMovedInTheMiddleLeavesTheOldInstallWhole()
    {
        // the fifth move is b.dll put aside (exe aside, exe in, a aside, a in, b aside): a scan holds it
        var moves = 0;
        var ex = Assert.Throws<IOException>(() => AgentSwap.Apply(Staging, Install, (from, to) =>
        {
            if (++moves == 5) throw new IOException("in use");
            File.Move(from, to);
        }));
        Assert.Equal("in use", ex.Message);
        Assert.Equal("old exe", Read("PhoneBoxAgent.exe"));
        Assert.Equal("old a", Read("a.dll"));
        Assert.Equal("old b", Read("b.dll"));
        Assert.False(File.Exists(Path.Combine(Install, "sub", "c.dll")));
        Assert.Empty(Directory.EnumerateFiles(Install, "*.old", SearchOption.AllDirectories));
    }

    [Fact]
    public void ASecondTryAfterAFailedOneWorks_EvenWithTheFirstTrysRunningImageStillAside()
    {
        // the first try put the running exe aside and then failed: on Windows that .old is the running image, in use
        File.Move(Path.Combine(Install, "PhoneBoxAgent.exe"), Path.Combine(Install, "PhoneBoxAgent.exe.old"));
        File.WriteAllText(Path.Combine(Install, "PhoneBoxAgent.exe"), "old exe, put back");
        using (File.Open(Path.Combine(Install, "PhoneBoxAgent.exe.old"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AgentSwap.Apply(Staging, Install);
        }
        Assert.Equal("new exe", Read("PhoneBoxAgent.exe"));
        Assert.Equal("new b", Read("b.dll"));
        // on Windows the one in use stayed, and the new one aside took the next free name; both end in .old
        Assert.All(Directory.EnumerateFiles(Install, "PhoneBoxAgent.exe*old"), f => Assert.EndsWith(".old", f));
        Assert.Contains(Directory.EnumerateFiles(Install, "PhoneBoxAgent.exe*old"), f => File.ReadAllText(f) == "old exe, put back");
    }

    [Fact]
    public void AnOldFileThatCannotBeMovedBackLeavesTheNewOneInPlace_NeverAMissingFile()
    {
        // b fails to go in (move 6); on the way back, the old exe cannot be moved back either (a scan took it meanwhile)
        var moves = 0;
        var ex = Assert.Throws<IOException>(() => AgentSwap.Apply(Staging, Install, (from, to) =>
        {
            moves++;
            if (moves == 6) throw new IOException("in use");
            if (from.EndsWith("PhoneBoxAgent.exe.old") && to.EndsWith("PhoneBoxAgent.exe")) throw new IOException("held by a scan");
            File.Move(from, to);
        }));
        Assert.StartsWith("in use; could not put back: PhoneBoxAgent.exe", ex.Message);
        Assert.Equal("new exe", Read("PhoneBoxAgent.exe")); // the new one went back: never missing
        Assert.Equal("old exe", Read("PhoneBoxAgent.exe.old"));
        Assert.Equal("old a", Read("a.dll")); // the rest is put back
        Assert.Equal("old b", Read("b.dll"));
    }

    [Fact]
    public void WhenNeitherCopyCanGoBackTheMessageNamesTheMissingFileAndItsCopies()
    {
        var moves = 0;
        var ex = Assert.Throws<IOException>(() => AgentSwap.Apply(Staging, Install, (from, to) =>
        {
            moves++;
            if (moves == 6) throw new IOException("in use");
            if (to.EndsWith(Path.DirectorySeparatorChar + "PhoneBoxAgent.exe") && moves > 6) throw new IOException("held by a scan");
            File.Move(from, to);
        }));
        Assert.Contains("could not put back: PhoneBoxAgent.exe (missing; copies in PhoneBoxAgent.exe.old and PhoneBoxAgent.exe.new.old)", ex.Message);
        Assert.Equal("old exe", Read("PhoneBoxAgent.exe.old"));
        Assert.Equal("new exe", Read("PhoneBoxAgent.exe.new.old"));
    }

    [Fact]
    public void ANewFileThatCannotBeMovedAwayKeepsTheOldOneAsideAndSaysSo()
    {
        var moves = 0;
        var ex = Assert.Throws<IOException>(() => AgentSwap.Apply(Staging, Install, (from, to) =>
        {
            moves++;
            if (moves == 6) throw new IOException("in use");
            if (from.EndsWith(Path.DirectorySeparatorChar + "a.dll") && to.EndsWith(".new.old")) throw new IOException("held by a scan");
            File.Move(from, to);
        }));
        Assert.StartsWith("in use; could not put back: a.dll", ex.Message);
        Assert.Equal("new a", Read("a.dll"));
        Assert.Equal("old a", Read("a.dll.old")); // kept, not lost
        Assert.Equal("old exe", Read("PhoneBoxAgent.exe"));
    }

    [Fact]
    public void AFreeNameAsideIsFoundPastOnesInUse()
    {
        var dst = Path.Combine(Install, "a.dll");
        Assert.Equal(dst + ".old", AgentSwap.FreeAsideName(dst));
        File.WriteAllText(dst + ".old", "x");
        using (File.Open(dst + ".old", FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var name = AgentSwap.FreeAsideName(dst);
            if (OperatingSystem.IsWindows()) Assert.Equal(dst + ".1.old", name); // an open file can't be deleted there
            else Assert.Equal(dst + ".old", name);
        }
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }
}
