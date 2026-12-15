using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.LibraryTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>BookScanner — 라이브러리 폴더에서 작품(그림이 바로 든 폴더)을 찾고 분류를 매긴다. 전부 임시 폴더 안에서 돈다.
/// 작품을 빠뜨리면 중복이 남고, 작품이 아닌 것(보관 폴더·사이드카)을 잡으면 그것이 치워진다.</summary>
public class BookScannerTests
{
    [Fact]
    public void FolderWithImagesDirectlyInside_IsABook_WithPagesInNaturalOrder()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "작가", "제목 テスト"), "10.jpg", "2.png", "1.webp", "cover.JPG");

        var book = Assert.Single(Scan(t.At("lib")));

        Assert.Equal(folder, book.Path);
        Assert.Equal(t.At("lib"), book.Root);
        Assert.Equal("제목 テスト", book.Name);
        Assert.Equal(Path.Combine("작가", "제목 テスト"), book.RelativePath);
        Assert.Equal(["1.webp", "2.png", "10.jpg", "cover.JPG"], book.Pages.Select(p => p.Name));
        Assert.Equal(Path.Combine(folder, "2.png"), book.PagePath(1));
        Assert.False(book.HasUnreadablePages);
    }

    [Fact]
    public void Pages_CarryLengthAndWriteTime_AndTheBookItsTotalSize()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "a"), 3);   // 10·11·12바이트
        var when = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(folder, "002.jpg"), when);

        var book = Assert.Single(Scan(t.At("lib")));

        Assert.Equal([10L, 11L, 12L], book.Pages.Select(p => p.Length));
        Assert.Equal(when.Ticks, book.Pages[1].WriteTicks);
        Assert.Equal(33, book.Bytes);
        Assert.Equal(book.Pages, BookScanner.ListPages(folder));
    }

    [Fact]
    public void OtherFiles_AreNotPages_AndAFolderWithoutImagesIsNotABook()
    {
        using var t = new TempDir();
        MakeBook(t.At("lib", "작품"), "01.jpg", "info.txt", "Thumbs.db", "moved.json", "01.jpg.bak");
        MakeBook(t.At("lib", "메모만"), "readme.txt");
        Directory.CreateDirectory(t.At("lib", "빈 폴더"));

        var book = Assert.Single(Scan(t.At("lib")));

        Assert.Equal(["01.jpg"], book.Pages.Select(p => p.Name));
    }

    [Fact]
    public void ImageFormatsThatCannotBeRead_StillCountAsPages()
    {
        // 쪽으로 세지 않으면 jpg 한 장만 든 작품으로 보여, 폴더째 옮길 때 avif 쪽까지 딸려 간다
        using var t = new TempDir();
        MakeBook(t.At("lib", "작품"), "01.jpg", "02.avif", "03.avif");

        var book = Assert.Single(Scan(t.At("lib")));

        Assert.Equal(3, book.Pages.Count);
        Assert.True(book.HasUnreadablePages);
    }

    [Fact]
    public void HoldFolder_AndDotFolders_AreNeverScanned()
    {
        // 보관 폴더를 다시 훑으면 치운 작품이 또 작품이 되고, 사이드카(.neko)의 마스크 그림이 작품이 된다
        using var t = new TempDir();
        MakeBook(t.At("lib", "작품"), 2);
        MakeBook(t.At("lib", "_nekoorg", "20261209-101010", "치운 작품"), 2);
        MakeBook(t.At("lib", "_NekoOrg", "대문자"), 2);
        MakeBook(t.At("lib", "작품", ".neko"), "01_jpg.mask.png");
        MakeBook(t.At("lib", ".숨김"), 2);

        var book = Assert.Single(Scan(t.At("lib")));

        Assert.Equal(t.At("lib", "작품"), book.Path);
        Assert.True(BookScanner.IsSkippedFolder("_nekoorg"));
        Assert.True(BookScanner.IsSkippedFolder(".neko"));
        Assert.False(BookScanner.IsSkippedFolder("_neko"));
        Assert.False(BookScanner.IsSkippedFolder("제목_nekoorg"));
    }

    [Fact]
    public void FolderWithOnlyTheSystemAttribute_IsScanned_HiddenSystemFoldersAreNot()
    {
        // 아이콘을 바꾼 폴더에는 '시스템' 속성만 붙는다(attrib +s) — 건너뛰면 그 작품이 말없이 빠진다. 숨긴 폴더도 사용자의 것이다.
        // 숨김+시스템(휴지통·System Volume Information)만 건너뛴다
        using var t = new TempDir();
        string custom = MakeBook(t.At("lib", "모음", "아이콘을 바꾼 작품"), 2), hidden = MakeBook(t.At("lib", "숨긴 작품"), 2);
        MakeBook(t.At("lib", "Windows가 지키는 폴더", "그 안의 그림 폴더"), 2);   // 이름으로는 알 수 없는 숨김+시스템 폴더
        string guarded = t.At("lib", "Windows가 지키는 폴더"), solo = MakeBook(t.At("solo"), 1), inside = t.At("solo", "지키는 폴더");
        Directory.CreateDirectory(inside);
        File.SetAttributes(custom, File.GetAttributes(custom) | FileAttributes.System);
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);
        File.SetAttributes(guarded, File.GetAttributes(guarded) | FileAttributes.Hidden | FileAttributes.System);
        File.SetAttributes(inside, File.GetAttributes(inside) | FileAttributes.Hidden | FileAttributes.System);
        try
        {
            var books = Scan(t.At("lib"));

            Assert.Equal(new[] { custom, hidden }.Order(StringComparer.OrdinalIgnoreCase), books.Select(b => b.Path));
            // 폴더째 옮겨도 되는지 볼 때: 시스템 속성만 붙은 폴더의 작품은 "안에 든 다른 것"이다
            Assert.True(BookScanner.HasOtherContent(t.At("lib", "모음")));
            // 숨김+시스템 폴더는 훑지 않으니 무엇이 들었는지 모른다(비어 있어도) — 모르면 폴더째 옮기지 않는다
            Assert.True(BookScanner.HasOtherContent(solo));
        }
        finally
        {
            foreach (var dir in new[] { custom, hidden, guarded, inside }) File.SetAttributes(dir, FileAttributes.Directory);   // 임시 폴더를 지울 수 있게
        }
    }

    [Fact]
    public void MacArchiveLeftovers_AreNotPages_AndTheirFolderIsNotScanned()
    {
        // 맥에서 만든 압축을 풀면 __MACOSX 폴더와 ._이름 파일(자원 포크)이 생긴다 — 그림 확장자지만 그림이 아니다.
        // 쪽으로 세면 그 작품에 '못 읽는 쪽'이 생겨 판정에서 통째로 빠진다
        using var t = new TempDir();
        MakeBook(t.At("lib", "작품"), "01.jpg", "02.jpg", "._01.jpg", "._02.jpg", ".DS_Store");
        MakeBook(t.At("lib", "__MACOSX", "작품"), "._01.jpg", "._02.jpg");
        MakeBook(t.At("lib", "__MACOSX", "그림이 든 폴더"), "01.jpg");

        var book = Assert.Single(Scan(t.At("lib")));

        Assert.Equal(["01.jpg", "02.jpg"], book.Pages.Select(p => p.Name));
        Assert.False(book.HasUnreadablePages);
        Assert.True(BookScanner.IsSkippedFolder("__MACOSX"));
        Assert.False(BookScanner.HasOtherContent(t.At("lib", "작품")));
    }

    [Theory]
    [InlineData("$RECYCLE.BIN")]
    [InlineData("System Volume Information")]
    [InlineData("RECYCLER")]
    [InlineData("#recycle")]              // Synology의 휴지통
    [InlineData("@Recycle")]              // QNAP의 휴지통
    [InlineData("@eaDir")]                // Synology가 그림마다 만드는 미리보기 폴더
    [InlineData("#snapshot")]
    [InlineData("@Recently-Snapshot")]
    [InlineData("lost+found")]
    public void TrashAndSystemFolders_OfWindowsAndNasBoxes_AreNeverScanned(string name)
    {
        // NAS의 휴지통은 공유 폴더에서 보통 폴더로 보인다(숨김+시스템이 아니다) — 거기 든 지운 사본이 "남길 작품"이 되면 살아 있는 사본이 치워지고, 휴지통은 NAS가 비운다
        using var t = new TempDir();
        MakeBook(t.At("lib", "작품"), 2);
        MakeBook(t.At("lib", name, "지운 작품"), 2);
        MakeBook(t.At("lib", "모음", name.ToUpperInvariant(), "깊이", "또 지운 작품"), 2);   // 어느 깊이에서나, 대소문자 무시

        var book = Assert.Single(Scan(t.At("lib")));

        Assert.Equal(t.At("lib", "작품"), book.Path);
        Assert.True(BookScanner.IsSkippedFolder(name));
    }

    [Fact]
    public void LibraryFolderInsideAHoldOrTrashFolder_IsRefused()
    {
        // 보관 폴더나 휴지통을 라이브러리로 넣으면 치운 사본이 "남길 작품"이 되어 살아 있는 사본을 치우게 된다 — 훑지 않고 알린다
        using var t = new TempDir();
        MakeBook(t.At("lib", "작품"), 2);
        MakeBook(t.At("lib", "_nekoorg", "20261209-101010", "치운 작품"), 2);
        MakeBook(t.At("nas", "#recycle", "지운 작품"), 2);
        var problems = new List<ScanProblem>();
        LibraryFolder[] folders =
        [
            new(BookClass.Raw, t.At("lib")), new(BookClass.UncensoredTranslated, t.At("lib", "_nekoorg")),
            new(BookClass.Uncensored, t.At("lib", "_NEKOORG", "20261209-101010")), new(BookClass.Raw, t.At("nas", "#recycle")),
        ];

        var books = BookScanner.Scan(folders, NameTags.None, problems);

        Assert.Equal([t.At("lib", "작품")], books.Select(b => b.Path));
        Assert.Equal(3, problems.Count);
        Assert.All(problems, p => Assert.Contains("보관 폴더", p.Message));
    }

    [Fact]
    public void DotFolderGivenAsALibraryFolder_IsScanned()
    {
        // 점으로 시작하는 폴더는 훑다가 만나면 건너뛰지만(사이드카), 사용자가 라이브러리로 직접 넣었으면 그 뜻을 따른다
        using var t = new TempDir();
        MakeBook(t.At("lib", ".숨김", "작품"), 2);

        Assert.Empty(Scan(t.At("lib")));
        Assert.Equal(t.At("lib", ".숨김", "작품"), Assert.Single(Scan(t.At("lib", ".숨김"))).Path);
    }

    [Theory]
    [InlineData(@"D:\만화\작가\제목", @"D:\만화", @"작가\제목")]
    [InlineData(@"D:\만화\제목", @"D:\만화\제목", "제목")]     // 라이브러리 폴더 자신이 작품: 폴더 이름
    [InlineData(@"E:\", @"E:\", "E")]                           // 드라이브 뿌리가 작품: 이름이 없으니 드라이브 글자 (빈 이름이면 보관 폴더의 자리를 못 정한다)
    public void RelativePath_IsWhereTheBookGoesInsideTheHoldFolder(string path, string root, string expected)
    {
        var book = new Book(path, root, BookClass.Raw, null, null, [new BookPage("001.jpg", 1, 1)]);

        Assert.Equal(expected, book.RelativePath);
        Assert.False(Path.IsPathRooted(book.RelativePath));
    }

    [Fact]
    public void BookInsideABook_BothAreBooks()
    {
        // NekoManga의 결과 폴더는 원고 폴더 안에 생긴다
        using var t = new TempDir();
        MakeBook(t.At("lib", "제목"), 3);
        MakeBook(t.At("lib", "제목", "제목_neko"), 3);

        var books = Scan(t.At("lib"));

        Assert.Equal([t.At("lib", "제목"), t.At("lib", "제목", "제목_neko")], books.Select(b => b.Path));
        Assert.True(BookScanner.HasOtherContent(t.At("lib", "제목")));
        Assert.False(BookScanner.HasOtherContent(t.At("lib", "제목", "제목_neko")));
    }

    [Fact]
    public void HasOtherContent_IsAnythingBesidesPagesSidecarsAndLitter()
    {
        // 폴더째 옮겨도 되는 폴더: 쪽 파일, 점으로 시작하는 폴더·파일(사이드카), Windows·맥·NAS가 만든 찌꺼기, 빈 폴더만 든 폴더
        using var t = new TempDir();
        MakeBook(t.At("a"), "001.jpg", "002.jpg", "Thumbs.db", "desktop.ini", ".DS_Store", "._001.jpg");
        MakeBook(t.At("a", ".neko"), "mask.png", "note.txt");
        MakeBook(t.At("a", "__MACOSX"), "._001.jpg");
        MakeBook(t.At("a", "@eaDir", "001.jpg"), "SYNOPHOTO_THUMB_XL.jpg");
        Directory.CreateDirectory(t.At("a", "빈 폴더", "더 빈 폴더"));
        Assert.False(BookScanner.HasOtherContent(t.At("a")));

        // 딸린 파일 하나(글·영상·압축·다른 작품)만 있어도 "다른 것이 있다" — 남길 작품에 그것이 있다는 증거가 없다
        foreach (var extra in new[] { t.At("a", "info.txt"), t.At("a", "bonus", "movie.mp4"), t.At("a", "빈 폴더", "더 빈 폴더", "psd.zip"), t.At("a", "extras", "깊은 곳", "작품", "001.jpg") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(extra)!);
            File.WriteAllBytes(extra, new byte[5]);
            Assert.True(BookScanner.HasOtherContent(t.At("a")), extra);
            File.Delete(extra);
        }
        Assert.False(BookScanner.HasOtherContent(t.At("a")));

        // 보관 폴더가 안에 있으면(전에 이 폴더를 라이브러리로 썼다) 폴더째 옮기지 않는다
        MakeBook(t.At("a", "_nekoorg", "20260101-000000", "x"), 1);
        Assert.True(BookScanner.HasOtherContent(t.At("a")));
    }

    [Fact]
    public void NestedLibraryFolders_TheDeepestOwnsItsBooks_AndNoBookComesTwice()
    {
        // 바깥 폴더는 미번역, 그 안의 '무검열' 폴더만 무검열로 지정한 경우
        using var t = new TempDir();
        MakeBook(t.At("lib", "원본 작품"), 2);
        MakeBook(t.At("lib", "무검열", "무검열 작품"), 2);
        LibraryFolder[] folders = [new(BookClass.Raw, t.At("lib")), new(BookClass.Uncensored, t.At("lib", "무검열"))];

        var books = BookScanner.Scan(folders, NameTags.None, new List<ScanProblem>());

        Assert.Equal(2, books.Count);
        var outer = books.BookAt(t.At("lib", "원본 작품"));
        var inner = books.BookAt(t.At("lib", "무검열", "무검열 작품"));
        Assert.Equal((BookClass.Raw, t.At("lib")), (outer.Class, outer.Root));
        Assert.Equal((BookClass.Uncensored, t.At("lib", "무검열")), (inner.Class, inner.Root));
        Assert.Equal("무검열 작품", inner.RelativePath);
    }

    [Fact]
    public void LibraryFolderGivenTwice_IsScannedOnce_WithTheFirstClass()
    {
        using var t = new TempDir();
        MakeBook(t.At("lib", "작품"), 2);
        LibraryFolder[] folders = [new(BookClass.Translated, t.At("lib")), new(BookClass.Raw, t.At("LIB") + "\\")];

        var book = Assert.Single(BookScanner.Scan(folders, NameTags.None, new List<ScanProblem>()));

        Assert.Equal(BookClass.Translated, book.Class);
    }

    [Fact]
    public void LibraryFolderThatIsItselfABook_IsFound_AndNamedAfterTheFolder()
    {
        using var t = new TempDir();
        MakeBook(t.At("작품 하나"), 3);

        var book = Assert.Single(Scan(t.At("작품 하나"), BookClass.Translated));

        Assert.Equal(t.At("작품 하나"), book.Path);
        Assert.Equal(book.Path, book.Root);
        Assert.Equal("작품 하나", book.RelativePath);   // 보관 폴더 안에서 쓸 이름
        Assert.Equal(BookClass.Translated, book.Class);
    }

    [Fact]
    public void NameTags_LookAtTheFoldersBelowTheLibraryFolder_NotAtItsOwnName()
    {
        // 라이브러리 폴더는 사용자가 분류를 직접 골랐다 — 그 폴더의 이름이 분류를 바꾸지 않는다
        using var t = new TempDir();
        var tags = new NameTags(["무검열"], ["번역"], ["미번역"]);
        MakeBook(t.At("무검열 번역", "그냥 작품"), 2);
        MakeBook(t.At("무검열 번역", "모음 (무검열)", "작품 A"), 2);
        MakeBook(t.At("무검열 번역", "작품 B [번역]"), 2);
        MakeBook(t.At("무검열 번역", "작품 C [미번역]"), 2);

        var books = Scan(t.At("무검열 번역"), BookClass.Raw, tags);

        Assert.Equal((BookClass.Raw, null, null), Key(books.BookAt(t.At("무검열 번역", "그냥 작품"))));
        Assert.Equal((BookClass.Uncensored, "무검열", null), Key(books.BookAt(t.At("무검열 번역", "모음 (무검열)", "작품 A"))));
        Assert.Equal((BookClass.Translated, null, "번역"), Key(books.BookAt(t.At("무검열 번역", "작품 B [번역]"))));
        Assert.Equal((BookClass.Raw, null, null), Key(books.BookAt(t.At("무검열 번역", "작품 C [미번역]"))));

        static (BookClass, string?, string?) Key(Book b) => (b.Class, b.UncensoredTag, b.TranslatedTag);
    }

    [Fact]
    public void MissingLibraryFolder_IsReported_AndTheOthersAreStillScanned()
    {
        using var t = new TempDir();
        MakeBook(t.At("있는 폴더", "작품"), 2);
        var problems = new List<ScanProblem>();
        LibraryFolder[] folders = [new(BookClass.Raw, t.At("없는 폴더")), new(BookClass.Raw, t.At("있는 폴더"))];

        var books = BookScanner.Scan(folders, NameTags.None, problems);

        Assert.Single(books);
        var problem = Assert.Single(problems);
        Assert.Equal(t.At("없는 폴더"), problem.Path);
        Assert.NotEmpty(problem.Message);
    }

    [Fact]
    public void Books_ComeBackSortedByPath_WhateverTheFolderOrder()
    {
        using var t = new TempDir();
        MakeBook(t.At("b", "2"), 1);
        MakeBook(t.At("b", "10"), 1);
        MakeBook(t.At("a", "z"), 1);
        LibraryFolder[] folders = [new(BookClass.Raw, t.At("b")), new(BookClass.Raw, t.At("a"))];

        var first = BookScanner.Scan(folders, NameTags.None, new List<ScanProblem>()).Select(b => b.Path).ToList();
        var second = BookScanner.Scan([.. folders.Reverse()], NameTags.None, new List<ScanProblem>()).Select(b => b.Path).ToList();

        Assert.Equal([t.At("a", "z"), t.At("b", "10"), t.At("b", "2")], first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Found_IsToldTheRunningCount()
    {
        using var t = new TempDir();
        MakeBook(t.At("lib", "a"), 1);
        MakeBook(t.At("lib", "b"), 1);
        MakeBook(t.At("lib", "c"), 1);
        var counts = new List<int>();

        BookScanner.Scan([new LibraryFolder(BookClass.Raw, t.At("lib"))], NameTags.None, new List<ScanProblem>(), counts.Add);

        Assert.Equal([1, 2, 3], counts);
    }

    [Fact]
    public void Cancelled_Throws()
    {
        using var t = new TempDir();
        MakeBook(t.At("lib", "a"), 1);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            BookScanner.Scan([new LibraryFolder(BookClass.Raw, t.At("lib"))], NameTags.None, new List<ScanProblem>(), null, cts.Token));
    }

    [Fact]
    public void JunctionToAnotherFolder_IsNotFollowed()
    {
        // 이어 붙인 폴더(정션)를 따라가면 같은 작품이 두 경로로 잡혀 자기 자신과 짝이 된다
        using var t = new TempDir();
        MakeBook(t.At("lib", "진짜", "작품"), 2);
        MakeBook(t.At("solo"), 2);
        string link = t.At("lib", "이어 붙인 폴더"), inner = t.At("solo", "이어 붙인 폴더");
        MakeJunction(link, t.At("lib", "진짜"));
        MakeJunction(inner, t.At("lib", "진짜"));
        try
        {
            var book = Assert.Single(Scan(t.At("lib")));

            Assert.Equal(t.At("lib", "진짜", "작품"), book.Path);
            // 작품 아래에 정션만 있으면 '다른 작품이 들어 있다'고 보지 않는다(폴더째 옮겨도 정션은 이름표일 뿐이다)
            Assert.False(BookScanner.HasOtherContent(t.At("solo")));
        }
        finally { Directory.Delete(link); Directory.Delete(inner); }   // 정션만 지운다(가리키는 폴더는 그대로)
    }

    [Fact]
    public void SameFolderReachedThroughTwoLibraryFolders_IsOneBook_AndAProblem()
    {
        // 같은 폴더를 다른 이름의 경로(정션·네트워크 드라이브와 UNC)로 두 번 넣은 경우: 두 작품으로 잡으면 그림이 100% 같아 하나가 "중복"이 되고,
        // 치우면 하나뿐인 사본이 보관 폴더로 간다. 한 번만 잡고 알린다
        using var t = new TempDir();
        MakeBook(t.At("진짜", "작품"), 3);
        MakeBook(t.At("진짜", "다른 작품"), 2);
        var alias = t.At("다른 이름");
        MakeJunction(alias, t.At("진짜"));
        try
        {
            var problems = new List<ScanProblem>();
            LibraryFolder[] folders = [new(BookClass.Raw, t.At("진짜")), new(BookClass.UncensoredTranslated, alias)];

            var books = BookScanner.Scan(folders, NameTags.None, problems);

            // 경로 순으로 앞선 쪽("다른 이름")이 남고, 뒤의 것은 라이브러리 폴더마다 한 줄로 모아 알린다(작품마다 알리면 수천 줄이 된다)
            Assert.Equal([Path.Combine(alias, "다른 작품"), Path.Combine(alias, "작품")], books.Select(b => b.Path));
            var problem = Assert.Single(problems);
            Assert.Equal(t.At("진짜"), problem.Path);
            Assert.Contains("2편", problem.Message);
            Assert.Contains(alias, problem.Message);
        }
        finally { Directory.Delete(alias); }
    }

    [Fact]
    public void DropTwins_OnNetworkPaths_TrustsTheNumbersOnlyWhenThePagesMatchToo()
    {
        // 네트워크 경로는 서버를 부르는 이름마다 풀어 낸 경로가 달라 번호(볼륨 일련번호 + 파일 번호)로 가린다.
        // 서버가 다르면 번호가 우연히 같을 수 있다 — 쪽 목록(이름·크기·수정 시각)까지 같을 때만 같은 폴더로 본다
        var pages = new List<BookPage> { new("001.jpg", 10, 1), new("002.jpg", 11, 2), new("003.jpg", 12, 3) };
        var other = new List<BookPage> { new("001.jpg", 10, 1), new("002.jpg", 99, 2), new("003.jpg", 12, 3) };
        Book byName = Net(@"\\nas\만화\작품", pages), byAddress = Net(@"\\192.168.0.5\만화\작품", pages);
        Book lookAlike = Net(@"\\other\만화\다른 작품", other), unknown = Net(@"\\dav\만화\작품", pages);
        var ids = new Dictionary<string, FolderIdentity.Id?>
        {
            [byName.Path] = new(0x1234, 77, @"\\?\UNC\nas\만화\작품"),
            [byAddress.Path] = new(0x1234, 77, @"\\?\UNC\192.168.0.5\만화\작품"),
            [lookAlike.Path] = new(0x1234, 77, @"\\?\UNC\other\만화\다른 작품"),   // 번호는 같지만 쪽이 다르다
            [unknown.Path] = null,                                                   // 정체를 못 얻은 폴더는 그대로 둔다
        };
        var problems = new List<ScanProblem>();

        var books = BookScanner.DropTwins([byAddress, byName, lookAlike, unknown], problems, default, path => ids[path]);

        Assert.Equal([byAddress.Path, lookAlike.Path, unknown.Path], books.Select(b => b.Path));
        var problem = Assert.Single(problems);
        Assert.Equal(byName.Root, problem.Path);
        Assert.Contains("1편", problem.Message);
        Assert.Contains(byAddress.Root, problem.Message);

        static Book Net(string path, List<BookPage> pages) => new(path, Path.GetDirectoryName(path)!, BookClass.Raw, null, null, pages);
    }

    [Fact]
    public void ExactCopiesInTwoFolders_AreTwoBooks_NotOneFolderSeenTwice()
    {
        // 똑같은 사본(이름·크기·수정 시각까지 같음)이 두 폴더에 있는 것은 같은 폴더가 아니다 — 둘 다 작품으로 잡혀야 중복으로 치울 수 있다
        using var t = new TempDir();
        string a = MakeBook(t.At("lib", "a", "작품"), 3), b = MakeBook(t.At("lib", "b", "작품"), 3);
        var when = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        foreach (var file in Directory.GetFiles(a).Concat(Directory.GetFiles(b))) File.SetLastWriteTimeUtc(file, when);
        var problems = new List<ScanProblem>();

        var books = BookScanner.Scan([new LibraryFolder(BookClass.Raw, t.At("lib"))], NameTags.None, problems);

        Assert.Equal([a, b], books.Select(x => x.Path));
        Assert.Equal(books[0].Pages, books[1].Pages);
        Assert.Empty(problems);
    }


    [Fact]
    public void Scan_WithResultFolders_CollectsNekoFoldersInsteadOfBooks()
    {
        using var t = new TempDir();
        var book = MakeBook(t.At("lib", "book"), 3);
        var result = MakeBook(t.At("lib", "book", "book_neko"), "001_jpg.png", "002_jpg.png");
        var aside = MakeBook(t.At("lib", "번역완료", "other_neko"), "001_jpg.png");
        var results = new List<string>();

        var books = BookScanner.Scan([new LibraryFolder(BookClass.Raw, t.At("lib"))], NameTags.None, new List<ScanProblem>(), resultFolders: results);

        Assert.Equal([book], books.Select(b => b.Path));
        Assert.Equal(new[] { result, aside }.Order(StringComparer.OrdinalIgnoreCase), results.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Scan_WithoutResultFolders_NekoFolderIsStillABook()
    {
        using var t = new TempDir();
        var book = MakeBook(t.At("lib", "book"), 3);
        var result = MakeBook(t.At("lib", "book", "book_neko"), "001_jpg.png", "002_jpg.png");

        var books = Scan(t.At("lib"));

        Assert.Equal([book, result], books.Select(b => b.Path));
    }
}
