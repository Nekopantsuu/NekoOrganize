using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>TrainingPairs — 학습 폴더의 작품마다 검열판·무검열판과 쪽 짝을 적는 기록(pairs.json). 임시 폴더 안에서만 돎.
/// 실행이 여러 번에 걸쳐 판이 들어오므로 옛 짝을 지우지 않고 덧붙여야 하고, 팬이 지운 무검열판은 표시가 남아야 학습에서 거를 수 있음.</summary>
public class TrainingPairsTests
{
    private static PairVersion Censored(string id, string folder, string origin) => new(id, folder, id, "censored", "censored", origin);

    [Fact]
    public void Merge_NewFile_WritesVersionsAndPairs()
    {
        using var t = new TempDir();
        var work = t.At("학습", "작품");
        var u = new PairVersion(@"D:\A\무검열\작품", "무검열", @"D:\A\무검열\작품", "uncensored", "uncensored", "무검열");
        var r = Censored(@"D:\A\미번역\작품 [JP]", @"검열\미번역", "미번역");

        TrainingPairs.Merge(work, "작품", [u, r], [new PairSet(r.Id, u.Id, 2, 0.05, [new PairPage("001.jpg", "001.webp"), new PairPage("002.jpg", "002.webp")])]);

        var book = TrainingPairs.Load(work)!;
        Assert.Equal("작품", book.Work);
        Assert.Equal([u, r], book.Versions);
        var set = Assert.Single(book.Pairs);
        Assert.Equal((r.Id, u.Id, 2, 0.05), (set.Censored, set.Uncensored, set.Matched, set.DiffRate));
        Assert.Equal([new PairPage("001.jpg", "001.webp"), new PairPage("002.jpg", "002.webp")], set.Pages);
        Assert.Contains("작품", File.ReadAllText(Path.Combine(work, TrainingPairs.FileName)));   // 한글이 그대로 읽힘
    }

    [Fact]
    public void Merge_SameVersionLater_UpdatesItsFolder_KeepsOtherPairs()
    {
        using var t = new TempDir();
        var work = t.At("학습", "작품");
        var waiting = new PairVersion(@"D:\A\무검열\작품", null, @"D:\A\무검열\작품", "uncensored", "uncensored", "무검열");   // 아직 안 옮김
        var r = Censored(@"D:\A\미번역\작품", @"검열\미번역", "미번역");
        var tr = Censored(@"D:\A\완료\작품 [KR]", @"검열\완료", "완료");
        TrainingPairs.Merge(work, "작품", [waiting, r], [new PairSet(r.Id, waiting.Id, 1, 0.1, [new PairPage("1.jpg", "1.webp")])]);

        TrainingPairs.Merge(work, "작품", [tr, waiting with { Folder = "무검열" }], [new PairSet(tr.Id, waiting.Id, 1, 0.2, [new PairPage("a.jpg", "1.webp")])]);

        var book = TrainingPairs.Load(work)!;
        Assert.Equal([waiting with { Folder = "무검열" }, r, tr], book.Versions);
        Assert.Equal([(r.Id, waiting.Id), (tr.Id, waiting.Id)], book.Pairs.Select(p => (p.Censored, p.Uncensored)));

        // 같은 짝을 다시 적으면 바꿔 씀 (늘지 않음)
        TrainingPairs.Merge(work, "작품", [], [new PairSet(r.Id.ToUpperInvariant(), waiting.Id, 3, 0.3, [new PairPage("1.jpg", "1.webp")])]);
        var again = TrainingPairs.Load(work)!;
        Assert.Equal(2, again.Pairs.Count);
        Assert.Equal(3, again.Pairs[0].Matched);
    }

    [Fact]
    public void Merge_VersionSeenAgainWithoutFolder_KeepsTheFolderItHad()
    {
        using var t = new TempDir();
        var work = t.At("학습", "작품");
        var r = Censored(@"D:\A\미번역\작품", @"검열\미번역", "미번역");
        TrainingPairs.Merge(work, "작품", [r], []);

        TrainingPairs.Merge(work, "작품", [r with { Folder = null }], []);

        Assert.Equal(@"검열\미번역", Assert.Single(TrainingPairs.Load(work)!.Versions).Folder);
    }

