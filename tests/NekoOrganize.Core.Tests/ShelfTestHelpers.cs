using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests;

/// <summary>작가 폴더 계획 시험의 도우미 — 파일 없는 작품(ShelfItem)과 그 지문을 손으로 만듦(그림·폴더 없음).</summary>
internal static class ShelfTestHelpers
{
    /// <summary>작품 하나와 그 지문: 자리는 &lt;artist&gt;\&lt;origin&gt;\&lt;name&gt;, 쪽은 p{id}.jpg(1000바이트), 지문은 Picture(id).
    /// 결과(Result)의 원본은 &lt;artist&gt;\&lt;sourceOrigin&gt;\&lt;sourceName&gt; (sourceName이 없으면 원본 없음), 끝남은 state(기본 Finished).</summary>
    public static (ShelfItem Item, BookPrint Print) Shelf(string name, ShelfKind kind, BookClass cls, IEnumerable<int> ids, string origin = "번역", string artist = @"C:\lib\A",
        bool classKnown = true, bool neko = false, NekoState? state = null, string? sourceName = null, string sourceOrigin = "무검열")
    {
        var idList = ids.ToList();
        var root = Path.Combine(artist, origin);
        var book = new Book(Path.Combine(root, name), root, cls, null, null, [.. idList.Select(id => new BookPage($"p{id}.jpg", 1000, 0))]);
        var result = kind == ShelfKind.Result
            ? new NekoResult(book.Path, sourceName == null ? null : Path.Combine(artist, sourceOrigin, sourceName), state ?? NekoState.Finished)
            : null;
        var item = new ShelfItem(book, kind, origin, artist, classKnown, neko || kind == ShelfKind.Result, result);
        return (item, new BookPrint(book, [.. idList.Select(id => (PageHash?)HashTestHelpers.Picture(id))]));
    }

    /// <summary>first부터 count개의 그림 번호</summary>
    public static IEnumerable<int> Ids(int first, int count) => Enumerable.Range(first, count);

    /// <summary>완료 기록에 한 줄을 더함 (시험이 기록을 미리 깔 때 — 제품 코드는 DoneShelf.Update로 모아 씀)</summary>
    public static void AppendDone(string doneFolder, DoneEntry entry) => DoneShelf.Update(doneFolder, [], [entry]);

    /// <summary>완료 기록을 읽음 (깨졌으면 빈 것)</summary>
    public static IReadOnlyDictionary<string, DoneEntry> LoadDone(string doneFolder) => DoneShelf.Load(doneFolder, out _);
}
