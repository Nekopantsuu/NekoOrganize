using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>SeriesPlanner — 같은 폴더 안의 작품 이름으로 시리즈 후보를 묶고 합칠 차례·자리·쪽 이름을 정함. 경로 글만 다룸(파일 없음).
/// 번역과 미번역의 권이 섞이면 안 되고, 차례가 애매하거나 합치면 안 되는 후보는 확인 필요여야 함.</summary>
public class SeriesPlannerTests
{
    private const string A = @"C:\lib\A";

    private static LanguageBook Book(string folder, string name, int pages = 3, bool held = false)
    {
        var root = Path.Combine(A, folder.Split(Path.DirectorySeparatorChar)[0]);
        return new LanguageBook(new Book(Path.Combine(A, folder, name), root, BookClass.Raw, null, null,
            [.. Enumerable.Range(1, pages).Select(i => new BookPage($"{i:00}.JPG", 100, 0))]), folder.StartsWith("미번역"), held);
    }

    private static IReadOnlyList<SeriesGroup> Plan(IReadOnlyList<LanguageBook> books, bool samePictures = false, Func<string, bool>? exists = null, Func<string, bool>? hasOther = null) =>
        SeriesPlanner.Plan(A, books, _ => samePictures, exists ?? (_ => false), hasOther ?? (_ => false));

    [Fact]
    public void Plan_VolumesInOneFolder_BecomeOneSeries_InReadingOrder()
    {
        var group = Assert.Single(Plan([Book("번역", "[X] Title 3"), Book("번역", "[X] Title [Extra]"), Book("번역", "[X] Title"), Book("번역", "[X] Title 2"), Book("번역", "[X] Other")]));

        Assert.Equal(["[X] Title", "[X] Title 2", "[X] Title 3", "[X] Title [Extra]"], group.Volumes.Select(v => v.Book.Name));
        Assert.Equal(Path.Combine(A, "번역", "[X] Title" + SeriesPlanner.SameNameSuffix), group.Target);   // 첫 권의 폴더 이름이 곧 제목이라 덧붙임
        Assert.Equal(SeriesReview.None, group.Review);
        Assert.Equal(12, group.Pages);
    }

    [Fact]
    public void Plan_TranslatedAndUntranslatedVolumes_AreNeverMixed()
    {
        // 사용자 결정: 번역과 미번역은 따로 — 언어 폴더(미번역 아래 일본어)도 폴더가 다르면 따로
        var japanese = Path.Combine("미번역", "일본어");
        var groups = Plan([Book("번역", "Title 1"), Book("미번역", "Title 2"), Book(japanese, "Title 3"), Book(japanese, "Title 4")]);

        var group = Assert.Single(groups);
        Assert.Equal(["Title 3", "Title 4"], group.Volumes.Select(v => v.Book.Name));
        Assert.Equal(SeriesReview.None, group.Review);
    }

    [Fact]
    public void Plan_ASingleBook_OrABookWithNoTitle_IsNotASeries()
    {
        Assert.Empty(Plan([Book("번역", "Title 2"), Book("번역", "[X] (1)"), Book("번역", "[Y] (2)")]));
    }

    [Theory]
    [InlineData("Title 2", "Title 2 [v2]", SeriesReview.SameNumber)]        // 같은 권을 두 번 받음
    [InlineData("Title", "Title [DL]", SeriesReview.NoOrder)]               // 번호 없는 권이 둘 → 차례를 모름
    [InlineData("Title", "Title 1", SeriesReview.SameNumber)]               // 번호 없는 권은 첫 권으로 침 → 1권과 겹침
    public void Plan_UnclearOrder_NeedsReview(string a, string b, SeriesReview expected)
    {
        var group = Assert.Single(Plan([Book("번역", a), Book("번역", b)]));

        Assert.Equal(expected, group.Review);
        Assert.True(group.NeedsReview);
        Assert.False(group.Blocked);   // 사용자가 보고 체크하면 합칠 수 있음
    }

