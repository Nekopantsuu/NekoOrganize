using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>SeriesUndoPlanner — 시리즈 합치기의 기록과 지금 디스크(함수 대역)를 견줘 기록대로 풀 수 있는지 정함. 파일은 안 봄.
/// 기록과 조금이라도 다르면 막아야 함 — 다른 쪽을 옛 이름으로 옮기면 권이 뒤섞이고, 원래 자리에 생긴 것을 덮으면 잃음.</summary>
public class SeriesUndoPlannerTests
{
    private const string Artist = @"C:\lib\A";
    private static readonly string Folder = Path.Combine(Artist, "번역");
    private static readonly string Target = Path.Combine(Folder, "[X] Title");
    private static readonly string One = Path.Combine(Folder, "[X] Title 1");
    private static readonly string Two = Path.Combine(Folder, "[X] Title 2");
    private static readonly string[] MergedNames = ["1-001.jpg", "1-002.jpg", "1-003.jpg", "2-001.jpg", "2-002.jpg"];

    /// <summary>Title 1(3쪽)·Title 2(2쪽)를 합친 기록 (files를 주면 그것으로)</summary>
    private static SeriesRecord Record(string mergedAt = "2026-12-22T10:00:00.0000000+09:00", params SeriesFile[] files) =>
        new(Target, mergedAt, files.Length > 0 ? files :
        [
            new("1-001.jpg", Path.Combine(One, "p1.jpg")), new("1-002.jpg", Path.Combine(One, "p2.jpg")), new("1-003.jpg", Path.Combine(One, "p3.jpg")),
            new("2-001.jpg", Path.Combine(Two, "p7.jpg")), new("2-002.jpg", Path.Combine(Two, "p8.jpg")),
        ]);

    /// <summary>지금 디스크의 합친 폴더 (쪽 이름들, NekoManga가 얽혔는지)</summary>
    private static LanguageBook Merged(bool held = false, string[]? names = null) =>
        new(new Book(Target, Folder, BookClass.Translated, null, null, [.. (names ?? MergedNames).Select(n => new BookPage(n, 100, 1))]), false, held);

    private static SeriesUndo PlanOne(SeriesRecord record, IReadOnlyList<LanguageBook> books, Func<string, bool>? exists = null,
        Func<string, bool>? hasOther = null, Func<string, bool>? occupied = null) =>
        Assert.Single(SeriesUndoPlanner.Plan(Artist, [record], books, exists ?? (p => books.Any(b => b.Book.Path == p)), hasOther ?? (_ => false), occupied ?? (_ => false)));

    [Fact]
    public void Plan_ARecordThatStillMatches_CanBeUndone()
    {
        var undo = PlanOne(Record(), [Merged()]);

        Assert.Equal(SeriesUndoBlock.None, undo.Block);
        Assert.False(undo.Blocked);
        Assert.Equal([One, Two], undo.Volumes.Select(v => v.Path));   // 원래 권 폴더, 처음 나온 차례
        Assert.Equal([3, 2], undo.Volumes.Select(v => v.Files.Count));
        Assert.Equal((Artist, Target, "[X] Title", 5), (undo.Artist, undo.Target, undo.Title, undo.Pages));
    }

    [Fact]
    public void Plan_PageNamesDifferOnlyInCase_StillMatch()
    {
        // Windows 이름은 대소문자를 가리지 않음
        Assert.Equal(SeriesUndoBlock.None, PlanOne(Record(), [Merged(names: [.. MergedNames.Select(n => n.ToUpperInvariant())])]).Block);
    }

    [Fact]
    public void Plan_TheMergedFolderIsGone_IsGone()
    {
        // 언어·작가 정리가 합친 폴더를 옮겼거나 사용자가 이름을 바꿈 → 따라가지 않음
        Assert.Equal(SeriesUndoBlock.Gone, PlanOne(Record(), [], exists: _ => false).Block);
    }

    [Fact]
    public void Plan_APageWasAddedOrRenamed_IsChanged()
    {
        Assert.Equal(SeriesUndoBlock.Changed, PlanOne(Record(), [Merged(names: [.. MergedNames, "2-003.jpg"])]).Block);
        Assert.Equal(SeriesUndoBlock.Changed, PlanOne(Record(), [Merged(names: [.. MergedNames[..4], "2-002.webp"])]).Block);
        Assert.Equal(SeriesUndoBlock.Changed, PlanOne(Record(), [Merged(names: MergedNames[..4])]).Block);
        Assert.Equal(SeriesUndoBlock.Changed, PlanOne(Record(), [], exists: p => p == Target).Block);   // 폴더는 있는데 작품이 아님
    }

    [Fact]
    public void Plan_ANekoMangaResultIsTied_IsTied()
    {
        Assert.Equal(SeriesUndoBlock.Tied, PlanOne(Record(), [Merged(held: true)]).Block);
    }

    [Fact]
    public void Plan_SomethingElseInTheMergedFolder_IsOtherContent()
    {
        Assert.Equal(SeriesUndoBlock.OtherContent, PlanOne(Record(), [Merged()], hasOther: p => p == Target).Block);
    }

    [Fact]
    public void Plan_TheOldVolumeNameCameBack_IsOccupied()
    {
        // 같은 권을 다시 받았거나 같은 이름의 무엇이 생김 → 덮지도 섞지도 않음 (권마다 봄)
        Assert.Equal(SeriesUndoBlock.Occupied, PlanOne(Record(), [Merged()], occupied: p => p == Two).Block);
    }

    [Fact]
    public void Plan_DuplicateNamesOrAVolumeOutsideTheFolder_IsBroken()
    {
        var p1 = Path.Combine(One, "p1.jpg");
        Assert.Equal(SeriesUndoBlock.Broken, PlanOne(Record(files: [new("1-001.jpg", p1), new("1-001.jpg", Path.Combine(One, "p2.jpg"))]), [Merged()]).Block);
        Assert.Equal(SeriesUndoBlock.Broken, PlanOne(Record(files: [new("1-001.jpg", p1), new("1-002.jpg", p1)]), [Merged()]).Block);
        Assert.Equal(SeriesUndoBlock.Broken, PlanOne(Record(files: [new("1-001.jpg", @"D:\다른 곳\Title 1\p1.jpg")]), [Merged()]).Block);
        Assert.Equal(SeriesUndoBlock.Broken, PlanOne(Record(files: [new(@"sub\1-001.jpg", p1)]), [Merged()]).Block);
        Assert.Equal(SeriesUndoBlock.Broken, PlanOne(new SeriesRecord(Target, "t", []), [Merged()]).Block);
    }

    [Fact]
    public void Plan_TwoRecordsForOneFolder_OnlyTheLastCounts()
    {
        // 합치고 → 손으로 되돌리고 → 다시 합친 자리: 앞의 기록은 지금 폴더를 말하지 않음
        var old = Record("2026-12-01T10:00:00", new SeriesFile("1-001.jpg", Path.Combine(One, "p1.jpg")));

        var undo = Assert.Single(SeriesUndoPlanner.Plan(Artist, [old, Record()], [Merged()], p => p == Target, _ => false, _ => false));

        Assert.Equal((SeriesUndoBlock.None, 5), (undo.Block, undo.Pages));
    }
}
