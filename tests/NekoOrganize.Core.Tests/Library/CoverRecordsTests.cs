using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>CoverRecords — 걷은 표지 기록(covers.json) 읽기·쓰기. 임시 폴더 안에서만 돎.
/// 칸이 빠진 줄 하나가 찾기를 멈추면 안 되고, 깨진 파일은 지우지 않고 비켜 두며, 잠긴 파일은 깨진 것으로 보지 않고 던져야 함.</summary>
public class CoverRecordsTests
{
    private static CoverRemoval Removal(string folder, bool cleared = true) =>
        new(folder, @"C:\a\.nekoorg\covers\20261222-100000\1", ["desktop.ini", ".cover.ico"], cleared, "key-" + folder, "2026-12-22T10:00:00.0000000+09:00");

    [Fact]
    public void Append_ThenRead_RoundTrips()
    {
        using var t = new TempDir();
        var dir = t.At("rec");   // 아직 없는 폴더
        var first = Removal("A");
        var second = Removal("B", cleared: false);

        CoverRecords.Append(dir, [first]);
        CoverRecords.Append(dir, [second]);
        var read = CoverRecords.Read(dir, out bool broken);

        Assert.False(broken);
        Assert.Equal(2, read.Count);
        Assert.Equal(first.Folder, read[0].Folder);
        Assert.Equal(first.Aside, read[0].Aside);
        Assert.Equal(first.Files, read[0].Files);
        Assert.True(read[0].SystemCleared);
        Assert.Equal(first.Key, read[0].Key);
        Assert.Equal(first.RemovedAt, read[0].RemovedAt);
        Assert.Equal("B", read[1].Folder);
        Assert.False(read[1].SystemCleared);
        Assert.True(File.Exists(Path.Combine(dir, CoverRecords.FileName)));
    }

    [Fact]
    public void Read_NoFile_IsEmpty_AndNotBroken()
    {
        using var t = new TempDir();

        Assert.Empty(CoverRecords.Read(t.At("rec"), out bool broken));
        Assert.False(broken);
    }

    [Theory]
    [InlineData("{깨진 기록")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"Aside\":\"a\",\"Files\":[],\"Key\":\"k\",\"RemovedAt\":\"t\"}]")]                    // Folder 없음
    [InlineData("[{\"Folder\":\"F\",\"Files\":[],\"Key\":\"k\",\"RemovedAt\":\"t\"}]")]                   // Aside 없음
    [InlineData("[{\"Folder\":\"F\",\"Aside\":\"a\",\"Key\":\"k\",\"RemovedAt\":\"t\"}]")]                // Files 없음
    [InlineData("[{\"Folder\":\"F\",\"Aside\":\"a\",\"Files\":[null],\"Key\":\"k\",\"RemovedAt\":\"t\"}]")]   // 빈 파일 이름
    [InlineData("[{\"Folder\":\"F\",\"Aside\":\"a\",\"Files\":[],\"RemovedAt\":\"t\"}]")]                 // Key 없음
    [InlineData("[{\"Folder\":\"F\",\"Aside\":\"a\",\"Files\":[],\"Key\":\"k\"}]")]                       // RemovedAt 없음
    public void Read_ABrokenFileOrRecord_IsLeftOut_AndMarkedBroken(string json)
    {
        using var t = new TempDir();
        var dir = t.At("rec");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, CoverRecords.FileName), json);

        var read = CoverRecords.Read(dir, out bool broken);

        Assert.True(broken);
        Assert.Empty(read);
    }

    [Fact]
    public void Read_OneIncompleteRecord_KeepsTheWholeOnes()
    {
        using var t = new TempDir();
        var dir = t.At("rec");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, CoverRecords.FileName),
            "[{\"Folder\":\"F\",\"Aside\":\"a\",\"Files\":[\"desktop.ini\"],\"SystemCleared\":false,\"Key\":\"k\",\"RemovedAt\":\"t\"},{\"Folder\":\"G\"}]");

        var read = CoverRecords.Read(dir, out bool broken);

        Assert.True(broken);
        Assert.Equal("F", Assert.Single(read).Folder);
    }

    [Fact]
    public void Append_SetsABrokenFileAside()
    {
        using var t = new TempDir();
        var dir = t.At("rec");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, CoverRecords.FileName);
        File.WriteAllText(path, "{깨진 기록");

        CoverRecords.Append(dir, [Removal("A")]);

        Assert.Equal("A", Assert.Single(CoverRecords.Read(dir, out bool broken)).Folder);
        Assert.False(broken);
        var aside = Assert.Single(Directory.GetFiles(dir, CoverRecords.FileName + ".broken-*"));
        Assert.Equal("{깨진 기록", File.ReadAllText(aside));   // 지우지 않고 그대로 비켜 둠
    }

    [Fact]
    public void Read_LockedFile_Throws()
    {
        using var t = new TempDir();
        var dir = t.At("rec");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, CoverRecords.FileName);
        File.WriteAllText(path, "[]");
        using var hold = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.Throws<IOException>(() => CoverRecords.Read(dir, out _));
    }
}
