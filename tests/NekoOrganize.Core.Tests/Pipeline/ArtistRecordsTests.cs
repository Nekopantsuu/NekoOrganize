using NekoOrganize.Core.Library;
using NekoOrganize.Core.Pipeline;
using static NekoOrganize.Core.Tests.ShelfTestHelpers;

namespace NekoOrganize.Core.Tests.Pipeline;

/// <summary>ArtistRecords — 작가 폴더 방식 정리의 기록(완료·moved.json)을 모아 두었다가 기록 파일마다 한 번에 씀. 임시 폴더 안에서만 돎.
/// 줄마다 기록 파일 전체를 다시 쓰면 큰 작가에서 O(n²)이 되고, 모아 쓰다 순서가 틀리면 같은 이름으로 바뀐 완료 작품의 줄이 지워짐.</summary>
public class ArtistRecordsTests
{
    private static ArtistPlanItem Line(string name) => new(Shelf(name, ShelfKind.Copy, BookClass.Raw, Ids(1, 3), "미번역").Item, ArtistAction.ToDuplicate, null, null);
    private static MoveRecord Record(string name) => new($@"D:\lib\A\미번역\{name}", $@"D:\lib\A\중복\미번역\{name}", "", 3, HoldFolder.ModeFolder, "2026-12-15T10:00:00");

    [Fact]
    public void Due_WhenTheArtistChanges_OrManyAreWaiting()
    {
        using var t = new TempDir();
        var records = new ArtistRecords();
        Assert.False(records.Due(@"D:\lib\A"));   // 쌓인 것 없음

        records.Moved(@"D:\lib\A", t.At("중복"), Line("x"), Record("x"));
        Assert.False(records.Due(@"D:\lib\A"));   // 같은 작가는 이어 쌓음
        Assert.True(records.Due(@"D:\lib\B"));    // 다른 작가로 넘어가면 씀

        for (int i = 1; i < ArtistRecords.WriteEvery; i++) records.Moved(@"D:\lib\A", t.At("중복"), Line($"x{i}"), Record($"x{i}"));
        Assert.True(records.Due(@"D:\lib\A"));    // 많이 쌓여도 씀 (전원이 나가도 잃는 기록을 줄임)
    }

    [Fact]
    public void Write_RemovesBeforeAdding_SoASameNamedNewEntrySurvives()
    {
        // 완료의 "가"가 떠나고 같은 이름의 새 판이 들어온 묶음 — 지울 줄을 먼저 지워야 새 줄이 남음
        using var t = new TempDir();
        var done = t.At("완료");
        Directory.CreateDirectory(done);
        AppendDone(done, new DoneEntry("가", BookClass.Raw, @"D:\x\미번역\가", "2026-12-15T09:00:00"));
        var records = new ArtistRecords();
        records.Done(@"D:\lib\A", done, Line("가"), new DoneEntry("가", BookClass.Translated, @"D:\lib\A\번역\가", "2026-12-15T10:00:00"), Path.Combine(done, "가"));
        records.Forget(@"D:\lib\A", done, Line("옛 가"), "가", @"D:\lib\A\중복\완료\가");

        Assert.Empty(records.Write());

        Assert.Equal(BookClass.Translated, LoadDone(done)["가"].Class);
    }

    [Fact]
    public void Write_RecordThatCannotBeWritten_WarnsEachWaitingLineOnce_AndEmpties()
    {
        using var t = new TempDir();
        var dup = t.At("중복");
        HoldFolder.AppendRecord(dup, Record("옛"));
        var records = new ArtistRecords();
        records.Moved(@"D:\lib\A", dup, Line("a"), Record("a"));
        records.Moved(@"D:\lib\A", dup, Line("b"), Record("b"));

        List<(ArtistPlanItem Item, string MovedTo, string Warning)> warned;
        using (new FileStream(Path.Combine(dup, HoldFolder.RecordFile), FileMode.Open, FileAccess.Read, FileShare.None))
            warned = records.Write();

        Assert.Equal(["a", "b"], warned.Select(w => w.Item.Item.Book.Name));
        Assert.All(warned, w => Assert.Contains("옮겼지만 기록을 쓰지 못했다냥", w.Warning));
        Assert.False(records.Due(@"D:\lib\B"));   // 쓴 뒤에는 비어 있음 (다음 작가 앞에서 다시 쓰지 않음)
        Assert.Single(HoldFolder.ReadRecords(dup));   // 잠긴 기록은 그대로
    }
}
