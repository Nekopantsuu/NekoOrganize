using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>SeriesRecords — 시리즈 합치기·풀기의 기록 파일(series.json·series-undone.json) 읽기·쓰기. 임시 폴더 안에서만 돎.
/// 손으로 고쳤거나 칸이 빠진 기록 한 줄이 찾기 전체를 멈추면 안 되고, 깨진 파일은 지우지 않고 비켜 둬야 함.</summary>
public class SeriesRecordsTests
{
    private static SeriesRecord Record(string target, string mergedAt = "2026-12-22T10:00:00") =>
        new(target, mergedAt, [new SeriesFile("1-001.jpg", @"C:\a\" + target + @" 1\p1.jpg")]);

    [Fact]
    public void Read_NoFile_IsEmpty_AndNotBroken()
    {
        using var t = new TempDir();

        Assert.Empty(SeriesRecords.Read(t.At("rec"), SeriesRecords.MergedFile, out bool broken));
        Assert.False(broken);
    }

    [Theory]
    [InlineData("{깨진 기록")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"Target\":\"T\",\"MergedAt\":\"t\"}]")]                                   // Files 없음
    [InlineData("[{\"MergedAt\":\"t\",\"Files\":[]}]")]                                        // Target 없음
    [InlineData("[{\"Target\":\"T\",\"Files\":[]}]")]                                          // MergedAt 없음
    [InlineData("[{\"Target\":\"T\",\"MergedAt\":\"t\",\"Files\":[null]}]")]                   // 빈 쪽
    [InlineData("[{\"Target\":\"T\",\"MergedAt\":\"t\",\"Files\":[{\"Name\":\"1-001.jpg\"}]}]")]   // 쪽의 From 없음
    public void Read_ABrokenFileOrRecord_IsLeftOut_AndMarkedBroken(string json)
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.At("rec"));
        File.WriteAllText(t.At("rec", SeriesRecords.MergedFile), json);

        Assert.Empty(SeriesRecords.Read(t.At("rec"), SeriesRecords.MergedFile, out bool broken));
        Assert.True(broken);
    }

    [Fact]
    public void Read_ABadRecordNextToAGoodOne_KeepsTheGoodOne()
    {
        using var t = new TempDir();
        SeriesRecords.AppendMerged(t.At("rec"), [Record("Good")]);
        var path = t.At("rec", SeriesRecords.MergedFile);
        File.WriteAllText(path, "[null," + File.ReadAllText(path).TrimStart()[1..]);

        var read = SeriesRecords.Read(t.At("rec"), SeriesRecords.MergedFile, out bool broken);

        Assert.Equal("Good", Assert.Single(read).Target);
        Assert.True(broken);
    }

    [Fact]
    public void AppendMerged_WritesNoUndoneAt_AndSetsABrokenFileAsideWithoutLosingIt()
    {
        using var t = new TempDir();
        Directory.CreateDirectory(t.At("rec"));
        File.WriteAllText(t.At("rec", SeriesRecords.MergedFile), "[null]");

        SeriesRecords.AppendMerged(t.At("rec"), [Record("New")]);

        Assert.DoesNotContain("UndoneAt", File.ReadAllText(t.At("rec", SeriesRecords.MergedFile)));   // 옛 판과 같은 꼴
        Assert.Equal("New", Assert.Single(SeriesRecords.Read(t.At("rec"), SeriesRecords.MergedFile, out _)).Target);
        var aside = Assert.Single(Directory.GetFiles(t.At("rec"), SeriesRecords.MergedFile + ".broken-*"));
        Assert.Equal("[null]", File.ReadAllText(aside));                                          // 깨진 파일은 지우지 않음
    }

    [Fact]
    public void MarkUndone_SetsOnlyThatRecordAside_AndCreatesTheFolderIfItWentAway()
    {
        using var t = new TempDir();
        var first = Record("T", "2026-12-01T10:00:00");
        var later = Record("T", "2026-12-20T10:00:00");
        SeriesRecords.AppendMerged(t.At("rec"), [first, later, Record("Other")]);

        SeriesRecords.MarkUndone(t.At("rec"), [later with { UndoneAt = "2026-12-22T11:00:00" }]);

        Assert.Equal([("T", "2026-12-01T10:00:00"), ("Other", "2026-12-22T10:00:00")],
            SeriesRecords.Read(t.At("rec"), SeriesRecords.MergedFile, out _).Select(r => (r.Target, r.MergedAt)));
        Assert.Equal("2026-12-22T11:00:00", Assert.Single(SeriesRecords.Read(t.At("rec"), SeriesRecords.UndoneFile, out _)).UndoneAt);
        SeriesRecords.MarkUndone(t.At("gone"), [first]);                                          // 기록 폴더가 없어졌어도 씀
        Assert.Single(SeriesRecords.Read(t.At("gone"), SeriesRecords.UndoneFile, out _));
    }
}
