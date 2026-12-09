using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>PreviewPicker — 미리보기에 보일 쪽을 고른다. 창은 고른 쪽의 그림만 읽어 보인다.
/// 치울 작품에만 있는 쪽(남길 작품에 없는 쪽)이 미리보기에 안 나오면 사용자는 무엇을 잃는지 모른 채 치운다.</summary>
public class PreviewPickerTests
{
    private static Book Book(string name, int pages) =>
        new($@"D:\만화\{name}", @"D:\만화", BookClass.Raw, null, null, [.. Enumerable.Range(1, pages).Select(i => new BookPage($"{i:000}.jpg", 1000, 0))]);

    private static PlanItem Item(int pages, params (int X, int Y)[] pairs) =>
        new(Book("치울 판", pages), PlanAction.Remove, Book("남길 판", 40), new PairMatch(pairs.Length, pairs.Length, pairs.Length, 0.03, 0.5, pairs));

    [Fact]
    public void BookWithNothingToCompare_ShowsItsFirstPages()
    {
        var first = new PlanItem(Book("가장 좋은 판", 20), PlanAction.Keep, null, null);

        Assert.Equal([(0, -1), (1, -1), (2, -1)], PreviewPicker.Pick(first, 3));
        Assert.Equal([(0, -1), (1, -1)], PreviewPicker.Pick(new PlanItem(Book("두 쪽", 2), PlanAction.Keep, null, null), 6));
    }

    [Fact]
    public void PairedPages_AreSpreadOverTheBook_FirstAndLastIncluded()
    {
        var item = Item(10, [.. Enumerable.Range(0, 10).Select(i => (i, i + 5))]);

        Assert.Equal([(0, 5), (3, 8), (6, 11), (9, 14)], PreviewPicker.Pick(item, 4));
        Assert.Equal([(0, 5)], PreviewPicker.Pick(item, 1));
        Assert.Equal(10, PreviewPicker.Pick(item, 30).Count);   // 있는 만큼만
    }

    [Fact]
    public void PagesOnlyInThisBook_AreShownToo_UpToHalfOfTheSpots()
    {
        // 12쪽 가운데 0·1·10·11쪽은 남길 작품에 없다: 여섯 칸 가운데 세 칸까지 그 쪽들을 보이고(짝 없음 = -1), 나머지는 짝이 된 쪽. 쪽 차례대로 늘어놓는다
        var item = Item(12, [.. Enumerable.Range(2, 8).Select(i => (i, i - 2))]);

        var picked = PreviewPicker.Pick(item, 6);

        Assert.Equal([(0, -1), (1, -1), (2, 0), (5, 3), (9, 7), (11, -1)], picked);
    }

    [Fact]
    public void OnlyOnePageIsMissing_ItIsStillShown()
    {
        var item = Item(5, (0, 0), (1, 1), (2, 2), (4, 3));

        Assert.Contains((3, -1), PreviewPicker.Pick(item, 4));
    }
}
