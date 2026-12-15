using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>DoneShelf — 작가 폴더의 완료 폴더에 든 작품마다 판·원래 자리를 적는 기록(.nekoorg.json). 임시 폴더 안에서만 돎.
/// 기록이 없으면 다음 찾기에서 완료 작품의 판을 모르게 되고, 깨진 기록을 덮으면 그때까지의 판이 다 사라짐.</summary>
public class DoneShelfTests
{
    [Fact]
    public void Append_ThenLoad_RoundTrips_AndReplacesTheSameFolder()
    {
        using var t = new TempDir();
        var done = t.At("완료");
        Directory.CreateDirectory(done);

        ShelfTestHelpers.AppendDone(done, new DoneEntry("작품 テスト", BookClass.Translated, @"D:\lib\번역\작품 テスト", "2026-12-15T10:00:00"));
        ShelfTestHelpers.AppendDone(done, new DoneEntry("b", BookClass.Raw, @"D:\lib\미번역\b", "2026-12-15T10:00:01"));
        ShelfTestHelpers.AppendDone(done, new DoneEntry("작품 テスト", BookClass.UncensoredTranslated, @"D:\lib\무검열\작품 テスト_neko", "2026-12-15T11:00:00", Neko: true));

        var records = ShelfTestHelpers.LoadDone(done);
        Assert.Equal(2, records.Count);
        Assert.Equal(new DoneEntry("작품 テスト", BookClass.UncensoredTranslated, @"D:\lib\무검열\작품 テスト_neko", "2026-12-15T11:00:00", Neko: true), records["작품 テスト"]);
        Assert.Equal(BookClass.Raw, records["B"].Class);   // 폴더 이름은 대소문자 무시
        var text = File.ReadAllText(Path.Combine(done, DoneShelf.RecordFile));
        Assert.Contains("\"UncensoredTranslated\"", text);   // 판은 이름으로 적혀 손으로도 읽힘
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "작품 テスト\",").Cast<object>());   // 같은 폴더의 옛 줄은 남지 않음
    }

    [Fact]
    public void Load_MissingOrBrokenRecord_IsEmpty()
    {
        using var t = new TempDir();
        var done = t.At("완료");
        Directory.CreateDirectory(done);

        Assert.Empty(ShelfTestHelpers.LoadDone(done));
        File.WriteAllText(Path.Combine(done, DoneShelf.RecordFile), "{ 깨진");
        Assert.Empty(ShelfTestHelpers.LoadDone(done));
    }

    [Fact]
    public void Append_RecordLockedByAnotherProgram_Throws_AndKeepsTheRecord()
    {
        using var t = new TempDir();
        var done = t.At("완료");
        Directory.CreateDirectory(done);
        ShelfTestHelpers.AppendDone(done, new DoneEntry("a", BookClass.Raw, @"D:\lib\미번역\a", "2026-12-15T10:00:00"));
        var record = Path.Combine(done, DoneShelf.RecordFile);

        // 동기화·백신이 잠깐 쥔 것은 깨진 것이 아님 → 비켜 두지 않고 던짐 (읽기는 막고 이름 바꾸기는 열어 둔 잠금)
        using (new FileStream(record, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            Assert.ThrowsAny<IOException>(() => ShelfTestHelpers.AppendDone(done, new DoneEntry("b", BookClass.Raw, @"D:\lib\미번역\b", "2026-12-15T10:00:01")));
            Assert.ThrowsAny<IOException>(() => ShelfTestHelpers.LoadDone(done));
        }

        Assert.Empty(Directory.GetFiles(done, DoneShelf.RecordFile + ".broken-*"));
        Assert.Equal(["a"], ShelfTestHelpers.LoadDone(done).Keys);
    }

    [Fact]
    public void RecordWithAnEmptyEntry_IsBroken_LoadIsEmpty_AppendSetsItAside()
    {
        // 손으로 고쳐 빈 칸이 생긴 기록도 깨진 것 (빈 이름 줄 때문에 찾기 전체가 멈추면 안 됨)
        using var t = new TempDir();
        var done = t.At("완료");
        Directory.CreateDirectory(done);
        const string handEdited = "[{\"Folder\": null, \"Class\": \"Raw\", \"From\": \"x\", \"MovedAt\": \"y\"}, null]";
        File.WriteAllText(Path.Combine(done, DoneShelf.RecordFile), handEdited);

        Assert.Empty(ShelfTestHelpers.LoadDone(done));
        ShelfTestHelpers.AppendDone(done, new DoneEntry("a", BookClass.Raw, @"D:\lib\미번역\a", "2026-12-15T10:00:00"));

        Assert.Equal(handEdited, File.ReadAllText(Assert.Single(Directory.GetFiles(done, DoneShelf.RecordFile + ".broken-*"))));
        Assert.Equal(["a"], ShelfTestHelpers.LoadDone(done).Keys);
    }

    [Fact]
    public void Append_BrokenRecord_IsSetAsideNotOverwritten()
    {
        using var t = new TempDir();
        var done = t.At("완료");
        Directory.CreateDirectory(done);
        var record = Path.Combine(done, DoneShelf.RecordFile);
        File.WriteAllText(record, "{ 깨진");

        ShelfTestHelpers.AppendDone(done, new DoneEntry("a", BookClass.Raw, @"D:\lib\미번역\a", "2026-12-15T10:00:00"));

        var broken = Assert.Single(Directory.GetFiles(done, DoneShelf.RecordFile + ".broken-*"));
        Assert.Equal("{ 깨진", File.ReadAllText(broken));
        Assert.Equal(["a"], ShelfTestHelpers.LoadDone(done).Keys);
    }
}
