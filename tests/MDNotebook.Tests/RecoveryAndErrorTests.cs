using Xunit;
using Com.MdNotebook.Core.Models;
using Com.MdNotebook.Core.Services;

namespace Com.MdNotebook.Tests;

public sealed class RecoveryAndErrorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mdnb-recovery-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Snapshot_KeepsContentAndIsReportedOnce()
    {
        var service = new CrashRecoveryService(_directory);
        service.SaveSnapshot(
            [
                new RecoveryNote(@"C:\vault", "a/note.md", "first"),
                new RecoveryNote(@"C:\vault", "b/note.md", "second"),
            ],
            new DateTime(2026, 1, 2, 3, 4, 5));

        var report = Assert.Single(service.GetPending());
        Assert.Equal(2, report.RelativePaths.Count);
        Assert.Equal("first", File.ReadAllText(Path.Combine(report.FolderPath, "01-note.md")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(report.FolderPath, "02-note.md")));

        service.MarkReported(report);
        Assert.Empty(service.GetPending());
        Assert.True(File.Exists(Path.Combine(report.FolderPath, "01-note.md")));
    }

    [Fact]
    public void Snapshot_WithoutDirtyNotesStillReportsTheCrash()
    {
        var service = new CrashRecoveryService(_directory);
        service.SaveSnapshot([], DateTime.Now);

        Assert.Empty(Assert.Single(service.GetPending()).RelativePaths);
    }

    [Fact]
    public void LiveSnapshot_LeftBehindIsReportedOnNextStart()
    {
        var previousRun = new CrashRecoveryService(_directory);
        previousRun.UpdateLiveSnapshot([new RecoveryNote(@"C:\vault", "note.md", "old")]);
        previousRun.UpdateLiveSnapshot([new RecoveryNote(@"C:\vault", "note.md", "new")]);
        Assert.Empty(previousRun.GetPending());

        var nextRun = new CrashRecoveryService(_directory);
        nextRun.PromoteStaleLiveSnapshot();

        var report = Assert.Single(nextRun.GetPending());
        Assert.Equal("new", File.ReadAllText(Path.Combine(report.FolderPath, "01-note.md")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LiveSnapshot_IsRemovedAfterSavingOrClosing(bool saved)
    {
        var service = new CrashRecoveryService(_directory);
        RecoveryNote[] notes = [new(@"C:\vault", "note.md", "text")];
        service.UpdateLiveSnapshot(notes);

        if (saved)
        {
            service.UpdateLiveSnapshot([]);
        }
        else
        {
            service.CloseLiveSnapshot();
            service.UpdateLiveSnapshot(notes);
        }

        service.PromoteStaleLiveSnapshot();
        Assert.Empty(service.GetPending());
    }

    [Fact]
    public void LogPurge_KeepsFourteenDaysAndIgnoresOtherFiles()
    {
        Directory.CreateDirectory(_directory);
        foreach (var name in new[] { "app-20260101.log", "app-20260102.log", "app-20260115.log", "app-note.log", "other.txt" })
        {
            File.WriteAllText(Path.Combine(_directory, name), "x");
        }

        LogRetention.Purge(_directory, new DateTime(2026, 1, 15));

        var left = Directory.GetFiles(_directory).Select(Path.GetFileName).Order(StringComparer.Ordinal);
        Assert.Equal(["app-20260102.log", "app-20260115.log", "app-note.log", "other.txt"], left);
    }

    [Theory]
    [InlineData(32, "其他程式使用")]
    [InlineData(112, "磁碟空間不足")]
    [InlineData(183, "同名")]
    public void Describe_ExplainsCommonIoErrors(int code, string expected)
    {
        var error = new IOException("raw", unchecked((int)0x80070000) | code);

        var message = ErrorMessageFormatter.Describe("儲存", error);

        Assert.StartsWith("儲存失敗：", message);
        Assert.Contains(expected, message);
    }

    [Fact]
    public void Describe_KeepsTheAppsOwnMessage() =>
        Assert.Equal("移動失敗：目標不存在", ErrorMessageFormatter.Describe("移動", new InvalidOperationException("目標不存在")));

    [Theory]
    [InlineData(800, 1.0, 1920, 800)]
    [InlineData(800, 1.5, 1920, 1200)]
    [InlineData(800, 2.0, 1280, 1280)]
    public void ScaledMinimum_FollowsDpiAndWorkArea(int effective, double scale, int workArea, int expected) =>
        Assert.Equal(expected, WindowBoundsHelper.ScaledMinimum(effective, scale, workArea));
}
