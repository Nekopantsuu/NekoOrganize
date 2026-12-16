using System.Text.Json;
using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.LibraryTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>ArtistScanner — 작가 폴더 하나의 판 폴더·완료 폴더·NekoManga 결과를 훑어 작품마다 역할(완료·받은 판·기다림·결과)을 매김. 임시 폴더의 작은 가짜 쪽과 owner json만 씀(그림은 열지 않음).
/// 역할을 잘못 매기면 번역을 기다리는 무검열 원본이 치워지거나, 무검열이 아닌 결과가 무검열 번역으로 올라감.</summary>
public class ArtistScannerTests
{
    private static readonly string[] SourcePages = ["001.webp", "002.webp", "003.webp"];                 // MakeBook이 쓰는 길이는 10·11·12
    private static readonly string[] ResultPages = ["001_webp.png", "002_webp.png", "003_webp.webp"];

    /// <summary>작가 폴더 A와 판 폴더 셋(미번역·번역·무검열)을 만들고 그 ArtistFolder를 돌려줌.</summary>
    private static ArtistFolder Artist(TempDir t)
    {
        foreach (var name in new[] { "미번역", "번역", "무검열" }) Directory.CreateDirectory(t.At("A", name));
        return new ArtistFolder(t.At("A"), [
            new LibraryFolder(BookClass.Raw, t.At("A", "미번역")),
            new LibraryFolder(BookClass.Translated, t.At("A", "번역")),
            new LibraryFolder(BookClass.Uncensored, t.At("A", "무검열")),
        ]);
    }

    /// <summary>결과 폴더를 만들고 쪽마다 원본의 같은 번호 쪽을 가리키는 owner(.neko\쪽 이름.owner)를 씀.</summary>
    private static string Result(string resultFolder, string sourceFolder, string? srcHash = null, string? ownerFolder = null)
    {
        MakeBook(resultFolder, ResultPages);
        Directory.CreateDirectory(Path.Combine(resultFolder, ".neko"));
        for (int i = 0; i < ResultPages.Length; i++)
            File.WriteAllText(Path.Combine(resultFolder, ".neko", Path.GetFileNameWithoutExtension(ResultPages[i]) + ".owner"),
                JsonSerializer.Serialize(new { Source = Path.Combine(ownerFolder ?? sourceFolder, SourcePages[i]), SrcLen = 10 + i, SrcHash = srcHash }));
        File.WriteAllText(Path.Combine(resultFolder, ".neko", Path.GetFileNameWithoutExtension(ResultPages[0]) + ".json"), "{}");   // 식자 기록 = 번역한 결과
        return resultFolder;
    }

    [Fact]
    public void Scan_UntranslatedBooksUnderAnotherLanguagesFolder_AreMarked()
    {
        // 언어로 나누기가 만든 미번역\<언어> 폴더: 일본어가 아닌 언어의 판은 중복 정리에서 일본어 판 뒤로 감
        using var t = new TempDir();
        var artist = Artist(t);
        MakeBook(t.At("A", "미번역", "plain"), 3);
        MakeBook(t.At("A", "미번역", "일본어", "ja"), 3);
        MakeBook(t.At("A", "미번역", "영어", "en"), 3);
        MakeBook(t.At("A", "미번역", "중국어", "시리즈", "zh"), 3);
        MakeBook(t.At("A", "번역", "영어", "ko"), 3);   // 번역 폴더 아래의 같은 이름은 언어 폴더가 아님

        var items = ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => "", languages: LanguageNames.Default);

