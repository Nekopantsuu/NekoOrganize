// 시리즈 풀기(시험 중): 시리즈 합치기의 기록과 지금 디스크를 견줘, 합친 시리즈를 기록대로 원래 권 폴더·원래 쪽 이름으로 되돌릴 수 있는지 정함 (순수 — 파일은 받은 함수로만 봄)
using IoPath = System.IO.Path;

namespace NekoOrganize.Core.Library;

/// <summary>합친 시리즈를 풀지 않는 까닭</summary>
public enum SeriesUndoBlock
{
    /// <summary>풀 수 있음</summary>
    None,
    /// <summary>합친 폴더가 없음 (옮겨졌거나 이름이 바뀜)</summary>
    Gone,
    /// <summary>합친 폴더의 쪽이 기록과 다름</summary>
    Changed,
    /// <summary>합친 폴더에 쪽 말고 다른 것이 있음</summary>
    OtherContent,
    /// <summary>NekoManga 결과가 얽힘</summary>
    Tied,
    /// <summary>원래 권 자리에 무엇이 다시 생김</summary>
    Occupied,
    /// <summary>기록이 이상함 (쪽이 없음·이름이나 원래 자리가 겹침·원래 자리가 다른 폴더)</summary>
    Broken,
}

/// <summary>되살릴 권 하나</summary>
/// <param name="Path">원래 권 폴더</param>
/// <param name="Files">그 권으로 돌아갈 쪽들 (기록 차례)</param>
public sealed record SeriesUndoVolume(string Path, IReadOnlyList<SeriesFile> Files);

/// <summary>합친 시리즈 하나 (풀기 줄)</summary>
/// <param name="Artist">작가 폴더의 전체 경로</param>
/// <param name="Record">합친 기록</param>
/// <param name="Volumes">되살릴 권들 (기록에 처음 나온 차례)</param>
/// <param name="Block">풀지 않는 까닭 (없으면 None)</param>
public sealed record SeriesUndo(string Artist, SeriesRecord Record, IReadOnlyList<SeriesUndoVolume> Volumes, SeriesUndoBlock Block = SeriesUndoBlock.None)
{
    /// <summary>체크해도 풀지 않는 것인지</summary>
    public bool Blocked => Block != SeriesUndoBlock.None;

    /// <summary>합친 폴더</summary>
    public string Target => Record.Target;

    /// <summary>합친 폴더의 이름 (목록의 칸)</summary>
    public string Title => IoPath.GetFileName(Record.Target) is { Length: > 0 } name ? name : Record.Target;

    /// <summary>합친 쪽 수</summary>
    public int Pages => Record.Files.Count;
}

/// <summary>합친 기록과 지금 디스크를 견줘 풀 수 있는지 정함 (순수 — 파일은 받은 함수로만 봄)</summary>
public static class SeriesUndoPlanner
{
    /// <summary>작가 하나의 합친 기록마다 풀 수 있는지 봄</summary>
    /// <param name="artist">작가 폴더의 전체 경로</param>
    /// <param name="records">그 작가의 합친 기록 (같은 합친 폴더의 기록이 여럿이면 마지막 것만 봄)</param>
    /// <param name="books">지금 그 작가의 작품들 (Held = NekoManga 결과가 얽힘)</param>
    /// <param name="exists">그 경로에 폴더나 파일이 있는지</param>
    /// <param name="hasOther">그 폴더에 쪽 말고 다른 것이 있는지</param>
    /// <param name="occupied">그 권 자리에 찌꺼기 말고 무엇이 있는지 (파일이면 true)</param>
    /// <returns>합친 시리즈 (합친 폴더의 경로 순)</returns>
    public static IReadOnlyList<SeriesUndo> Plan(string artist, IReadOnlyList<SeriesRecord> records, IReadOnlyList<LanguageBook> books,
        Func<string, bool> exists, Func<string, bool> hasOther, Func<string, bool> occupied)
    {
        var byPath = new Dictionary<string, LanguageBook>(StringComparer.OrdinalIgnoreCase);
        foreach (var book in books) byPath.TryAdd(book.Book.Path, book);
        var undos = new List<SeriesUndo>();
        foreach (var record in records.GroupBy(r => r.Target, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()))
        {
            var volumes = VolumesOf(record);
            undos.Add(new SeriesUndo(artist, record, volumes, BlockOf(record, volumes, byPath, exists, hasOther, occupied)));
        }
        undos.Sort((a, b) => string.Compare(a.Target, b.Target, StringComparison.OrdinalIgnoreCase));
        return undos;
    }

    /// <summary>기록의 쪽을 원래 권 폴더로 묶음 (처음 나온 차례)</summary>
    public static IReadOnlyList<SeriesUndoVolume> VolumesOf(SeriesRecord record) =>
        [.. record.Files.GroupBy(f => IoPath.GetDirectoryName(f.From) ?? "", StringComparer.OrdinalIgnoreCase).Select(g => new SeriesUndoVolume(g.Key, [.. g]))];

    /// <summary>기록 하나를 풀지 않는 까닭 (먼저 걸린 것, 없으면 None)</summary>
    private static SeriesUndoBlock BlockOf(SeriesRecord record, IReadOnlyList<SeriesUndoVolume> volumes, Dictionary<string, LanguageBook> books,
        Func<string, bool> exists, Func<string, bool> hasOther, Func<string, bool> occupied)
    {
        if (IsBroken(record, volumes)) return SeriesUndoBlock.Broken;
        // 합친 폴더가 작품으로 안 보임: 폴더가 없으면 옮겨진 것, 있으면 쪽이 바뀐 것
        if (!books.TryGetValue(record.Target, out var merged)) return exists(record.Target) ? SeriesUndoBlock.Changed : SeriesUndoBlock.Gone;
        if (!SamePages(merged.Book, record)) return SeriesUndoBlock.Changed;
        if (merged.Held) return SeriesUndoBlock.Tied;
        if (hasOther(record.Target)) return SeriesUndoBlock.OtherContent;
        if (volumes.Any(v => occupied(v.Path))) return SeriesUndoBlock.Occupied;
        return SeriesUndoBlock.None;
    }

    /// <summary>기록이 이상한지: 쪽이 없음 · 이름에 폴더 글자 · 이름이나 원래 자리가 겹침 · 원래 권 폴더가 합친 폴더 자신이거나 그 옆이 아님</summary>
    /// <remarks>원래 권 폴더가 합친 폴더와 같은 폴더 안이면 같은 볼륨이라 옮기기가 이름 바꾸기로 끝남 (합치기가 늘 그렇게 만듦)</remarks>
    private static bool IsBroken(SeriesRecord record, IReadOnlyList<SeriesUndoVolume> volumes)
    {
        if (record.Files.Count == 0 || IoPath.GetDirectoryName(record.Target) is not { } parent) return true;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var froms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in record.Files)
            if (file.Name.Length == 0 || IoPath.GetFileName(file.Name) != file.Name || IoPath.GetFileName(file.From).Length == 0 || !names.Add(file.Name) || !froms.Add(file.From))
                return true;
        return volumes.Any(v => string.Equals(v.Path, record.Target, StringComparison.OrdinalIgnoreCase)
                                || !string.Equals(IoPath.GetDirectoryName(v.Path), parent, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>합친 폴더의 쪽 이름이 기록과 정확히 같은지 (대소문자 무시 — 정리 직전 다시 볼 때도 씀)</summary>
    internal static bool SamePages(Book merged, SeriesRecord record) =>
        merged.Pages.Count == record.Files.Count
        && merged.Pages.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(record.Files.Select(f => f.Name));
}
