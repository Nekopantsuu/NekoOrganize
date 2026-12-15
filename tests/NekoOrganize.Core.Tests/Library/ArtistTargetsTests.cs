using System.Text.RegularExpressions;
using NekoOrganize.Core.Library;
using static NekoOrganize.Core.Tests.ShelfTestHelpers;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>ArtistTargets — 작가 폴더 방식에서 작품이 옮겨 갈 자리(완료·중복·학습)를 지음. 파일은 만들지 않고 "이미 있음"은 시험이 대신 줌.
/// 자리를 잘못 지으면 판이 엉뚱한 폴더로 가거나, 제목이 두 번 들어간 긴 경로가 되어 옮기지 못함.</summary>
public class ArtistTargetsTests
{
    private const string A = @"C:\lib\A";
    private const string Title = "[Doji Ro] 긴 제목 テスト (3699711) [Chinese]";

    private static ArtistPlanItem Line(ShelfItem item, ArtistAction action) => new(item, action, null, null);

    [Fact]
    public void DoneName_ResultTakesTheSourceName_OrDropsTheSuffix()
    {
        var withSource = Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 3), "무검열", sourceName: "u").Item;
        var noSource = Shelf("x_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 3), "무검열", state: NekoState.NoSource).Item;
        var copy = Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 3)).Item;

        Assert.Equal("u", ArtistTargets.DoneName(withSource));
        Assert.Equal("x", ArtistTargets.DoneName(noSource));
        Assert.Equal("t", ArtistTargets.DoneName(copy));
        Assert.Equal(Path.Combine(A, "완료", "u"), ArtistTargets.DoneTarget(withSource));
    }

    [Fact]
    public void DuplicateTarget_KeepsOriginAndRelativePath_AndNumbersRepeats()
    {
        var root = Path.Combine(A, "무검열");
        var book = new Book(Path.Combine(root, "번역완료", "x_neko"), root, BookClass.UncensoredTranslated, null, null, [new BookPage("001.png", 10, 0)]);
        var item = new ShelfItem(book, ShelfKind.Result, "무검열", A, Neko: true);
        var plain = Path.Combine(A, "중복", "무검열", "번역완료", "x_neko");

        Assert.Equal(plain, ArtistTargets.DuplicateTarget(item, _ => false));
        Assert.Equal(plain + " (2)", ArtistTargets.DuplicateTarget(item, p => p == plain));
        Assert.Equal(plain + " (3)", ArtistTargets.DuplicateTarget(item, p => p == plain || p == plain + " (2)"));
    }

    [Fact]
    public void TrainingWorkFor_FolderOfAnotherWorkWithTheSameName_GetsANumber()
    {
        // 무검열·무삭제에 이름이 같은 다른 작품이 있으면 학습 폴더가 섞이면 안 됨 — 지난 기록의 판 경로로 같은 작품인지 봄
        var known = new Dictionary<string, IReadOnlyCollection<string>?>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine(A, "학습", "x")] = [Path.Combine(A, "무삭제", "x")],
            [Path.Combine(A, "학습", "x (2)")] = [Path.Combine(A, "무검열", "x")],
            [Path.Combine(A, "학습", "y")] = null,   // 기록 없는 폴더 (누가 만든 것인지 모름)
        };
        string Work(string name, string id) => ArtistTargets.TrainingWorkFor(A, name, [id], p => known.GetValueOrDefault(p), known.ContainsKey);

        Assert.Equal(Path.Combine(A, "학습", "x"), Work("x", Path.Combine(A, "무삭제", "x")));
        Assert.Equal(Path.Combine(A, "학습", "x (2)"), Work("x", Path.Combine(A, "무검열", "x")));   // 지난 실행의 같은 작품 폴더
        Assert.Equal(Path.Combine(A, "학습", "x (3)"), Work("x", Path.Combine(A, "무수정", "x")));   // 둘 다 다른 작품 것
        Assert.Equal(Path.Combine(A, "학습", "y (2)"), Work("y", Path.Combine(A, "무검열", "y")));
    }

    [Fact]
    public void TrainingTarget_SidesAndRepeats_TitleAppearsOnce()
    {
        var work = ArtistTargets.TrainingWork(A, Title);
        Assert.Equal(work, ArtistTargets.TrainingWorkFor(A, Title, [], _ => null, _ => false));   // 아직 없으면 그 자리
        var censored = Shelf(Title + " [Korean]", ShelfKind.Copy, BookClass.Translated, Ids(1, 3), "번역").Item;
        var waiting = Shelf(Title, ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 3), "무검열").Item;

        Assert.Equal(Path.Combine(A, "학습", Title), work);
        var path = ArtistTargets.TrainingTarget(work, censored, _ => false);
        Assert.Equal(Path.Combine(work, "검열", "번역"), path);
        Assert.Single(Regex.Matches(path, Regex.Escape(Title)));
        Assert.Equal(Path.Combine(work, "무검열"), ArtistTargets.TrainingTarget(work, waiting, _ => false));
        Assert.Equal(Path.Combine(work, "무검열") + " (2)", ArtistTargets.TrainingTarget(work, waiting, p => p == Path.Combine(work, "무검열")));
        Assert.Equal(Path.Combine(work, "검열", "번역") + " (2)", ArtistTargets.TrainingTarget(work, censored, p => p == Path.Combine(work, "검열", "번역")));
    }

    [Fact]
    public void WorkName_PrefersTheResultsSource()
    {
        var t = Shelf("t", ShelfKind.Copy, BookClass.Translated, Ids(1, 3)).Item;
        var other = Shelf("a다른", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 3), "무검열").Item;
        var u = Shelf("u", ShelfKind.Waiting, BookClass.Uncensored, Ids(1, 3), "무검열").Item;
        var result = Shelf("u_neko", ShelfKind.Result, BookClass.UncensoredTranslated, Ids(1, 3), "무검열", sourceName: "u").Item;

        Assert.Equal("u", ArtistTargets.WorkName([Line(result, ArtistAction.ToDone), Line(t, ArtistAction.ToTraining), Line(other, ArtistAction.ToTraining), Line(u, ArtistAction.ToTraining)]));
        Assert.Equal("a다른", ArtistTargets.WorkName([Line(t, ArtistAction.ToDone), Line(other, ArtistAction.Wait), Line(u, ArtistAction.Wait)]));   // 결과가 없으면 첫 기다림
        Assert.Equal("u", ArtistTargets.WorkName([Line(result, ArtistAction.ToDone), Line(t, ArtistAction.ToDuplicate)]));   // 기다림도 없으면 남는 판의 완료 이름
    }

    [Fact]
    public void Unique_NumbersFromTwo()
    {
        Assert.Equal(@"C:\x", ArtistTargets.Unique(@"C:\x", _ => false));
        Assert.Equal(@"C:\x (2)", ArtistTargets.Unique(@"C:\x", p => p == @"C:\x"));
    }
}
