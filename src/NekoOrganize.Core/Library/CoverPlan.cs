// 완료 표지 아이콘(시험 중)의 판단: 모은 사실만 보고 폴더마다 표지 줄의 상태를 정함 (디스크를 안 봄)
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>표지 줄의 상태</summary>
public enum CoverState
{
    /// <summary>NekoManga 결과가 얽혀 손대지 않음</summary>
    Tied,
    /// <summary>표지 파일을 못 읽어 우리 것인지 모름 — 손대지 않음</summary>
    Unreadable,
    /// <summary>앱이 만들지 않은 desktop.ini가 있음 — 손대지 않음</summary>
    ForeignIni,
    /// <summary>앱이 만들지 않은 .cover.ico가 있음 — 손대지 않음</summary>
    ForeignIco,
    /// <summary>표지가 맞게 달려 있음</summary>
    Current,
    /// <summary>표지를 다시 입혀야 함</summary>
    Stale,
    /// <summary>표지를 달 자리가 아닌데 앱의 표지가 남아 있음 — 걷을 수만 있음</summary>
    Leftover,
    /// <summary>아직 표지가 없음</summary>
    New,
    /// <summary>완료 작품이지만 표지를 달 수 없음</summary>
    Blocked,
}

/// <summary>상태의 까닭</summary>
public enum CoverReason
{
    None,
    /// <summary>완료 폴더 자신</summary>
    DoneRoot,
    /// <summary>안에 다른 완료 작품이 있음</summary>
    NotLeaf,
    /// <summary>숨긴 폴더</summary>
    Hidden,
    /// <summary>쪽 말고 다른 것이 있음</summary>
    OtherContent,
    /// <summary>NekoManga 결과가 얽힘</summary>
    Tied,
    /// <summary>앱이 읽을 수 있는 꼴의 쪽이 없음</summary>
    NoReadablePage,
    /// <summary>desktop.ini의 경로가 너무 길어 탐색기가 못 읽음</summary>
    LongPath,
    /// <summary>완료 밖</summary>
    OutsideDone,
    /// <summary>쪽이 없음</summary>
    NoPages,
    /// <summary>표지로 쓴 쪽이나 그 앞의 쪽이 바뀜</summary>
    PageChanged,
    /// <summary>.cover.ico가 없음</summary>
    IconMissing,
    /// <summary>.cover.ico가 옛 것 (바꾸다 멈춤)</summary>
    IconOld,
    /// <summary>폴더의 시스템 속성이 없음</summary>
    SystemMissing,
    /// <summary>아이콘이 온라인 전용이라 읽지 않고 열쇠로만 봄 (상태가 Current일 때의 알림)</summary>
    IcoOffline,
}

/// <summary>폴더 하나에서 모은 사실</summary>
/// <param name="Path">폴더의 전체 경로</param>
/// <param name="Pages">바로 아래의 쪽 (자연 정렬)</param>
/// <param name="InDone">완료 안(또는 완료 자신)인지</param>
/// <param name="IsDoneRoot">완료 폴더 자신인지</param>
/// <param name="IsLeaf">안에 다른 완료 작품이 없는지</param>
/// <param name="Hidden">폴더에 숨김 속성이 있는지</param>
/// <param name="HasOther">쪽·사이드카·찌꺼기 말고 다른 것이 있는지</param>
/// <param name="Tied">NekoManga 결과가 얽혔는지</param>
/// <param name="Disk">표지 파일의 상태</param>
public sealed record CoverFolder(string Path, IReadOnlyList<BookPage> Pages, bool InDone, bool IsDoneRoot, bool IsLeaf,
    bool Hidden, bool HasOther, bool Tied, CoverDisk Disk);

/// <summary>작가 폴더 하나에서 모은 사실</summary>
/// <param name="Artist">작가 폴더</param>
/// <param name="Folders">완료 작품과 우리 표지가 달린 폴더들</param>
/// <param name="Removed">전에 걷은 기록</param>
/// <param name="RemovedReadable">걷은 기록을 다 읽었는지</param>
public sealed record CoverFacts(string Artist, IReadOnlyList<CoverFolder> Folders, IReadOnlyList<CoverRemoval> Removed, bool RemovedReadable);

