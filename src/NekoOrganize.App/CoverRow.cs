using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>표지 목록의 한 줄 (작품 폴더 하나 — 체크는 "이 줄을 고름"이고, 입힐지 걷을지는 아래 단추가 정함)</summary>
public sealed class CoverRow : ResultRow
{
    /// <summary>표지 계획의 줄</summary>
    public required CoverItem Item { get; init; }

    /// <summary>마지막에 한 일이 걷기인지 (결과·실패 글을 고름 — 정리를 시작할 때 적음)</summary>
    public bool Removing { get; set; }

    /// <summary>줄 틀(PlanRowStyle)이 보는 칸 — 이 목록은 묶음 금을 긋지 않음</summary>
    public bool FirstInGroup => false;

    protected override bool Checkable => Item.CanApply || Item.CanRemove;
    protected override string FailNote(string error) => Removing ? Loc.F($"걷지 못했다냥 — {error}") : Loc.F($"입히지 못했다냥 — {error}");
    /// <summary>아직 고를 수 있는 줄인지 (작업 중의 잠금은 안 봄 — "모두 고르기"가 셈)</summary>
    public bool Open => Checkable && !Moved;
    /// <summary>지금 입힐 대상인지</summary>
    public bool WillApply => Chosen && Item.CanApply;
    /// <summary>지금 걷을 대상인지</summary>
    public bool WillRemove => Chosen && Item.CanRemove;

    /// <summary>작가 폴더 이름 (목록을 작가로 묶음)</summary>
    public string ArtistName => System.IO.Path.GetFileName(Item.Artist) is { Length: > 0 } name ? name : Item.Artist;
    /// <summary>상태 칸의 글 (입혔음·걷었음·실패·확인 필요·찾았을 때의 상태)</summary>
    public string ActionText =>
        Moved ? (Removing ? Loc.T("걷었음") : Loc.T("입혔음")) : Failed ? Loc.T("실패") : Item.NeedsReview && !Checked ? Loc.T("확인 필요") : Describe.State(Item);
    /// <summary>작품 폴더의 이름</summary>
    public string Title => System.IO.Path.GetFileName(Item.Folder);
    /// <summary>쪽 수</summary>
    public int Pages => Item.Pages.Count;
    /// <summary>작품 폴더의 자리 (작가 폴더 기준)</summary>
    public string Place => System.IO.Path.GetRelativePath(Item.Artist, Item.Folder);
    /// <summary>작품 폴더 (진행 보고와 맞추는 열쇠)</summary>
    public string Path => Item.Folder;
    /// <summary>줄을 골랐을 때 보이는 까닭 (정리 결과가 있으면 그것, 정리한 줄의 옛 까닭은 안 보임)</summary>
    public string Status => Note ?? (Moved ? ActionText : Describe.Reason(Item));
}
