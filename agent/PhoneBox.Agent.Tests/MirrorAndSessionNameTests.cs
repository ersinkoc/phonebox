using PhoneBox.Agent;
using Xunit;

// Window mirror widget and the AI sessions widget's project names.
public sealed class MirrorAndSessionNameTests
{
    [Fact]
    public void WindowsAreMatchedByProgramOrTitle()
    {
        var terms = WindowMirror.Terms("Code.exe, Cursor ; ");
        Assert.Equal(["Code", "Cursor"], terms);
        Assert.True(WindowMirror.Matches("Code", "main.ts - PhoneBox - Visual Studio Code", terms));
        Assert.True(WindowMirror.Matches("explorer", "Cursor settings", terms));
        Assert.False(WindowMirror.Matches("chrome", "YouTube", terms));
        Assert.Empty(WindowMirror.Terms(null));
    }

    [Fact]
    public void PicturesAreScaledToTheWidget()
    {
        Assert.Equal((800, 450), WindowMirror.ScaledSize(1920, 1080, 800));
        Assert.Equal((640, 480), WindowMirror.ScaledSize(640, 480, 1200));                  // never enlarged
        Assert.Equal((WindowMirror.MaxWidth, 900), WindowMirror.ScaledSize(3840, 2160, 5000)); // capped
        Assert.Equal((160, 90), WindowMirror.ScaledSize(1920, 1080, 10));                    // a minimum size
    }

    [Fact]
    public void ASessionIsNamedAfterItsGitRepository()
    {
        var root = Directory.CreateTempSubdirectory("pb-proj-").FullName;
        try
        {
            var repo = Path.Combine(root, "MyRepo");
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
            Directory.CreateDirectory(Path.Combine(repo, "src", "deep"));
            Assert.Equal("MyRepo", SessionMonitor.ProjectName(Path.Combine(repo, "src", "deep"), Directory.Exists));
            Assert.Equal("MyRepo", SessionMonitor.ProjectName(repo, Directory.Exists));
            var plain = Path.Combine(root, "scratch-2026-11-30-1b5313");
            Directory.CreateDirectory(plain);
            Assert.Equal("scratch-2026-11-30-1b5313", SessionMonitor.ProjectName(plain, Directory.Exists));
        }
        finally { Directory.Delete(root, true); }
    }
}