/// <summary>표지 줄 하나</summary>
/// <param name="Artist">작가 폴더</param>
/// <param name="Folder">작품 폴더</param>
/// <param name="Pages">찾았을 때의 쪽</param>
/// <param name="State">상태</param>
/// <param name="Reason">까닭 (없으면 None)</param>
/// <param name="GuessPage">표지로 쓸 것으로 짐작한 쪽의 번호 (앱이 읽을 수 있는 꼴의 첫 쪽, 없으면 -1)</param>
/// <param name="Disk">찾았을 때의 표지 파일</param>
/// <param name="RemovedBefore">전에 걷은 작품인지 (기록을 못 읽었으면 걷은 것으로 봄)</param>
public sealed record CoverItem(string Artist, string Folder, IReadOnlyList<BookPage> Pages, CoverState State, CoverReason Reason,
    int GuessPage, CoverDisk Disk, bool RemovedBefore)
{
    /// <summary>표지를 입힐 수 있는 줄인지</summary>
    public bool CanApply => State is CoverState.New or CoverState.Stale;

    /// <summary>표지를 걷을 수 있는 줄인지</summary>
    public bool CanRemove => State is CoverState.Current or CoverState.Stale or CoverState.Leftover;

    /// <summary>체크를 풀어 두고 사용자가 고르게 할 줄인지 (전에 걷은 작품에 다시 입히려는 줄)</summary>
    public bool NeedsReview => State == CoverState.New && RemovedBefore;

    /// <summary>지금 달린 우리 아이콘의 경로 (없거나, 남의 것이거나, 온라인 전용이라 안 읽었으면 null — 미리보기가 열어 봄)</summary>
    public string? IconPath => Disk.IcoExists && FolderIcon.OwnsIco(Disk) ? Path.Combine(Folder, CoverIcon.FileName) : null;

    /// <summary>표지로 해 볼 쪽의 번호 (앱이 읽을 수 있는 꼴의 앞쪽부터 MaxTries장 — 입히기와 미리보기가 같이 씀)</summary>
    public IReadOnlyList<int> Candidates =>
        [.. Enumerable.Range(0, Pages.Count).Where(i => ImgIo.IsImageFile(Pages[i].Name)).Take(CoverIcon.MaxTries)];

    /// <summary>Candidates의 파일 경로 (CoverIcon.Make·Preview에 그대로 줌)</summary>
    public IReadOnlyList<string> CandidatePaths => [.. Candidates.Select(i => Path.Combine(Folder, Pages[i].Name))];
}

/// <summary>표지 찾기의 결과</summary>
/// <param name="Items">줄들</param>
/// <param name="Basis">이 계획을 만든 바탕 (BasisOf의 글). 모르면 빈 글</param>
public sealed record CoverPlan(IReadOnlyList<CoverItem> Items, string Basis = "")
{
    /// <summary>지금 설정으로 찾으면 쓸 바탕</summary>
    public static string BasisOf(AppSettings s) => BasisOf(ArtistLibrary.ParseRoots(s.ArtistRoots), s);

    /// <summary>결과를 정하는 설정들을 한 글로 (모음 폴더 · 판 폴더 이름)</summary>
    /// <param name="scanned">실제로 훑은 모음 폴더들</param>
    public static string BasisOf(IEnumerable<string> scanned, AppSettings s) =>
        "covers\n" + PlanBasis.Roots(scanned) + "\n#" + PlanBasis.ClassNames(s);   // loc:none

    /// <summary>이 계획이 지금 설정으로 만든 것인지 (아니면 다시 찾아야 함)</summary>
    public bool IsCurrentFor(AppSettings s) => Basis.Length > 0 && Basis == BasisOf(s);
}

/// <summary>모은 사실로 폴더마다 표지 줄을 정함 (순수 함수)</summary>
public static class CoverPlanner
{
    /// <summary>표지의 열쇠 — 표지 쪽과 그 앞의 쪽이 그대로인지 가림</summary>
    /// <param name="pages">작품의 쪽</param>
    /// <param name="c">표지로 쓴 쪽의 번호 (0부터)</param>
    /// <returns>그리는 판과 0~c 쪽의 이름·길이·시각을 해시한 16진 대문자 32자</returns>
    public static string KeyOf(IReadOnlyList<BookPage> pages, int c)
    {
        var text = "cover" + CoverIcon.RenderVersion.ToString(CultureInfo.InvariantCulture) + "|"   // loc:none
            + string.Join(";", pages.Take(c + 1).Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Name}:{p.Length}:{p.WriteTicks}")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
    }

