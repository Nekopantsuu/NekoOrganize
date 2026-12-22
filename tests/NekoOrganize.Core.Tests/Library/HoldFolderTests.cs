using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.ImageTestHelpers;
using static NekoOrganize.Core.Tests.LibraryTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>HoldFolder — 치울 작품을 보관 폴더로 옮기고 기록을 남긴다. 전부 임시 폴더 안에서 돈다.
/// 옮기면 안 되는 것(안에 든 다른 작품·남길 작품)이 딸려 가거나, 옮기다 만 채로 남으면 안 된다.</summary>
public class HoldFolderTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 10, 20, 30);

    private static (Book Book, Book Keeper, string RunDir) Setup(TempDir t, string bookFolder, int pages = 3)
    {
        MakeBook(t.At("lib", "남길 작품"), pages);
        var books = Scan(t.At("lib"));
        return (books.BookAt(bookFolder), books.BookAt(t.At("lib", "남길 작품")), HoldFolder.RunDir(t.At("lib"), Now));
    }

    [Fact]
    public void RunDir_IsInsideTheLibraryFolder_NamedByTheTime()
    {
        Assert.Equal(@"D:\만화\_nekoorg\20261209-102030", HoldFolder.RunDir(@"D:\만화", Now));
        Assert.Equal(BookScanner.HoldFolderName, "_nekoorg");
    }

    [Fact]
    public void RunDir_NameDoesNotDependOnTheRegionCalendar()
    {
        // 태국 지역 설정은 불기 달력이다(2026년이 2569년) — 폴더 이름은 어디서나 같은 꼴이어야 한다
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("th-TH");
        try { Assert.Equal(@"D:\만화\_nekoorg\20261209-102030", HoldFolder.RunDir(@"D:\만화", Now)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void TargetFor_KeepsThePathBelowTheLibraryFolder()
    {
        using var t = new TempDir();
        MakeBook(t.At("lib", "작가", "제목"), 2);
        var (book, _, runDir) = Setup(t, t.At("lib", "작가", "제목"));

        Assert.Equal(Path.Combine(runDir, "작가", "제목"), HoldFolder.TargetFor(book, runDir));
    }

    [Fact]
    public void BookWithNoBooksInside_MovesAsAWholeFolder_WithEverythingInIt()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "작가", "치울 작품 テスト"), "001.jpg", "002.jpg", "Thumbs.db");
        MakeBook(Path.Combine(folder, ".neko"), "001_jpg.mask.png");
        var (book, keeper, runDir) = Setup(t, folder);

        var record = HoldFolder.Move(book, keeper, runDir, Now);

        var target = Path.Combine(runDir, "작가", "치울 작품 テスト");
        Assert.False(Directory.Exists(folder));
        Assert.Equal([Path.Combine(".neko", "001_jpg.mask.png"), "001.jpg", "002.jpg", "Thumbs.db"], FilesUnder(target));   // 사이드카와 찌꺼기 파일은 같이 간다
        Assert.Equal(new MoveRecord(folder, target, keeper.Path, 2, "Folder", Now.ToString("o")), record);
        Assert.Equal(3, Directory.GetFiles(keeper.Path).Length);   // 남길 작품은 그대로
    }

    [Fact]
    public void BookWithOtherFilesInIt_MovesOnlyItsPages_AndLeavesTheRest()
    {
        // 그림은 중복이어도 딸린 영상·글·압축이 남길 작품에 있다는 증거는 없다 — 쪽만 옮기고 나머지는 제자리에 둔다
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "작가", "치울 작품"), "001.jpg", "002.jpg", "info.txt");
        MakeBook(Path.Combine(folder, "bonus"), "movie.mp4");
        var (book, keeper, runDir) = Setup(t, folder);

        var record = HoldFolder.Move(book, keeper, runDir, Now);

        Assert.Equal("Files", record.Mode);
        Assert.Equal([Path.Combine("bonus", "movie.mp4"), "info.txt"], FilesUnder(folder));
        Assert.Equal(["001.jpg", "002.jpg"], FilesUnder(Path.Combine(runDir, "작가", "치울 작품")));
    }

    [Fact]
    public void KeeperOrLibraryFolderInsideTheBook_IsNeverCarriedAway()
    {
        // 점으로 시작하는 폴더는 딸려 가는 것(사이드카)이지만, 그 폴더가 남길 작품이거나 따로 넣은 라이브러리 폴더면 두고 간다
        using var t = new TempDir();
        string first = MakeBook(t.At("lib", "제목"), 3), inner = MakeBook(Path.Combine(first, ".번역"), 3);
        string second = MakeBook(t.At("lib", "다른 제목"), 3), other = MakeBook(Path.Combine(second, ".따로 넣은 라이브러리", "작품"), 2);
        var books = Scan(t.At("lib"));
        var keeper = Assert.Single(Scan(inner, BookClass.Translated));
        var runDir = HoldFolder.RunDir(t.At("lib"), Now);

        var keeperInside = HoldFolder.Move(books.BookAt(first), keeper, runDir, Now);
        var rootInside = HoldFolder.Move(books.BookAt(second), keeper, runDir, Now, [Path.GetDirectoryName(other)!]);

        Assert.Equal(("Files", "Files"), (keeperInside.Mode, rootInside.Mode));
        Assert.Equal(3, Directory.GetFiles(inner).Length);
        Assert.Equal(2, Directory.GetFiles(other).Length);
        Assert.True(HoldFolder.Unchanged(keeper));
    }

    [Fact]
    public void OuterBookAfterItsInnerBookWasMoved_GoesIntoTheSpotThatIsAlreadyThere()
    {
        // 안쪽 작품이 먼저 옮겨지면 보관 폴더에 바깥 작품의 자리(폴더)가 이미 생겨 있다 — 차례에 따라 바깥 작품이 "자리가 이미 있다"로 실패하면 안 된다
        using var t = new TempDir();
        string outer = MakeBook(t.At("lib", "시리즈"), 2), inner = MakeBook(Path.Combine(outer, "1권"), 2);
        var (book, keeper, runDir) = Setup(t, outer);
        var innerBook = Scan(t.At("lib")).BookAt(inner);

        HoldFolder.Move(innerBook, keeper, runDir, Now);
        var record = HoldFolder.Move(book, keeper, runDir, Now);

        Assert.Equal("Files", record.Mode);
        Assert.Equal(["001.jpg", "002.jpg", Path.Combine("1권", "001.jpg"), Path.Combine("1권", "002.jpg")], FilesUnder(Path.Combine(runDir, "시리즈")));
        Assert.Empty(FilesUnder(outer));
    }

    [Fact]
    public void RollbackThatCannotPutAPageBack_SaysWhereItIsLeft()
    {
        // 셋째 쪽에서 막히고, 되돌릴 때 첫째 쪽이 안 돌아온다(백신·동기화가 방금 옮긴 파일을 쥐었다): 작품이 두 곳에 갈려 남으니 어디에 남았는지 알린다
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "제목"), "001.jpg", "002.jpg", "003.jpg");
        MakeBook(Path.Combine(folder, "안쪽 작품"), 1);
        var (book, keeper, runDir) = Setup(t, folder);
        void Mover(string from, string to)
        {
            if (from.EndsWith("003.jpg") || (to.StartsWith(folder) && to.EndsWith("001.jpg"))) throw new IOException("잠김");
            File.Move(from, to);
        }

        var error = Assert.ThrowsAny<IOException>(() => HoldFolder.Move(book, keeper, runDir, Now, null, Mover));

        var target = Path.Combine(runDir, "제목");
        Assert.Contains(target, error.Message);
        Assert.Contains("1쪽", error.Message);
        Assert.Equal(["001.jpg"], FilesUnder(target));
        Assert.Equal(["002.jpg", "003.jpg", Path.Combine("안쪽 작품", "001.jpg")], FilesUnder(folder));
    }

    [Theory]
    [InlineData(false)]   // 폴더째 옮긴 것
    [InlineData(true)]    // 쪽 파일만 옮긴 것
    public void Undo_PutsTheBookBackWhereItWas(bool filesOnly)
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "제목"), 3);
        if (filesOnly) MakeBook(Path.Combine(folder, "안쪽 작품"), 1);
        var (book, keeper, runDir) = Setup(t, folder);
        var record = HoldFolder.Move(book, keeper, runDir, Now);
        Assert.Equal(filesOnly ? "Files" : "Folder", record.Mode);

        Assert.True(HoldFolder.Undo(record, book));

        Assert.True(HoldFolder.Unchanged(book));
        Assert.False(Directory.Exists(record.To));
    }

    [Fact]
    public void BookWithABookInside_MovesOnlyItsOwnPages()
    {
        // NekoManga의 결과 폴더가 원고 폴더 안에 있다: 원고(치울 것)의 쪽만 옮기고 결과 폴더는 건드리지 않는다
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "제목"), "001.jpg", "002.jpg", "메모.txt");
        MakeBook(Path.Combine(folder, "제목_neko"), 2);
        var (book, keeper, runDir) = Setup(t, folder);

        var record = HoldFolder.Move(book, keeper, runDir, Now);

        Assert.Equal("Files", record.Mode);
        Assert.Equal(["001.jpg", "002.jpg"], FilesUnder(Path.Combine(runDir, "제목")));
        Assert.Equal(["메모.txt", Path.Combine("제목_neko", "001.jpg"), Path.Combine("제목_neko", "002.jpg")], FilesUnder(folder));
    }

    [Fact]
    public void LibraryFolderThatIsTheBook_MovesOnlyItsPages_IntoItsOwnHoldFolder()
    {
        using var t = new TempDir();
        var root = MakeBook(t.At("작품 하나"), "001.jpg", "002.jpg", "메모.txt");
        var book = Assert.Single(Scan(root));
        MakeBook(t.At("다른 곳", "남길 작품"), 2);
        var keeper = Assert.Single(Scan(t.At("다른 곳")));
        var runDir = HoldFolder.RunDir(root, Now);

        var record = HoldFolder.Move(book, keeper, runDir, Now);

        Assert.Equal("Files", record.Mode);
        Assert.Equal([Path.Combine("_nekoorg", "20261209-102030", "작품 하나", "001.jpg"), Path.Combine("_nekoorg", "20261209-102030", "작품 하나", "002.jpg"), "메모.txt"], FilesUnder(root));
        Assert.Empty(Scan(root));   // 보관 폴더로 간 쪽은 다시 작품으로 잡히지 않는다
    }

    [Fact]
    public void SpotAlreadyTakenInTheHoldFolder_Fails_AndTheBookStaysPut()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "치울 작품"), 2);
        var (book, keeper, runDir) = Setup(t, folder);
        MakeBook(Path.Combine(runDir, "치울 작품"), "먼저 온 파일.jpg");

        Assert.ThrowsAny<IOException>(() => HoldFolder.Move(book, keeper, runDir, Now));

        Assert.Equal(["001.jpg", "002.jpg"], FilesUnder(folder));
        Assert.Equal(["먼저 온 파일.jpg"], FilesUnder(Path.Combine(runDir, "치울 작품")));
    }

    [Fact]
    public void MovingPagesOneByOne_FailsHalfway_PutsThemAllBack()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "제목"), "001.jpg", "002.jpg", "003.jpg", "004.jpg");
        MakeBook(Path.Combine(folder, "안쪽 작품"), 1);
        var (book, keeper, runDir) = Setup(t, folder);

        using (new FileStream(Path.Combine(folder, "003.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))   // 다른 프로그램이 셋째 쪽을 쥐고 있다
            Assert.ThrowsAny<IOException>(() => HoldFolder.Move(book, keeper, runDir, Now));

        Assert.Equal(["001.jpg", "002.jpg", "003.jpg", "004.jpg", Path.Combine("안쪽 작품", "001.jpg")], FilesUnder(folder));
        Assert.False(Directory.Exists(Path.Combine(runDir, "제목")));
        Assert.True(HoldFolder.Unchanged(book));
    }

    [Fact]
    public void WholeFolderInUse_Fails_AndNothingMoves()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "치울 작품"), 3);
        var (book, keeper, runDir) = Setup(t, folder);

        Exception? error;
        using (new FileStream(Path.Combine(folder, "002.jpg"), FileMode.Open, FileAccess.Read, FileShare.Read))   // 뷰어가 한 쪽을 열어 두었다
            error = Record.Exception(() => HoldFolder.Move(book, keeper, runDir, Now));

        Assert.True(error is IOException or UnauthorizedAccessException, $"던진 것: {error}");

        Assert.Equal(["001.jpg", "002.jpg", "003.jpg"], FilesUnder(folder));
        Assert.False(Directory.Exists(Path.Combine(runDir, "치울 작품")));
    }

    [Fact]
    public void Unchanged_IsTrueOnlyWhileThePagesAreAsScanned()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "작품"), 3);
        var book = Assert.Single(Scan(t.At("lib")));
        Assert.True(HoldFolder.Unchanged(book));

        File.WriteAllText(Path.Combine(folder, "메모.txt"), "쪽이 아닌 파일");
        Assert.True(HoldFolder.Unchanged(book));                       // 쪽이 아닌 파일은 상관없다

        File.WriteAllBytes(Path.Combine(folder, "004.jpg"), new byte[5]);
        Assert.False(HoldFolder.Unchanged(book));                      // 쪽이 늘었다
        File.Delete(Path.Combine(folder, "004.jpg"));
        Assert.True(HoldFolder.Unchanged(book));

        var page = Path.Combine(folder, "002.jpg");
        var bytes = File.ReadAllBytes(page);
        var when = File.GetLastWriteTimeUtc(page);
        File.WriteAllBytes(page, new byte[bytes.Length + 1]);
        Assert.False(HoldFolder.Unchanged(book));                      // 쪽의 크기가 바뀌었다
        File.WriteAllBytes(page, bytes);
        File.SetLastWriteTimeUtc(page, when.AddSeconds(5));
        Assert.False(HoldFolder.Unchanged(book));                      // 크기는 같아도 다시 쓰였다
        File.SetLastWriteTimeUtc(page, when);
        Assert.True(HoldFolder.Unchanged(book));

        File.Delete(Path.Combine(folder, "003.jpg"));
        Assert.False(HoldFolder.Unchanged(book));                      // 쪽이 줄었다
        Directory.Delete(folder, recursive: true);
        Assert.False(HoldFolder.Unchanged(book));                      // 폴더가 없다
    }

    [Fact]
    public void Records_AreAppended_AndReadBack()
    {
        using var t = new TempDir();
        var runDir = t.At("lib", "_nekoorg", "20261209-102030");
        var first = new MoveRecord(@"D:\만화\a", @"D:\만화\_nekoorg\x\a", @"D:\만화\남길 것 テスト", 24, "Folder", Now.ToString("o"));
        var second = new MoveRecord(@"D:\만화\b", @"D:\만화\_nekoorg\x\b", @"E:\다른 곳\남길 것", 3, "Files", Now.AddSeconds(1).ToString("o"));

        Assert.Empty(HoldFolder.ReadRecords(runDir));
        HoldFolder.AppendRecord(runDir, first);
        HoldFolder.AppendRecord(runDir, second);

        Assert.Equal([first, second], HoldFolder.ReadRecords(runDir));
        var text = File.ReadAllText(Path.Combine(runDir, HoldFolder.RecordFile));
        Assert.Contains("남길 것 テスト", text);   // 사람이 열어 볼 수 있게 글자를 그대로 적는다
        Assert.Equal([HoldFolder.RecordFile], FilesUnder(runDir));
    }

    [Fact]
    public void RecordFileWithAnEmptyEntry_IsBroken_SetAside_NotOverwritten()
    {
        // 손으로 고쳐 빈 칸이 생긴 기록도 깨진 것 — 그대로 덧붙이면 읽는 쪽이 빈 줄에 걸림
        using var t = new TempDir();
        var runDir = t.At("lib", "_nekoorg", "20261209-102030");
        Directory.CreateDirectory(runDir);
        File.WriteAllText(Path.Combine(runDir, HoldFolder.RecordFile), "[null]");
        var record = new MoveRecord(@"D:\b", @"D:\_nekoorg\x\b", @"D:\k", 3, "Folder", Now.ToString("o"));

        HoldFolder.AppendRecord(runDir, record);

        Assert.Equal([record], HoldFolder.ReadRecords(runDir));
        Assert.Equal("[null]", File.ReadAllText(Assert.Single(Directory.GetFiles(runDir, HoldFolder.RecordFile + ".broken-*"))));
    }

    [Fact]
    public void RecordFileLockedByAnotherProgram_Throws_AndKeepsTheRecord()
    {
        // 동기화·백신이 잠깐 쥔 것은 깨진 것이 아님 (읽기는 막고 이름 바꾸기는 열어 둔 잠금)
        using var t = new TempDir();
        var runDir = t.At("lib", "_nekoorg", "20261209-102030");
        var first = new MoveRecord(@"D:\a", @"D:\_nekoorg\x\a", @"D:\k", 3, "Folder", Now.ToString("o"));
        HoldFolder.AppendRecord(runDir, first);
        var path = Path.Combine(runDir, HoldFolder.RecordFile);

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Delete))
            Assert.ThrowsAny<IOException>(() => HoldFolder.AppendRecord(runDir, first with { From = @"D:\b" }));

        Assert.Empty(Directory.GetFiles(runDir, HoldFolder.RecordFile + ".broken-*"));
        Assert.Equal([first], HoldFolder.ReadRecords(runDir));
    }

    [Fact]
    public void BrokenRecordFile_IsSetAside_NotOverwritten()
    {
        // 깨진 기록을 빈 목록으로 읽고 덮어쓰면 앞서 옮긴 것의 기록이 사라진다
        using var t = new TempDir();
        var runDir = t.At("lib", "_nekoorg", "20261209-102030");
        Directory.CreateDirectory(runDir);
        File.WriteAllText(Path.Combine(runDir, HoldFolder.RecordFile), "[{\"From\": \"D:\\\\a\", \"To\"");
        var record = new MoveRecord(@"D:\b", @"D:\_nekoorg\x\b", @"D:\k", 3, "Folder", Now.ToString("o"));

        HoldFolder.AppendRecord(runDir, record);

        Assert.Equal([record], HoldFolder.ReadRecords(runDir));
        var aside = Assert.Single(Directory.GetFiles(runDir, HoldFolder.RecordFile + ".broken-*"));
        Assert.Contains("D:\\\\a", File.ReadAllText(aside));
    }

    [Fact]
    public void WholeFolderMove_LongSidecarPath_CountsTowardTheLimit()
    {
        // 폴더째 옮기면 사이드카(.neko\…)도 같이 감 — 쪽 이름만 보면 사이드카 경로가 260자를 넘어 열지 못하게 됨
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "작품"), "001.jpg", "002.jpg");
        int s = folder.Length;
        MakeBook(Path.Combine(folder, ".neko"), new string('n', 248 - s - ".png".Length) + ".png");   // 원래 자리에서 255자
        var (book, keeper, _) = Setup(t, folder);
        var hold = t.At("h");
        var target = hold + "\\" + new string('t', s + 5 - hold.Length - 1);   // 원래 자리보다 5자 긺 → 사이드카가 260자

        var error = Assert.ThrowsAny<IOException>(() => HoldFolder.MoveTo(book, keeper, target, Now));

        Assert.Contains("260", error.Message);
        Assert.True(Directory.Exists(Path.Combine(folder, ".neko")));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public void Check_LitterFileLongerThanThePages_DoesNotMakeTheMoveTooLong()
    {
        // 폴더째 옮길 때 찌꺼기 이름(숨김 desktop.ini·.cover.ico)은 길이에 안 셈 — 쪽 이름보다 길어도 옮기기를 막지 않음. 쪽은 숨김이어도 그대로 셈(이름으로 가림)
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "작품"), "001.jpg", "desktop.ini", ".cover.ico");
        var longFolder = MakeBook(t.At("lib", "긴 쪽"), "0000000001.jpg", "desktop.ini");
        string[] hidden = [Path.Combine(folder, "desktop.ini"), Path.Combine(folder, ".cover.ico"), Path.Combine(longFolder, "desktop.ini"), Path.Combine(longFolder, "0000000001.jpg")];
        try
        {
            foreach (var f in hidden) File.SetAttributes(f, FileAttributes.Hidden);
            var books = Scan(t.At("lib"));
            var hold = t.At("h");
            var target = Path.Combine(hold, new string('t', HoldFolder.MaxExplorerPath - 10 - hold.Length - 1));   // 쪽(001.jpg)은 한도보다 2자 짧고 desktop.ini는 2자 긴 자리
            Assert.True(Path.Combine(target, "001.jpg").Length < HoldFolder.MaxExplorerPath);
            Assert.True(Path.Combine(target, "desktop.ini").Length >= HoldFolder.MaxExplorerPath);
            Assert.True(Path.Combine(target, ".cover.ico").Length >= HoldFolder.MaxExplorerPath);

            Assert.False(HoldFolder.Check(books.BookAt(folder), null, target, null));   // 던지지 않고 폴더째 옮김

            var error = Assert.ThrowsAny<IOException>(() => HoldFolder.Check(books.BookAt(longFolder), null, target, null));   // 같은 자리라도 쪽 이름이 넘으면 막음
            Assert.Contains("260", error.Message);
        }
        finally
        {
            foreach (var f in hidden) File.SetAttributes(f, FileAttributes.Normal);
        }
    }

    [Fact]
    public void PageHeldForAMoment_IsTriedAgain_AndMoves()
    {
        // 동기화·백신이 잠깐 쥔 쪽(공유 위반)은 잠시 뒤 다시 해 봄 — 한 번 막혔다고 되돌리지 않음
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "제목"), "001.jpg", "002.jpg", "info.txt");   // 딸린 파일이 있어 쪽만 옮김
        var (book, keeper, runDir) = Setup(t, folder);
        int calls = 0;
        void Mover(string from, string to)
        {
            if (calls++ == 0) throw new IOException("다른 프로그램이 쥐고 있음", unchecked((int)0x80070020));
            File.Move(from, to);
        }

        var record = HoldFolder.Move(book, keeper, runDir, Now, null, Mover);

        Assert.Equal(HoldFolder.ModeFiles, record.Mode);
        Assert.Equal(["001.jpg", "002.jpg"], FilesUnder(record.To));
        Assert.Equal(["info.txt"], FilesUnder(folder));
    }

    [Fact]
    public void MoveThatWouldPushThePathPastWhatExplorerCanOpen_IsRefused()
    {
        // 원래 자리는 260자 안쪽인데 보관 폴더로 가면(_nekoorg\시각\ 만큼 길어짐) 넘는 작품: 옮기면 탐색기로 열지도 되돌리지도 못한다
        using var t = new TempDir();
        int room = HoldFolder.MaxExplorerPath - 4 - (t.At("lib").Length + 1) - "\\001.jpg".Length;   // 쪽 파일의 경로가 한도보다 4자 짧게
        var folder = MakeBook(t.At("lib", new string('가', room)), 2);
        var (book, keeper, runDir) = Setup(t, folder);
        Assert.True(book.PagePath(0).Length < HoldFolder.MaxExplorerPath);
        Assert.True(Path.Combine(HoldFolder.TargetFor(book, runDir), "001.jpg").Length >= HoldFolder.MaxExplorerPath);

        var error = Assert.ThrowsAny<IOException>(() => HoldFolder.Move(book, keeper, runDir, Now));

        Assert.Contains("260", error.Message);
        Assert.Equal(["001.jpg", "002.jpg"], FilesUnder(folder));
        Assert.False(Directory.Exists(runDir));
    }

    [Fact]
    public void VeryLongPath_IsMoved()
    {
        // 제목이 긴 작품이 깊은 폴더에 있으면 경로가 260자를 넘는다 — 원래부터 넘던 작품은 그대로 옮긴다(더 나빠질 것이 없다)
        using var t = new TempDir();
        var deep = t.At("lib", new string('가', 60), new string('나', 60), new string('다', 60), "제목 " + new string('라', 60));
        MakeBook(deep, 2);
        var (book, keeper, runDir) = Setup(t, deep);
        Assert.True(HoldFolder.TargetFor(book, runDir).Length > 260);

        HoldFolder.Move(book, keeper, runDir, Now);

        Assert.False(Directory.Exists(deep));
        Assert.Equal(2, Directory.GetFiles(HoldFolder.TargetFor(book, runDir)).Length);
    }


    [Fact]
    public void MoveTo_ExplicitTarget_MovesTheWholeFolder_AndRecordsFromTo()
    {
        using var t = new TempDir();
        var folder = MakeBook(t.At("lib", "작품"), 3);
        var book = Scan(t.At("lib")).BookAt(folder);
        var target = t.At("작가", "완료", "작품");

        var record = HoldFolder.MoveTo(book, null, target, Now);

        Assert.False(Directory.Exists(folder));
        Assert.Equal(["001.jpg", "002.jpg", "003.jpg"], Directory.GetFiles(target).Select(Path.GetFileName));
        Assert.Equal((folder, target, "", 3, HoldFolder.ModeFolder), (record.From, record.To, record.Keeper, record.Pages, record.Mode));
    }
}
