using MechCtrl.Hardware;

namespace MechCtrl.Tests;

public sealed class AtomicFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "mechctrl-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch
        {
        }
    }

    private string NewPath() => Path.Combine(_dir, "file.json");

    [Fact]
    public void WriteAllText_creates_file_and_directories()
    {
        var path = NewPath();

        AtomicFile.WriteAllText(path, "hello");

        Assert.True(File.Exists(path));
        Assert.Equal("hello", File.ReadAllText(path));
    }

    [Fact]
    public void WriteAllText_overwrites_existing_content()
    {
        var path = NewPath();
        AtomicFile.WriteAllText(path, "old");

        AtomicFile.WriteAllText(path, "new");

        Assert.Equal("new", File.ReadAllText(path));
    }

    [Fact]
    public void WriteAllText_leaves_no_temp_files()
    {
        var path = NewPath();

        AtomicFile.WriteAllText(path, new string('x', 4096));

        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void MoveAside_renames_existing_file()
    {
        var path = NewPath();
        AtomicFile.WriteAllText(path, "bad");

        Assert.True(AtomicFile.MoveAside(path));
        Assert.False(File.Exists(path));
        Assert.Single(Directory.GetFiles(_dir, "*.corrupt-*"));
    }

    [Fact]
    public void MoveAside_returns_false_when_missing()
    {
        Assert.False(AtomicFile.MoveAside(NewPath()));
    }
}