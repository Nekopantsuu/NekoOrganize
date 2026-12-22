using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>ArtistLibrary·ArtistNames — 작가 폴더 방식의 규칙. 모음 폴더 줄 읽기(글만 다룸)와 작가 폴더·판 폴더 찾기(임시 폴더 안의 빈 폴더만 다룸).
/// 작가 폴더를 빠뜨리면 그 작가의 중복이 남고, 판 폴더가 아닌 것을 판 폴더로 잡으면 그 안의 작품이 치워짐.</summary>
public class ArtistLibraryTests
{
    [Fact]
    public void ParseRoots_TrimsSlashesDropsBlankAndDuplicateLines()
    {
        // 대소문자는 같은 줄 판정에만 무시하고 적힌 글자는 그대로 둠 (첫 줄 D:\만화가 남고 e:\받은은 소문자 그대로)
        Assert.Equal([@"D:\만화", @"e:\받은"], ArtistLibrary.ParseRoots(" D:/만화/ \n\n e:\\받은\nd:\\만화\\\n"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("\n\n  \n")]
    public void ParseRoots_NothingUsable_IsEmpty(string? text) => Assert.Empty(ArtistLibrary.ParseRoots(text));

    [Fact]
    public void ParseRoots_WindowsLineEnds_AreTrimmed_AndFormatRootsReadsBack()
    {
        // 손으로 고친 설정 파일은 \r\n일 수 있음 — 줄 끝의 \r가 경로에 붙으면 폴더를 못 찾음
        Assert.Equal([@"C:\a", @"C:\b"], ArtistLibrary.ParseRoots("C:\\a\r\nC:\\b\r\n"));
        Assert.Equal([@"C:\a", @"C:\b"], ArtistLibrary.ParseRoots(ArtistLibrary.FormatRoots([@"C:\a", @"C:\b"])));
    }

    // ── Find / ArtistNames — 폴더만 있는 임시 폴더 안에서 돎 (판 폴더 안의 그림은 열지 않음) ──

    private const string UnknownText = "모르는 폴더라 안 건드렸다냥";
    private const string UnknownFileText = "모르는 파일이라 안 건드렸다냥";
    private const string NoClassText = "판 폴더(미번역·번역·무검열)가 없어 건너뛰었다냥";

    private static ArtistNames Names() => ArtistNames.From(new AppSettings());

    /// <summary>임시 폴더 안에 빈 폴더들을 만듦 (경로 조각은 / 로 가름)</summary>
    private static void Dirs(TempDir t, params string[] paths)
    {
        foreach (var path in paths) Directory.CreateDirectory(t.At(path.Split('/')));
    }

    [Fact]
    public void Find_RootWithArtistFolders_ReturnsEachArtistWithItsClassFolders()
    {
        // root\A\{미번역,번역,무검열}, root\B\{미번역,번역완}
        using var t = new TempDir();
        Dirs(t, "root/A/미번역", "root/A/번역", "root/A/무검열", "root/B/미번역", "root/B/번역완");
        var problems = new List<ScanProblem>();

        var found = ArtistLibrary.Find([t.At("root")], Names(), problems);

        Assert.Equal(["A", "B"], found.Select(a => a.Name));
        Assert.Equal([t.At("root", "A"), t.At("root", "B")], found.Select(a => a.Path));
        Assert.Equal([BookClass.Uncensored, BookClass.Raw, BookClass.Translated], found[0].ClassFolders.Select(f => f.Class));   // 무검열·미번역·번역 (이름 차례)
        Assert.Equal([t.At("root", "A", "무검열"), t.At("root", "A", "미번역"), t.At("root", "A", "번역")], found[0].ClassFolders.Select(f => f.Path));
        Assert.Equal([BookClass.Raw, BookClass.Translated], found[1].ClassFolders.Select(f => f.Class));
        Assert.Empty(problems);
    }

    [Fact]
    public void Find_ClassNameMustBeTheWholeFolderName()
    {
        // 낱말이 이름의 일부일 뿐인 폴더는 판 폴더가 아니다 — 무검열번역은 모르는 폴더, 무삭제는 무검열
        using var t = new TempDir();
        Dirs(t, "root/A/미번역", "root/A/무검열번역", "root/A/무삭제");
        var problems = new List<ScanProblem>();

        var artist = Assert.Single(ArtistLibrary.Find([t.At("root")], Names(), problems));

        Assert.Equal([BookClass.Uncensored, BookClass.Raw], artist.ClassFolders.Select(f => f.Class));
        Assert.Equal(t.At("root", "A", "무삭제"), artist.ClassFolders[0].Path);
        Assert.Equal([new ScanProblem(t.At("root", "A", "무검열번역"), UnknownText)], problems);
    }

    [Fact]
    public void Find_RootThatHasClassFolders_IsItselfTheOnlyArtist()
    {
        // 작가 폴더 하나를 모음 폴더로 넣은 경우 — 그 폴더가 작가 폴더이고, 바로 아래의 다른 폴더는 (판 폴더가 들었어도) 작가로 치지 않고 모르는 폴더로 둠
        using var t = new TempDir();
        Dirs(t, "도지로/미번역", "도지로/번역", "도지로/기타/미번역");
        var problems = new List<ScanProblem>();

        var artist = Assert.Single(ArtistLibrary.Find([t.At("도지로")], Names(), problems));

        Assert.Equal(t.At("도지로"), artist.Path);
        Assert.Equal("도지로", artist.Name);
        Assert.Equal([BookClass.Raw, BookClass.Translated], artist.ClassFolders.Select(f => f.Class));
        Assert.Equal([new ScanProblem(t.At("도지로", "기타"), UnknownText)], problems);
    }

    [Fact]
    public void Find_ChildWithoutClassFolders_IsSkippedAndReported()
    {
        // 판 폴더가 없는 아래 폴더는 말없이 넘기지 않고 알림 (빈 폴더도 같음)
        using var t = new TempDir();
        Dirs(t, "root/A/미번역", "root/모음집/작품 제목", "root/빈 폴더");
        var problems = new List<ScanProblem>();

        var found = ArtistLibrary.Find([t.At("root")], Names(), problems);

        Assert.Equal(["A"], found.Select(a => a.Name));
        Assert.Equal([new ScanProblem(t.At("root", "모음집"), NoClassText), new ScanProblem(t.At("root", "빈 폴더"), NoClassText)], problems);
    }

    [Fact]
    public void Find_ALooseWork_GetsTheOneArtistFolderWithThatArtist()
    {
        // 모음 폴더에 막 받은 작품: 이름 맨 앞의 [작가]와 같은 [작가]의 작품이 든 작가 폴더가 꼭 하나면 짐작으로 붙임 (옮기지는 않음)
        using var t = new TempDir();
        Dirs(t, "root/A/번역/[도지로] 예전 작품", "root/B/번역/[딴사람] 다른 작품", "root/[도지로] 새 작품");
        var problems = new List<ScanProblem>();

        ArtistLibrary.Find([t.At("root")], Names(), problems, guess: true);

        Assert.Equal([new ScanProblem(t.At("root", "[도지로] 새 작품"), NoClassText, new ArtistGuess("도지로", t.At("root", "A")))], problems);
    }

    [Fact]
    public void Find_ALooseWork_MatchesAnArtistFolderNamedLikeIt()
    {
        using var t = new TempDir();
        Dirs(t, "root/도지로/미번역", "root/[도지로] 새 작품");
        var problems = new List<ScanProblem>();

        ArtistLibrary.Find([t.At("root")], Names(), problems, guess: true);

        Assert.Equal(new ArtistGuess("도지로", t.At("root", "도지로")), Assert.Single(problems).Guess);
    }

    [Fact]
    public void Find_ALooseWork_TwoMatchingArtists_GetsNoGuess()
    {
        // 같은 [작가]가 두 작가 폴더에 있으면 어느 쪽인지 모름 → 아무것도 안 붙임
        using var t = new TempDir();
        Dirs(t, "root/A/번역/[도지로] 하나", "root/B/미번역/[도지로] 둘", "root/[도지로] 새 작품");
        var problems = new List<ScanProblem>();

        ArtistLibrary.Find([t.At("root")], Names(), problems, guess: true);

        Assert.Null(Assert.Single(problems).Guess);
    }

    [Fact]
    public void Find_ALooseWorkWithoutAKnownArtist_GetsNoGuess()
    {
        // 맨 앞 괄호가 작가가 아니거나(맞는 작가 폴더 없음) [작가]가 맨 앞이 아니면 안 붙임
        using var t = new TempDir();
        Dirs(t, "root/A/번역/[도지로] 하나", "root/[Korean] 제목", "root/제목 [도지로]");
        var problems = new List<ScanProblem>();

        ArtistLibrary.Find([t.At("root")], Names(), problems, guess: true);

        Assert.Equal(2, problems.Count);
        Assert.All(problems, p => Assert.Null(p.Guess));
    }

    [Fact]
    public void Find_GuessingKeepsTheProblemsInFolderNameOrder()
    {
        // 짐작은 모든 작가 폴더를 본 뒤에 붙지만 문제 줄의 차례는 폴더 이름 차례 그대로 (뒤에 오는 작가 폴더 안의 문제보다 앞)
        using var t = new TempDir();
        Dirs(t, "root/C 모음", "root/[도지로] 새 작품", "root/도지로/번역/[도지로] 하나", "root/도지로/기타");
        var problems = new List<ScanProblem>();

        ArtistLibrary.Find([t.At("root")], Names(), problems, guess: true);

        Assert.Equal([t.At("root", "C 모음"), t.At("root", "[도지로] 새 작품"), t.At("root", "도지로", "기타")], problems.Select(p => p.Path));
        Assert.Equal(t.At("root", "도지로"), problems[1].Guess?.Folder);
    }

    [Fact]
    public void Find_WithoutAskingForGuesses_ReadsNoClassFolderAndAttachesNoGuess()
    {
        // 정리 직전 다시 훑기·보관 폴더 단추는 문제 줄을 안 보임 → 판 폴더 이름까지 읽는 짐작은 찾기만 함
        using var t = new TempDir();
        Dirs(t, "root/A/번역/[도지로] 예전 작품", "root/[도지로] 새 작품");
        var problems = new List<ScanProblem>();

        ArtistLibrary.Find([t.At("root")], Names(), problems);

        Assert.Null(Assert.Single(problems).Guess);
    }

    [Fact]
    public void Find_SpecialAndSkippedFolders_AreNotClassesAndNotReported()
    {
        // 완료·중복·학습은 이 앱이 만드는 폴더, _nekoorg와 점 폴더는 훑지 않는 폴더 — 판 폴더도 모르는 폴더도 아님
        using var t = new TempDir();
        Dirs(t, "root/A/미번역", "root/A/완료", "root/A/중복", "root/A/학습", "root/A/_nekoorg", "root/A/.x");
        var problems = new List<ScanProblem>();

        var artist = Assert.Single(ArtistLibrary.Find([t.At("root")], Names(), problems));

        Assert.Equal([t.At("root", "A", "미번역")], artist.ClassFolders.Select(f => f.Path));
        Assert.Empty(problems);
    }

    [Fact]
    public void Find_LooseFilesInAnArtistFolder_AreReported_ButLitterFilesAreNot()
    {
        // 작가 폴더 바로 아래의 파일은 판 폴더 밖이라 안 건드림 — 알리되, 폴더마다 생기는 찌꺼기는 알리지 않음
        using var t = new TempDir();
        Dirs(t, "root/A/미번역");
        foreach (var name in new[] { "info.txt", "표지.jpg", "Thumbs.db", "desktop.ini", ".DS_Store" })
            File.WriteAllBytes(t.At("root", "A", name), [1]);
        var problems = new List<ScanProblem>();

        Assert.Single(ArtistLibrary.Find([t.At("root")], Names(), problems));

        Assert.Equal([new ScanProblem(t.At("root", "A", "info.txt"), UnknownFileText), new ScanProblem(t.At("root", "A", "표지.jpg"), UnknownFileText)], problems);
    }

    [Theory]
    [InlineData("중복")]
    [InlineData("학습")]
    [InlineData("완료")]
    public void Find_RootInsideAnArtistsSpecialFolder_IsRefused(string special)
    {
        // 작가의 중복·학습·완료를 모음 폴더로 넣으면 옮겨 둔 판(중복\번역 …)이 작가 폴더로 읽힘 — 훑지 않고 알림
        using var t = new TempDir();
        Dirs(t, "root/A/번역", $"root/A/{special}/번역/x", $"root/A/{special}/무검열");
        var problems = new List<ScanProblem>();

        var found = ArtistLibrary.Find([t.At("root", "A", special)], Names(), problems);

        Assert.Empty(found);
        Assert.Equal([new ScanProblem(t.At("root", "A", special), "작가 폴더의 완료·중복·학습 폴더(또는 그 안)는 모음 폴더로 쓸 수 없어 훑지 않았다냥")], problems);
    }

    [Fact]
    public void Find_FolderNamedLikeASpecialOneOutsideAnArtist_IsAllowed()
    {
        // 판 폴더가 없는 곳의 "완료" 폴더는 그냥 이름 — 그 안을 모음 폴더로 쓸 수 있음
        using var t = new TempDir();
        Dirs(t, "완료/root/A/미번역");
        var problems = new List<ScanProblem>();

        Assert.Equal(["A"], ArtistLibrary.Find([t.At("완료", "root")], Names(), problems).Select(a => a.Name));
        Assert.Empty(problems);
    }

    [Fact]
    public void Find_SameRootThroughAJunction_FindsItsArtistsOnce()
    {
        // 같은 모음 폴더가 정션(별칭)으로 한 번 더 들어와도 작가는 한 번만 (두 번 계획하면 같은 작품을 두 번 옮기려 듦)
        using var t = new TempDir();
        Dirs(t, "root/A/미번역");
        var link = t.At("별칭");
        LibraryTestHelpers.MakeJunction(link, t.At("root"));
        try
        {
            var found = ArtistLibrary.Find([t.At("root"), link], Names(), new List<ScanProblem>());

            Assert.Equal([t.At("root", "A")], found.Select(a => a.Path));
        }
        finally { Directory.Delete(link); }
    }

    [Theory]
    [InlineData("", "번역", "무검열", "비울 수 없다냥")]
    [InlineData("미번역", "번역, 완료", "무검열", "'완료'")]
    [InlineData("미번역, 번역", "번역", "무검열", "'번역'")]
    public void Problem_EmptySpecialOrRepeatedWords_AreRefused(string raw, string translated, string uncensored, string mention)
    {
        // 빈 칸은 그 판을 못 찾고, 특수 이름은 이 앱의 폴더와 겹치고, 두 칸의 같은 낱말은 판이 어느 쪽인지 모름
        var problem = ArtistNames.Problem(raw, translated, uncensored);

        Assert.NotNull(problem);
        Assert.Contains(mention, problem);
    }

    [Fact]
    public void Problem_DefaultNames_AreFine() =>
        Assert.Null(ArtistNames.Problem(new AppSettings().ArtistRawNames, new AppSettings().ArtistTranslatedNames, new AppSettings().ArtistUncensoredNames));

    [Fact]
    public void Find_MissingRoot_IsReported_AndTheOthersAreStillSearched()
    {
        using var t = new TempDir();
        Dirs(t, "root/A/미번역");
        var problems = new List<ScanProblem>();

        var found = ArtistLibrary.Find([t.At("없는 폴더"), t.At("root")], Names(), problems);

        Assert.Equal(["A"], found.Select(a => a.Name));
        Assert.Equal([new ScanProblem(t.At("없는 폴더"), "폴더가 없다냥")], problems);
    }

    [Theory]
    [InlineData("_nekoorg")]
    [InlineData("#RECYCLE")]
    public void Find_RootInsideAHoldOrTrashFolder_IsRefusedLikeTheScanner(string folder)
    {
        // 보관 폴더나 휴지통 안을 모음 폴더로 넣으면 치운 작품이 작가 폴더가 됨 — 훑지 않고 BookScanner와 같은 글로 알림
        using var t = new TempDir();
        Dirs(t, folder + "/20261215-101010/A/미번역");
        var problems = new List<ScanProblem>();

        var found = ArtistLibrary.Find([t.At(folder, "20261215-101010")], Names(), problems);

        Assert.Empty(found);
        Assert.Equal([new ScanProblem(t.At(folder, "20261215-101010"), "보관 폴더나 휴지통 안은 라이브러리로 쓸 수 없어 훑지 않았다냥")], problems);
    }

    [Fact]
    public void Find_OverlappingRoots_FindTheSameArtistOnce()
    {
        // 모음 폴더와 그 안의 작가 폴더를 둘 다 넣어도 같은 작가가 두 번 잡히면 안 됨 (두 번 계획하면 같은 작품을 두 번 옮기려 듦)
        using var t = new TempDir();
        Dirs(t, "root/A/미번역", "root/B/번역");
        var problems = new List<ScanProblem>();

        var found = ArtistLibrary.Find([t.At("root", "A"), t.At("root"), t.At("root", "..", "root", "B")], Names(), problems);

        Assert.Equal([t.At("root", "A"), t.At("root", "B")], found.Select(a => a.Path));
        Assert.Empty(problems);
    }

    [Fact]
    public void Find_Artists_AreInNameOrderAcrossRoots_IgnoringCase()
    {
        // 모음 폴더가 여럿이어도 작가는 이름 차례(대소문자 무시), 이름이 같으면 경로 차례 — 모음 폴더를 적은 차례에 흔들리지 않음
        using var t = new TempDir();
        Dirs(t, "r1/A/미번역", "r1/b/미번역", "r2/A/미번역", "r2/C/미번역");
        var problems = new List<ScanProblem>();

        var found = ArtistLibrary.Find([t.At("r2"), t.At("r1")], Names(), problems);

        Assert.Equal([t.At("r1", "A"), t.At("r2", "A"), t.At("r1", "b"), t.At("r2", "C")], found.Select(a => a.Path));
    }

    [Fact]
    public void TryClassOf_TrimsAndIgnoresCase_ButNeverMatchesPartOfAName()
    {
        var names = new ArtistNames(["Raw", "미번역"], ["번역", "번역완"], ["무검열", "무삭제"]);

        Assert.True(names.TryClassOf(" 번역완 ", out var c));
        Assert.Equal(BookClass.Translated, c);
        Assert.True(names.TryClassOf("rAW", out c));
        Assert.Equal(BookClass.Raw, c);
        Assert.True(names.TryClassOf("무삭제", out c));
        Assert.Equal(BookClass.Uncensored, c);
        Assert.False(names.TryClassOf("무검열번역", out _));   // 낱말을 품은 이름
        Assert.False(names.TryClassOf("번역완료", out _));      // 목록의 낱말이 이름의 앞부분일 뿐
        Assert.False(names.TryClassOf("검열", out _));          // 이름이 낱말의 일부일 뿐
        Assert.False(names.TryClassOf("  ", out _));
    }

    [Fact]
    public void TryClassOf_SpecialFolderNames_NeverBecomeClassFolders()
    {
        // 설정의 낱말에 완료·학습이 들어 있어도 이 앱이 만드는 폴더를 판 폴더로 읽지 않음 (완료 안의 작품이 원본과 다시 견줘짐)
        var names = new ArtistNames(["미번역"], ["번역", "완료"], ["학습"]);

        Assert.False(names.TryClassOf("완료", out _));
        Assert.False(names.TryClassOf(" 학습 ", out _));
        Assert.True(names.TryClassOf("번역", out _));
        Assert.True(ArtistNames.IsSpecial("완료"));
        Assert.True(ArtistNames.IsSpecial("중복"));
        Assert.True(ArtistNames.IsSpecial("학습"));
        Assert.False(ArtistNames.IsSpecial("미번역"));
        Assert.False(ArtistNames.IsSpecial("완료작"));
    }

    [Fact]
    public void ArtistFolder_NameAndSpecialPaths_FollowThePath()
    {
        var artist = new ArtistFolder(@"D:\만화\도지로", []);

        Assert.Equal("도지로", artist.Name);
        Assert.Equal(@"D:\만화\도지로\완료", artist.DonePath);
        Assert.Equal(@"D:\만화\도지로\중복", artist.DuplicatePath);
        Assert.Equal(@"D:\만화\도지로\학습", artist.TrainingPath);
        Assert.Equal([artist.DonePath, artist.DuplicatePath, artist.TrainingPath], artist.SpecialPaths);   // [보관 폴더] 단추가 여는 폴더
        Assert.Equal(@"E:\", new ArtistFolder(@"E:\", []).Name);   // 드라이브 뿌리는 이름이 없으니 경로 그대로
    }
}