    [Fact]
    public void Merge_BrokenFile_IsSetAsideNotOverwritten()
    {
        using var t = new TempDir();
        var work = t.At("학습", "작품");
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, TrainingPairs.FileName), "{ 깨진");

        TrainingPairs.Merge(work, "작품", [Censored("x", "검열\\번역", "번역")], []);

        Assert.Equal("{ 깨진", File.ReadAllText(Assert.Single(Directory.GetFiles(work, TrainingPairs.FileName + ".broken-*"))));
        Assert.Single(TrainingPairs.Load(work)!.Versions);
    }

    [Fact]
    public void Merge_Members_AreKeptAndAddedTo_AndKnownPathsIncludeThem()
    {
        // 학습으로 안 간 판(짝이 없던 기다림 판 등)도 적어 두어야 다음 실행이 같은 작품의 폴더를 알아봄
        using var t = new TempDir();
        var work = t.At("학습", "작품");
        TrainingPairs.Merge(work, "작품", [Censored("x", "검열\\번역", "번역")], [], ["m1", "x"]);
        TrainingPairs.Merge(work, "작품", [], [], ["M1", "m2"]);

        var book = TrainingPairs.Load(work)!;

        Assert.Equal(["m1", "x", "m2"], book.Members);   // 대소문자만 다른 경로는 같은 것
        Assert.Contains("m2", book.KnownPaths);
        Assert.Contains("x", book.KnownPaths);   // 판의 Id도
    }

    [Fact]
    public void Merge_DoesNotWriteTheComputedKnownPaths()
    {
        // KnownPaths는 Versions·Members에서 계산하는 값 — 파일에 같은 경로를 두 번 적지 않음
        using var t = new TempDir();
        var work = t.At("학습", "작품");
        TrainingPairs.Merge(work, "작품", [Censored("x", "검열\\번역", "번역")], [], ["m1"]);

        var text = File.ReadAllText(Path.Combine(work, TrainingPairs.FileName));

        Assert.DoesNotContain("KnownPaths", text);
        Assert.Contains("Members", text);
        Assert.Contains("x", TrainingPairs.Load(work)!.KnownPaths);   // 읽은 뒤에는 그대로 계산됨
    }

    [Fact]
    public void Merge_FileWithAnEmptyEntry_IsBroken_SetAsideNotOverwritten()
    {
        // 손으로 고쳐 빈 칸이 생긴 기록도 깨진 것 (빈 판 줄 때문에 덧붙이다 멈추면 안 됨)
        using var t = new TempDir();
        var work = t.At("학습", "작품");
        Directory.CreateDirectory(work);
        const string handEdited = "{\"Work\": \"작품\", \"Versions\": [null], \"Pairs\": null}";
        File.WriteAllText(Path.Combine(work, TrainingPairs.FileName), handEdited);

        Assert.Null(TrainingPairs.Load(work));
        TrainingPairs.Merge(work, "작품", [Censored("x", "검열\\번역", "번역")], []);

        Assert.Equal(handEdited, File.ReadAllText(Assert.Single(Directory.GetFiles(work, TrainingPairs.FileName + ".broken-*"))));
        Assert.Single(TrainingPairs.Load(work)!.Versions);
    }

    [Fact]
    public void Merge_FileLocked_Throws_AndKeepsTheFile()
    {
        using var t = new TempDir();
        var work = t.At("학습", "작품");
        TrainingPairs.Merge(work, "작품", [Censored("x", "검열\\번역", "번역")], []);
        var file = Path.Combine(work, TrainingPairs.FileName);

        // 읽기는 막고 이름 바꾸기는 열어 둔 잠금 → 깨진 것으로 비켜 두지 않고 던짐
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            Assert.ThrowsAny<IOException>(() => TrainingPairs.Merge(work, "작품", [Censored("y", "검열\\미번역", "미번역")], []));
            Assert.ThrowsAny<IOException>(() => TrainingPairs.Load(work));
        }

        Assert.Empty(Directory.GetFiles(work, TrainingPairs.FileName + ".broken-*"));
        Assert.Single(TrainingPairs.Load(work)!.Versions);
    }

    [Fact]
    public void Load_MissingOrBroken_IsNull()
    {
        using var t = new TempDir();
        Assert.Null(TrainingPairs.Load(t.At("없음")));
        File.WriteAllText(t.At(TrainingPairs.FileName), "{ 깨진");
        Assert.Null(TrainingPairs.Load(t.Root));
    }

    [Theory]
    [InlineData("[Doji Ro] 제목 [Decensored]", true, "decensored")]
    [InlineData("제목 [DECENSORED]", true, "decensored")]
    [InlineData("제목 [Uncensored]", true, "uncensored")]
    [InlineData("제목 [Decensored]", false, "censored")]
    public void KindOf_DecensoredNameOnTheUncensoredSide(string name, bool uncensoredSide, string expected)
    {
        var book = new Book(Path.Combine(@"D:\A\무검열", name), @"D:\A\무검열", BookClass.Uncensored, null, null, [new BookPage("1.jpg", 1, 0)]);
        Assert.Equal(expected, TrainingPairs.KindOf(book, uncensoredSide));
    }
}