    /// <summary>작가 하나의 표지 줄을 정함</summary>
    /// <returns>폴더마다 한 줄 (경로 순)</returns>
    public static IReadOnlyList<CoverItem> Plan(CoverFacts facts)
    {
        var removedFolders = facts.Removed.Select(r => r.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removedKeys = facts.Removed.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var items = new List<CoverItem>();
        foreach (var folder in facts.Folders.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            int guess = GuessOf(folder.Pages);
            bool removed = !facts.RemovedReadable || removedFolders.Contains(folder.Path)
                || (guess >= 0 && removedKeys.Contains(KeyOf(folder.Pages, guess)));   // 옮기거나 이름을 바꾼 작품도 알아봄
            var (state, reason) = StateOf(folder);
            items.Add(new CoverItem(facts.Artist, folder.Path, folder.Pages, state, reason, guess, folder.Disk, removed));
        }
        return items;
    }

    /// <summary>폴더 하나의 상태와 까닭 (먼저 걸린 것이 이김 — 모르거나 남의 것이면 손대지 않음)</summary>
    private static (CoverState State, CoverReason Reason) StateOf(CoverFolder f)
    {
        var disk = f.Disk;
        if (f.Tied) return (CoverState.Tied, CoverReason.Tied);
        if (!disk.IniReadable || (disk.Marker != null && !disk.IcoReadable)) return (CoverState.Unreadable, CoverReason.None);
        if (disk.IniExists && disk.Marker == null) return (CoverState.ForeignIni, CoverReason.None);
        // 온라인 전용은 안 읽어 해시가 없음 — 표식이 있으면 믿음 (바꾸기 바로 앞에서 증명함)
        if (disk.IcoExists && !FolderIcon.OwnsIco(disk) && !(disk.Marker != null && disk.IcoOffline)) return (CoverState.ForeignIco, CoverReason.None);

        var blocked = BlockerOf(f);
        if (disk.Marker is not { } marker) return blocked == CoverReason.None ? (CoverState.New, CoverReason.None) : (CoverState.Blocked, blocked);
        if (blocked != CoverReason.None) return (CoverState.Leftover, blocked);
        var stale = StaleOf(f, marker);
        if (stale != CoverReason.None) return (CoverState.Stale, stale);
        return (CoverState.Current, disk.IcoExists && disk.IcoOffline ? CoverReason.IcoOffline : CoverReason.None);
    }

    /// <summary>표지를 달 수 없는 까닭 (달 수 있으면 None)</summary>
    private static CoverReason BlockerOf(CoverFolder f)
    {
        if (!f.InDone) return CoverReason.OutsideDone;
        if (f.Pages.Count == 0) return CoverReason.NoPages;
        if (f.IsDoneRoot) return CoverReason.DoneRoot;
        if (!f.IsLeaf) return CoverReason.NotLeaf;
        if (f.Hidden) return CoverReason.Hidden;
        if (f.HasOther) return CoverReason.OtherContent;
        if (GuessOf(f.Pages) < 0) return CoverReason.NoReadablePage;
        if (f.Path.Length + 1 + DesktopIni.FileName.Length >= HoldFolder.MaxExplorerPath) return CoverReason.LongPath;
        return CoverReason.None;
    }

    /// <summary>우리 표지가 낡은 까닭 (맞으면 None)</summary>
    private static CoverReason StaleOf(CoverFolder f, CoverMarker marker)
    {
        int page = -1;
        for (int i = 0; i < f.Pages.Count && page < 0; i++)
            if (f.Pages[i].Name == marker.Page) page = i;
        if (page < 0 || KeyOf(f.Pages, page) != marker.Key) return CoverReason.PageChanged;
        if (!f.Disk.IcoExists) return CoverReason.IconMissing;
        if (!f.Disk.IcoOffline && f.Disk.IcoHash != marker.Ico) return CoverReason.IconOld;   // 우리 것인 줄은 이미 앎 → 옛 것(Was). 안 읽은 아이콘은 열쇠로만 정함
        return f.Disk.Folder.HasFlag(FileAttributes.System) ? CoverReason.None : CoverReason.SystemMissing;
    }

    /// <summary>앱이 읽을 수 있는 꼴의 첫 쪽 번호 (없으면 -1)</summary>
    private static int GuessOf(IReadOnlyList<BookPage> pages)
    {
        for (int i = 0; i < pages.Count; i++)
            if (ImgIo.IsImageFile(pages[i].Name)) return i;
        return -1;
    }
}
