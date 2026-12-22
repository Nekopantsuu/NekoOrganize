using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.LibraryTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>CoverScanner — 작가 폴더 하나에서 표지 판정에 쓸 사실을 모음 (읽기만 함). 쪽은 가짜 파일, 표지 파일은 바이트만 맞춘 것.</summary>
public class CoverScannerTests
{
    private static readonly byte[] Ico = [1, 2, 3];
    private const FileAttributes HiddenSystem = FileAttributes.Hidden | FileAttributes.System;

    [Fact]
    public void Scan_DoneLeaf_Root_AndParent()
    {
        using var shelf = new Shelf();
        var leaf = MakeBook(shelf.At("완료", "x"), 2);
        MakeBook(shelf.At("완료"), 1);
        var parent = MakeBook(shelf.At("완료", "묶음"), 1);
        var child = MakeBook(shelf.At("완료", "묶음", "y"), 1);
        MakeBook(shelf.At("번역", "z"), 1);

        var facts = shelf.Scan();

        Assert.Equal([shelf.At("완료"), leaf, parent, child], facts.Folders.Select(f => f.Path));
        Assert.True(shelf.At(facts, leaf) is { InDone: true, IsDoneRoot: false, IsLeaf: true, Hidden: false, HasOther: false, Tied: false, Pages.Count: 2 });
        Assert.True(shelf.At(facts, shelf.At("완료")) is { InDone: true, IsDoneRoot: true, IsLeaf: false });
        Assert.True(shelf.At(facts, parent) is { IsLeaf: false, HasOther: true });
        Assert.True(shelf.At(facts, child).IsLeaf);
        Assert.Equal((shelf.Root, 0, true), (facts.Artist, facts.Removed.Count, facts.RemovedReadable));
        Assert.Empty(shelf.Problems);
    }