    [Fact]
    public void Plan_ThingsThatMustNotBeMerged_AreBlocked()
    {
        var plain = new[] { Book("번역", "Title 1"), Book("번역", "Title 2") };
        var longName = new string('가', 245);

        Assert.Equal(SeriesReview.Tied, Assert.Single(Plan([Book("번역", "Title 1", held: true), Book("번역", "Title 2")])).Review);
        Assert.Equal(SeriesReview.OtherContent, Assert.Single(Plan(plain, hasOther: p => p.EndsWith("Title 2"))).Review);
        Assert.Equal(SeriesReview.TargetExists, Assert.Single(Plan(plain, exists: p => p == Path.Combine(A, "번역", "Title"))).Review);
        Assert.Equal(SeriesReview.LongPath, Assert.Single(Plan([Book("번역", longName + " 1"), Book("번역", longName + " 2")])).Review);
        Assert.All(new[] { SeriesReview.Tied, SeriesReview.OtherContent, SeriesReview.TargetExists, SeriesReview.LongPath },
            r => Assert.True(new SeriesGroup(A, "t", [], "x", r).Blocked));
    }

    [Fact]
    public void Plan_VolumesWithTheSamePictures_NeedReview()
    {
        // 그림이 같은 권이 섞이면 한 폴더에 같은 쪽이 두 번 들어감
        Assert.Equal(SeriesReview.SamePictures, Assert.Single(Plan([Book("번역", "Title 1"), Book("번역", "Title 2")], samePictures: true)).Review);
    }

    [Fact]
    public void Plan_AVolumeThatWasUndone_NeedsReview_AsUndone()
    {
        // 사용자 결정: 전에 합쳤다가 푼 시리즈는 다시 찾아도 체크를 풀어 보임 (막지는 않음)
        LanguageBook[] books = [Book("번역", "Title 1"), Book("번역", "Title 2")];
        var undone = Path.Combine(A, "번역", "Title 2");

        var group = Assert.Single(SeriesPlanner.Plan(A, books, _ => false, _ => false, _ => false, p => p == undone));

        Assert.Equal(SeriesReview.Undone, group.Review);
        Assert.True(group.NeedsReview);
        Assert.False(group.Blocked);
        Assert.Equal(SeriesReview.None, Assert.Single(Plan(books)).Review);   // 푼 기록이 없으면 그대로
    }

    [Fact]
    public void Plan_UndoneDoesNotHideAStrongerReason()
    {
        // 같은 번호의 권이 둘 → 그 까닭이 더 쓸모 있음
        var group = Assert.Single(SeriesPlanner.Plan(A, [Book("번역", "Title 1"), Book("번역", "Title 1 [b]")], _ => false, _ => false, _ => false, _ => true));

        Assert.Equal(SeriesReview.SameNumber, group.Review);
    }

    [Fact]
    public void FileNames_SortInReadingOrder_AndKeepEachPagesExtension()
    {
        var group = Assert.Single(Plan([Book("번역", "Title 1", 2), Book("번역", "Title 2", 1200)]));

        var names = SeriesPlanner.FileNames(group.Volumes);

        Assert.Equal([("01.JPG", "1-0001.jpg"), ("02.JPG", "1-0002.jpg")], names[0]);
        Assert.Equal(("1200.JPG", "2-1200.jpg"), names[1][^1]);
        var all = names.SelectMany(v => v.Select(n => n.To)).ToList();
        Assert.Equal(all, all.Order(StringComparer.Ordinal));   // 이름순 = 읽는 차례
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void FileNames_TenOrMoreVolumes_PadTheVolumeNumber()
    {
        var volumes = Enumerable.Range(1, 11).Select(i => new SeriesVolume(Book("번역", $"Title {i}", 1).Book, i, false)).ToList();

        var names = SeriesPlanner.FileNames(volumes);

        Assert.Equal("02-001.jpg", names[1][0].To);
        Assert.Equal("11-001.jpg", names[10][0].To);
    }

    [Fact]
    public void Basis_ChangesWithTheRootsAndFolderNames()
    {
        var s = new AppSettings { ArtistRoots = "D:/a" };

        Assert.True(new SeriesPlan([], SeriesPlan.BasisOf(s)).IsCurrentFor(s));
        Assert.False(new SeriesPlan([], SeriesPlan.BasisOf(s)).IsCurrentFor(new AppSettings { ArtistRoots = "D:/b" }));
        Assert.False(new SeriesPlan([], SeriesPlan.BasisOf(s)).IsCurrentFor(new AppSettings { ArtistRoots = "D:/a", ArtistRawNames = "원본" }));
        Assert.False(new SeriesPlan([]).IsCurrentFor(s));
    }
}