        Assert.Equal(["en", "zh"], items.Where(i => i.OtherLanguage).Select(i => i.Book.Name).Order());
        Assert.DoesNotContain(ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => ""), i => i.OtherLanguage);   // 이름을 안 주면 안 매김
    }

    [Fact]
    public void Scan_UncensoredUntranslated_Waits_OthersAreCopies()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        MakeBook(t.At("A", "미번역", "r"), 3);
        MakeBook(t.At("A", "번역", "t"), 3);
        var u = MakeBook(t.At("A", "무검열", "u"), SourcePages);
        Result(t.At("A", "무검열", "번역완료", "u_neko"), u);
        var problems = new List<ScanProblem>();

        var items = ArtistScanner.Scan(artist, NameTags.None, problems, _ => "");

        Assert.Equal(ShelfKind.Waiting, items.Single(i => i.Book.Name == "u").Kind);
        Assert.Equal(ShelfKind.Copy, items.Single(i => i.Book.Name == "t").Kind);
        Assert.Equal(ShelfKind.Copy, items.Single(i => i.Book.Name == "r").Kind);
        var result = items.Single(i => i.Kind == ShelfKind.Result);
        Assert.Equal(BookClass.UncensoredTranslated, result.Book.Class);
        Assert.Equal(NekoState.Finished, result.Result!.State);
        Assert.True(result.Neko);
        Assert.Equal(t.At("A", "무검열"), result.Book.Root);
        Assert.Equal("무검열", result.Origin);
        Assert.Equal("미번역", items.Single(i => i.Book.Name == "r").Origin);
        Assert.All(items, i => Assert.Equal(t.At("A"), i.Artist));
        Assert.Equal(items.Select(i => i.Book.Path).Order(StringComparer.OrdinalIgnoreCase), items.Select(i => i.Book.Path));   // 경로 순
        Assert.Empty(problems);
    }

    [Fact]
    public void Scan_UncensoredTagInTranslatedFolder_IsATopCopy()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        MakeBook(t.At("A", "번역", "[Decensored] x"), 3);

        var item = Assert.Single(ArtistScanner.Scan(artist, NameTags.From(new AppSettings()), new List<ScanProblem>(), _ => ""));

        Assert.Equal(ShelfKind.Copy, item.Kind);
        Assert.Equal(BookClass.UncensoredTranslated, item.Book.Class);
    }

    [Fact]
    public void Scan_UncensoredTagInRawFolder_Waits()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        MakeBook(t.At("A", "미번역", "x [Uncensored]"), 3);

        var item = Assert.Single(ArtistScanner.Scan(artist, NameTags.From(new AppSettings()), new List<ScanProblem>(), _ => ""));

        Assert.Equal(ShelfKind.Waiting, item.Kind);
        Assert.Equal(BookClass.Uncensored, item.Book.Class);
    }

    [Fact]
    public void Scan_ResultOfARawSource_IsTranslatedNotUncensored()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        var r = MakeBook(t.At("A", "미번역", "r"), SourcePages);
        Result(Path.Combine(r, "r_neko"), r);

        var items = ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => "");

        Assert.Equal(ShelfKind.Copy, items.Single(i => i.Book.Path == r).Kind);
        var result = items.Single(i => i.Kind == ShelfKind.Result);
        Assert.Equal(BookClass.Translated, result.Book.Class);
        Assert.Equal(r, result.Result!.SourcePath, ignoreCase: true);
    }

    [Fact]
    public void Scan_ResultOfATaggedUncensoredSource_IsUncensoredEvenInTheRawFolder()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        var x = MakeBook(t.At("A", "미번역", "x [Uncensored]"), SourcePages);
        Result(Path.Combine(x, "x_neko"), x);

        var items = ArtistScanner.Scan(artist, NameTags.From(new AppSettings()), new List<ScanProblem>(), _ => "");

        Assert.Equal(BookClass.UncensoredTranslated, items.Single(i => i.Kind == ShelfKind.Result).Book.Class);   // 판 폴더(미번역)가 아니라 원본의 판을 따름
    }

    [Fact]
    public void Scan_ResultWithoutSource_TakesUncensoredFromTheFolderItSitsIn()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        Result(t.At("A", "무검열", "번역완료", "gone_neko"), t.At("어딘가", "gone"));

        var item = Assert.Single(ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => ""));

        Assert.Equal(ShelfKind.Result, item.Kind);
        Assert.Equal(NekoState.NoSource, item.Result!.State);
        Assert.Equal(BookClass.UncensoredTranslated, item.Book.Class);
    }

    [Fact]
    public void Scan_DoneBooks_TakeTheirClassFromTheRecord_UnknownIsTopAndFlagged()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        MakeBook(t.At("A", "완료", "k"), 3);
        MakeBook(t.At("A", "완료", "n"), 3);
        MakeBook(t.At("A", "완료", "m"), 3);
        ShelfTestHelpers.AppendDone(t.At("A", "완료"), new DoneEntry("k", BookClass.Translated, @"D:\x\번역\k", "2026-12-15T10:00:00"));
        ShelfTestHelpers.AppendDone(t.At("A", "완료"), new DoneEntry("n", BookClass.UncensoredTranslated, @"D:\x\무검열\n_neko", "2026-12-15T10:00:00", Neko: true));

        var items = ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => "");

        Assert.All(items, i => Assert.Equal((ShelfKind.Done, "완료"), (i.Kind, i.Origin)));
        var k = items.Single(i => i.Book.Name == "k");
        Assert.Equal((BookClass.Translated, true, false), (k.Book.Class, k.ClassKnown, k.Neko));
        var n = items.Single(i => i.Book.Name == "n");
        Assert.Equal((BookClass.UncensoredTranslated, true, true), (n.Book.Class, n.ClassKnown, n.Neko));
        var m = items.Single(i => i.Book.Name == "m");
        Assert.Equal((BookClass.UncensoredTranslated, false, false), (m.Book.Class, m.ClassKnown, m.Neko));
    }

    [Fact]
    public void Scan_DoneRecordLocked_IsAProblem_AndDoneBooksCountAsUnknown()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        MakeBook(t.At("A", "완료", "k"), 3);
        ShelfTestHelpers.AppendDone(t.At("A", "완료"), new DoneEntry("k", BookClass.Translated, @"D:\x\번역\k", "2026-12-15T10:00:00"));
        var record = t.At("A", "완료", DoneShelf.RecordFile);
        var problems = new List<ScanProblem>();

        IReadOnlyList<ShelfItem> items;
        using (new FileStream(record, FileMode.Open, FileAccess.Read, FileShare.None))
            items = ArtistScanner.Scan(artist, NameTags.None, problems, _ => "");

        var k = Assert.Single(items);
        Assert.False(k.ClassKnown);   // 판을 모름 → 밀려나거나 밀어내는 줄은 확인 필요가 됨
        Assert.Equal(record, Assert.Single(problems).Path);
    }

    [Fact]
    public void Scan_RenamedResultWithANekoSidecar_IsAResult_NotAWaitingOriginal()
    {
        // _neko를 떼고 무검열로 옮긴 NekoManga 결과(.neko에 owner가 있음)는 번역 글이 그려진 그림 — 무검열 원본(학습의 정답 쪽)으로 보면 안 됨
        using var t = new TempDir();
        var artist = Artist(t);
        var u = MakeBook(t.At("A", "무검열", "u"), SourcePages);
        var x = Result(t.At("A", "무검열", "x"), u);

        var items = ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => "");

        var result = items.Single(i => i.Book.Path == x);
        Assert.Equal(ShelfKind.Result, result.Kind);
        Assert.Equal(u, result.Result!.SourcePath, ignoreCase: true);
        Assert.Equal(ShelfKind.Waiting, items.Single(i => i.Book.Path == u).Kind);
    }

    [Fact]
    public void Scan_VersionFolderItselfHoldingAResult_DoesNotStopTheScan()
    {
        // NekoManga 출력 폴더를 판 폴더로 쓴 경우 — 판 폴더 자신이 결과 (예전에는 찾기 전체가 멈춤)
        using var t = new TempDir();
        var artist = Artist(t);
        var u = MakeBook(t.At("A", "무검열", "u"), SourcePages);
        Result(t.At("A", "번역"), u);

        var items = ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => "");

        Assert.Equal(ShelfKind.Result, items.Single(i => i.Book.Path == t.At("A", "번역")).Kind);
    }

    [Fact]
    public void Scan_FolderWhoseSidecarCannotBeRead_IsAProblem_NotAnOriginal()
    {
        // .neko를 못 읽으면 결과인지 모름 — 무검열 원본(학습의 정답 쪽)으로 보지 않고 알림
        using var t = new TempDir();
        var artist = Artist(t);
        var x = MakeBook(t.At("A", "무검열", "x"), SourcePages);
        var gone = t.At("사라진 곳");
        Directory.CreateDirectory(gone);
        var sidecar = Path.Combine(x, ".neko");
        MakeJunction(sidecar, gone);
        Directory.Delete(gone);   // 끊긴 링크 → 못 읽음
        try
        {
            var problems = new List<ScanProblem>();

            var items = ArtistScanner.Scan(artist, NameTags.None, problems, _ => "");

            Assert.DoesNotContain(items, i => i.Book.Path == x);
            Assert.Equal(x, Assert.Single(problems).Path);
        }
        finally { Directory.Delete(sidecar); }
    }

    [Fact]
    public void Scan_ResultWithAnUnreadableOwner_IsAProblem()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        var u = MakeBook(t.At("A", "무검열", "u"), SourcePages);
        var r = Result(t.At("A", "무검열", "번역완료", "u_neko"), u);
        File.WriteAllText(Path.Combine(r, ".neko", "003_webp.owner"), "not json");   // 깨진(또는 잠긴) owner
        var problems = new List<ScanProblem>();

        var items = ArtistScanner.Scan(artist, NameTags.None, problems, _ => "");

        Assert.Equal(NekoState.InProgress, items.Single(i => i.Kind == ShelfKind.Result).Result!.State);
        Assert.Equal(r, Assert.Single(problems).Path);   // "번역 중"으로만 보이지 않게 까닭을 알림
    }

    [Fact]
    public void Scan_BrokenDoneRecord_IsAProblem_AndDoneBooksCountAsUnknown()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        MakeBook(t.At("A", "완료", "k"), 3);
        var record = t.At("A", "완료", DoneShelf.RecordFile);
        File.WriteAllText(record, "{ 깨진");
        var problems = new List<ScanProblem>();

        var k = Assert.Single(ArtistScanner.Scan(artist, NameTags.None, problems, _ => ""));

        Assert.False(k.ClassKnown);   // 판을 모름 → 밀려나거나 밀어내는 줄은 확인 필요가 됨
        Assert.Equal(record, Assert.Single(problems).Path);   // 조용히 넘기지 않음
    }

    [Fact]
    public void Scan_NekoResultInsideADoneBook_IsNotABook_TheBookIsBusy_AndItIsReported()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        var x = MakeBook(t.At("A", "완료", "x"), SourcePages);
        var r = Result(t.At("A", "완료", "x", "x_neko"), x);   // 완료 작품을 NekoManga로 번역한 기본 자리
        var problems = new List<ScanProblem>();

        var items = ArtistScanner.Scan(artist, NameTags.None, problems, _ => "");

        var done = Assert.Single(items);
        Assert.Equal(x, done.Book.Path);
        Assert.True(done.Busy);
        Assert.Equal(r, Assert.Single(problems).Path);
    }

    [Fact]
    public void Scan_DuplicateAndTrainingFolders_AreNotScanned()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        MakeBook(t.At("A", "중복", "번역", "x"), 3);
        MakeBook(t.At("A", "학습", "w", "검열", "번역"), 3);
        MakeBook(t.At("A", "학습", "w", "무검열"), 3);

        Assert.Empty(ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => ""));
    }

    [Fact]
    public void Scan_ResultPages_AreTopLevelOnly()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        var u = MakeBook(t.At("A", "무검열", "u"), SourcePages);
        var result = Result(Path.Combine(u, "u_neko"), u);
        MakeBook(Path.Combine(result, ".neko"), "001_webp.base.png", "002_webp.base.png");

        var item = ArtistScanner.Scan(artist, NameTags.None, new List<ScanProblem>(), _ => "").Single(i => i.Kind == ShelfKind.Result);

        Assert.Equal(ResultPages.Order(StringComparer.OrdinalIgnoreCase), item.Book.Pages.Select(p => p.Name).Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Scan_EmptyResultFolder_IsAProblemNotAResult()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        var u = MakeBook(t.At("A", "무검열", "u"), SourcePages);
        var empty = Path.Combine(u, "u_neko");
        MakeBook(Path.Combine(empty, ".neko"), "001_webp.base.png");
        var problems = new List<ScanProblem>();

        var items = ArtistScanner.Scan(artist, NameTags.None, problems, _ => "");

        Assert.DoesNotContain(items, i => i.Kind == ShelfKind.Result);
        Assert.Equal([empty], problems.Select(p => p.Path));
    }

    [Fact]
    public void Scan_ResultThatCannotBeRead_IsAProblemNotACrash()
    {
        using var t = new TempDir();
        var artist = Artist(t);
        var u = MakeBook(t.At("A", "무검열", "u"), SourcePages);
        // owner가 옛 자리를 가리키고 해시가 있어 지문을 읽어야 하는데 읽다가 막힘
        var result = Result(Path.Combine(u, "u_neko"), u, srcHash: "AB", ownerFolder: t.At("옛 자리"));
        var problems = new List<ScanProblem>();

        var items = ArtistScanner.Scan(artist, NameTags.None, problems, _ => throw new IOException("잠김"));

        Assert.DoesNotContain(items, i => i.Kind == ShelfKind.Result);
        Assert.Equal(ShelfKind.Waiting, items.Single(i => i.Book.Path == u).Kind);
        var problem = Assert.Single(problems);
        Assert.Equal(result, problem.Path);
        Assert.Contains("잠김", problem.Message);
    }
}