    [Fact]
    public void Scan_HiddenBook_AndExtraFile_AreMarked()
    {
        using var shelf = new Shelf();
        var hidden = MakeBook(shelf.At("완료", "x"), 1);
        var extra = MakeBook(shelf.At("완료", "y"), 1);
        File.WriteAllText(Path.Combine(extra, "소개.txt"), "글");
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);
        try
        {
            var facts = shelf.Scan();
            Assert.True(shelf.At(facts, hidden) is { Hidden: true, HasOther: false });
            Assert.True(shelf.At(facts, extra) is { Hidden: false, HasOther: true });
        }
        finally { File.SetAttributes(hidden, FileAttributes.Directory); }
    }

    // ── NekoManga 얽힘 ──

    [Fact]
    public void Tied_WhenAResultPointsAtTheBook()
    {
        using var shelf = new Shelf();
        var source = MakeBook(shelf.At("완료", "x"), 1);
        var free = MakeBook(shelf.At("완료", "y"), 1);
        MakeResult(shelf.At("번역", "x_neko"), source);

        var facts = shelf.Scan();
        Assert.Equal((true, false), (shelf.At(facts, source).Tied, shelf.At(facts, free).Tied));
    }

    [Fact]
    public void Tied_WhenARenamedResultOrOneInDonePointsAtTheBook()
    {
        using var shelf = new Shelf();
        var a = MakeBook(shelf.At("완료", "a"), 1);
        var b = MakeBook(shelf.At("완료", "b"), 1);
        var c = MakeBook(shelf.At("완료", "c"), 1);
        MakeResult(shelf.At("번역", "이름 바꾼 결과"), a);
        MakeResult(shelf.At("완료", "b_neko"), b);
        var former = MakeResult(shelf.At("완료", "전에 결과"), c);

        var facts = shelf.Scan();
        Assert.All([a, b, c], f => Assert.True(shelf.At(facts, f).Tied));
        Assert.False(shelf.At(facts, former).Tied);   // 전에 결과였던 완료 작품 자신은 끝난 번역본
        Assert.DoesNotContain(facts.Folders, f => f.Path == shelf.At("완료", "b_neko"));
    }

    [Fact]
    public void Tied_WhenAResultIsInside()
    {
        using var shelf = new Shelf();
        var named = MakeBook(shelf.At("완료", "x"), 1);
        MakeBook(shelf.At("완료", "x", "x_neko"), 1);
        var renamed = MakeBook(shelf.At("완료", "y"), 1);
        MakeResult(shelf.At("완료", "y", "번역본"), @"C:\없는 곳\y");

        var facts = shelf.Scan();
        Assert.True(shelf.At(facts, named).Tied);
        Assert.True(shelf.At(facts, renamed).Tied);
    }

    [Fact]
    public void Tied_TheWholeArtist_WhenAnOwnerIsUnreadable()
    {
        using var shelf = new Shelf();
        var a = MakeBook(shelf.At("완료", "a"), 1);
        var moved = MakeBook(shelf.At("중복", "b"), 1);
        MakeCover(moved);
        var result = MakeResult(shelf.At("번역", "q_neko"), @"C:\없는 곳\q");
        File.WriteAllText(Path.Combine(result, ".neko", "001.owner"), "{ 깨짐");

        var facts = shelf.Scan();
        Assert.True(shelf.At(facts, a).Tied);
        Assert.True(shelf.At(facts, moved).Tied);
        Assert.Contains(shelf.Problems, p => p.Path == result);
    }

    // ── 표식 걷기 ──

    [Fact]
    public void Walk_FindsOurFoldersOutsideDone()
    {
        using var shelf = new Shelf();
        var moved = MakeBook(shelf.At("중복", "번역", "x"), 2);
        var marker = MakeCover(moved);
        var empty = shelf.At("완료", "빈 것");
        MakeCover(empty);
        var foreign = MakeBook(shelf.At("중복", "남의 것"), 1);
        File.WriteAllText(Path.Combine(foreign, "desktop.ini"), "[.ShellClassInfo]");

        var facts = shelf.Scan();

        Assert.Equal([empty, moved], facts.Folders.Select(f => f.Path).Order(StringComparer.Ordinal));   // 우리 것이 아닌 desktop.ini는 완료 밖이면 줄이 없음
        Assert.True(shelf.At(facts, moved) is { InDone: false, Pages.Count: 2, IsDoneRoot: false });
        Assert.Equal(marker, shelf.At(facts, moved).Disk.Marker);
        Assert.True(shelf.At(facts, empty) is { InDone: true, Pages.Count: 0 });
        Assert.Empty(shelf.Problems);
        Assert.Empty(shelf.Scan(walkMarkers: false).Folders);
    }

    [Fact]
    public void Walk_CoverOnAResultFolder_IsTied()
    {
        using var shelf = new Shelf();
        var result = MakeBook(shelf.At("완료", "x_neko"), 1);
        MakeCover(result);

        // 결과 폴더는 NekoManga가 아직 쓰는 자리 — 걷지도 않음
        Assert.True(shelf.At(shelf.Scan(), result).Tied);
    }

    [Fact]
    public void Walk_HiddenSystemFolder_ReadsItsOwnDesktopIni_ButDoesNotEnter()
    {
        using var shelf = new Shelf();
        var iconed = MakeBook(shelf.At("완료", "x"), 1);
        MakeCover(iconed);
        MakeCover(MakeBook(Path.Combine(iconed, "안"), 1));
        File.SetAttributes(iconed, FileAttributes.Directory | HiddenSystem);
        try
        {
            var facts = shelf.Scan();
            Assert.Equal(iconed, Assert.Single(facts.Folders).Path);
            Assert.True(facts.Folders[0] is { InDone: true, Hidden: true, Pages.Count: 1 });
            Assert.NotNull(facts.Folders[0].Disk.Marker);
            Assert.Empty(shelf.Problems);
        }
        finally { File.SetAttributes(iconed, FileAttributes.Directory); }
    }

    [Fact]
    public void Walk_SkipsTrashDotFoldersAndLinks_ByNameFirst()
    {
        using var shelf = new Shelf();
        using var elsewhere = new TempDir();
        var outside = MakeBook(elsewhere.At("x"), 1);
        MakeCover(outside);
        var trash = shelf.At("$RECYCLE.BIN");
        MakeCover(trash);
        MakeCover(Path.Combine(trash, "안"));
        MakeCover(shelf.At(".nekoorg", "covers", "20261222-000000", "1"));
        MakeCover(shelf.At("중복", ".숨은 것"));
        var link = shelf.At("중복", "이어 붙인 것");
        Directory.CreateDirectory(shelf.At("중복"));
        MakeJunction(link, outside);
        string[] hidden = [trash, link, shelf.At("중복", ".숨은 것")];
        foreach (var dir in hidden) File.SetAttributes(dir, File.GetAttributes(dir) | HiddenSystem);
        try
        {
            Assert.Empty(shelf.Scan().Folders);
            Assert.Empty(shelf.Problems);
        }
        finally
        {
            foreach (var dir in hidden) File.SetAttributes(dir, File.GetAttributes(dir) & ~HiddenSystem);
            Directory.Delete(link);
        }
    }

    [Fact]
    public void LockedDesktopIni_IsAnUnreadableRowInDone_AndAProblemElsewhere()
    {
        using var shelf = new Shelf();
        var done = MakeBook(shelf.At("완료", "x"), 1);
        var moved = MakeBook(shelf.At("중복", "y"), 1);
        MakeCover(done);
        MakeCover(moved);
        using (File.Open(Path.Combine(done, "desktop.ini"), FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(Path.Combine(moved, "desktop.ini"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var facts = shelf.Scan();
            Assert.Equal(done, Assert.Single(facts.Folders).Path);
            Assert.False(facts.Folders[0].Disk.IniReadable);
            Assert.Equal(moved, Assert.Single(shelf.Problems).Path);
        }
    }

    // ── 걷은 기록 ──

    [Fact]
    public void RemovalRecords_AreRead_AndABrokenOrLockedFileIsAProblem()
    {
        using var shelf = new Shelf();
        var records = shelf.At(".nekoorg");
        var removal = new CoverRemoval(shelf.At("완료", "x"), Path.Combine(records, "covers", "t", "1"), ["desktop.ini"], true, "K", "2026-12-22T00:00:00");
        CoverRecords.Append(records, [removal]);

        var facts = shelf.Scan();
        Assert.Equal(removal.Folder, Assert.Single(facts.Removed).Folder);
        Assert.True(facts.RemovedReadable);
        Assert.Empty(shelf.Problems);

        var file = Path.Combine(records, "covers.json");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(shelf.Scan().RemovedReadable);
        Assert.Equal(file, Assert.Single(shelf.Problems).Path);

        File.WriteAllText(file, "[ 깨짐");
        Assert.False(shelf.Scan().RemovedReadable);
        Assert.Equal(file, Assert.Single(shelf.Problems).Path);
    }

    /// <summary>NekoManga 결과를 흉내 냄: 쪽 하나와 그 owner (원본 = source\001.jpg)</summary>
    private static string MakeResult(string folder, string source)
    {
        MakeBook(folder, "001.png");
        Directory.CreateDirectory(Path.Combine(folder, ".neko"));
        File.WriteAllText(Path.Combine(folder, ".neko", "001.owner"),
            System.Text.Json.JsonSerializer.Serialize(new { Source = Path.Combine(source, "001.jpg"), SrcLen = 10 }));
        return folder;
    }

    /// <summary>폴더에 우리 표지 파일 둘을 놓음 (속성은 안 건드림)</summary>
    private static CoverMarker MakeCover(string folder)
    {
        Directory.CreateDirectory(folder);
        var marker = new CoverMarker(new string('0', 32), "001.jpg", FolderIcon.HashOf(Ico), "", SystemAdded: true);
        File.WriteAllBytes(Path.Combine(folder, "desktop.ini"), DesktopIni.Build(marker));
        File.WriteAllBytes(Path.Combine(folder, ".cover.ico"), Ico);
        return marker;
    }

    /// <summary>판 폴더 셋이 든 작가 폴더</summary>
    private sealed class Shelf : IDisposable
    {
        private readonly TempDir _dir = new();
        public string Root => At();
        /// <summary>마지막 훑기의 문제들</summary>
        public List<ScanProblem> Problems { get; } = [];

        public Shelf()
        {
            foreach (var name in new[] { "미번역", "번역", "무검열" }) Directory.CreateDirectory(At(name));
        }

        public string At(params string[] parts) => _dir.At(["작가", .. parts]);
        public CoverFolder At(CoverFacts facts, string folder) => facts.Folders.Single(f => f.Path == folder);

        public CoverFacts Scan(bool walkMarkers = true)
        {
            Problems.Clear();
            var artist = new ArtistFolder(Root, [new(BookClass.Raw, At("미번역")), new(BookClass.Translated, At("번역")), new(BookClass.Uncensored, At("무검열"))]);
            return CoverScanner.Scan(artist, walkMarkers, Problems, default);
        }

        public void Dispose() => _dir.Dispose();
    }
}
