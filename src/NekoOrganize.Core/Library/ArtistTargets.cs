// 작가 폴더 방식의 자리: 작품이 옮겨 갈 완료·중복·학습 안의 경로를 지음 (파일은 안 건드림)
using IoPath = System.IO.Path;

namespace NekoOrganize.Core.Library;

/// <summary>작품이 옮겨 갈 자리를 지음</summary>
internal static class ArtistTargets
{
    /// <summary>학습 작품 폴더 안 무검열 쪽 폴더 이름</summary>
    internal const string UncensoredSide = "무검열";   // loc:none
    /// <summary>학습 작품 폴더 안 검열 쪽 폴더 이름</summary>
    internal const string CensoredSide = "검열";   // loc:none

    /// <summary>겹치지 않는 자리</summary>
    /// <returns>path가 없으면 그대로, 있으면 "path (2)", "path (3)" …</returns>
    internal static string Unique(string path, Func<string, bool> exists)
    {
        if (!exists(path)) return path;
        for (int n = 2; ; n++)
            if (!exists($"{path} ({n})")) return $"{path} ({n})";
    }

    /// <summary>완료 폴더 안에서 쓸 작품 이름</summary>
    /// <returns>결과면 원본 작품의 이름(없으면 결과 이름에서 _neko 뗀 것), 그 밖은 작품 폴더 이름</returns>
    internal static string DoneName(ShelfItem item) => item.Kind == ShelfKind.Result && item.Result != null ? item.Result.SourceName : item.Book.Name;

    /// <summary>완료로 갈 자리: &lt;작가&gt;\완료\&lt;완료 이름&gt; (이미 있으면 옮길 때 실패 — 덮지 않음)</summary>
    internal static string DoneTarget(ShelfItem item) => IoPath.Combine(item.Artist, ArtistNames.DoneFolder, DoneName(item));

    /// <summary>중복으로 갈 자리: &lt;작가&gt;\중복\&lt;판 폴더 이름&gt;\&lt;판 폴더 아래 상대 경로&gt; (겹치면 번호를 붙임)</summary>
    internal static string DuplicateTarget(ShelfItem item, Func<string, bool> exists) =>
        Unique(IoPath.Combine(item.Artist, ArtistNames.DuplicateFolder, item.Origin, item.Book.RelativePath), exists);

    /// <summary>묶음의 학습 작품 이름</summary>
    /// <returns>결과의 원본인 기다림 판의 이름 → 없으면 첫 기다림 판 → 없으면 남는 판(완료로·그대로) 첫 줄의 완료 이름</returns>
    internal static string WorkName(IReadOnlyList<ArtistPlanItem> group)
    {
        var sources = group.Where(i => i.Item.Result?.SourcePath != null).Select(i => i.Item.Result!.SourcePath!).ToList();
        var waiting = group.Where(i => i.Item.Kind == ShelfKind.Waiting).ToList();
        var source = waiting.FirstOrDefault(w => sources.Contains(w.Item.Book.Path, StringComparer.OrdinalIgnoreCase)) ?? waiting.FirstOrDefault();
        if (source != null) return source.Item.Book.Name;
        return DoneName(group.First(i => i.Action is ArtistAction.ToDone or ArtistAction.StayDone).Item);
    }

    /// <summary>학습 작품 폴더: &lt;작가&gt;\학습\&lt;작품 이름&gt; (있으면 그대로 — 지난 실행의 같은 작품 폴더에 더함)</summary>
    internal static string TrainingWork(string artist, string workName) => IoPath.Combine(artist, ArtistNames.TrainingFolder, workName);

    /// <summary>묶음의 학습 작품 폴더 — &lt;작가&gt;\학습\&lt;작품 이름&gt;, 그 폴더가 다른 작품 것이면 " (2)", " (3)" …</summary>
    /// <param name="ids">이 묶음 판들의 경로</param>
    /// <param name="idsIn">폴더의 기록에 적힌 판 경로들 (기록이 없거나 깨졌으면 null)</param>
    /// <param name="exists">폴더가 있는지</param>
    /// <returns>없는 폴더, 또는 지난 실행의 같은 작품 폴더 (기록에 이 묶음의 판이 하나라도 있음)</returns>
    /// <remarks>기록 없이 있는 폴더는 누구 것인지 몰라 안 씀 (다른 작품과 섞이지 않게)</remarks>
    internal static string TrainingWorkFor(string artist, string workName, IReadOnlyCollection<string> ids, Func<string, IReadOnlyCollection<string>?> idsIn, Func<string, bool> exists)
    {
        var path = TrainingWork(artist, workName);
        for (int n = 2; exists(path); n++)
        {
            if (idsIn(path) is { } known && known.Any(k => ids.Contains(k, StringComparer.OrdinalIgnoreCase))) return path;   // 지난 실행의 같은 작품
            path = $"{TrainingWork(artist, workName)} ({n})";
        }
        return path;
    }

    /// <summary>학습으로 갈 자리 (제목은 작품 폴더 이름에 한 번만)</summary>
    /// <returns>기다림 판이면 &lt;work&gt;\무검열, 검열판이면 &lt;work&gt;\검열\&lt;판 폴더 이름&gt; (겹치면 번호를 붙임)</returns>
    internal static string TrainingTarget(string work, ShelfItem item, Func<string, bool> exists) =>
        Unique(item.Kind == ShelfKind.Waiting ? IoPath.Combine(work, UncensoredSide) : IoPath.Combine(work, CensoredSide, item.Origin), exists);
}
