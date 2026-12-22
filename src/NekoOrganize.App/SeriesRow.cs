using System.ComponentModel;
using System.Windows.Media.Imaging;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>시리즈 목록의 한 줄 (시리즈 후보 하나 — 체크하면 그 권들을 한 폴더로 합침)</summary>
public sealed class SeriesRow : ResultRow
{
    /// <summary>시리즈 계획의 한 후보</summary>
    public required SeriesGroup Group { get; init; }

    /// <summary>체크할 수 있는 후보인지 (합치면 안 되는 후보는 체크 상자가 없음)</summary>
    public bool CanMerge => !Group.Blocked;
    /// <summary>줄 틀(PlanRowStyle)이 보는 칸 — 이 목록은 묶음 금을 긋지 않음</summary>
    public bool FirstInGroup => false;

    protected override bool Checkable => CanMerge;
    protected override string FailNote(string error) => Loc.F($"합치지 못했다냥 — {error}");
    /// <summary>지금 합칠 대상인지</summary>
    public bool WillMerge => Chosen;

    /// <summary>작가 폴더 이름 (목록을 작가로 묶음)</summary>
    public string ArtistName => System.IO.Path.GetFileName(Group.Artist) is { Length: > 0 } name ? name : Group.Artist;
    /// <summary>처리 칸의 글 (합침·실패·합칠 수 없음·합침 예정·확인 필요…)</summary>
    public string ActionText =>
        Moved ? Loc.T("합침") : Failed ? Loc.T("실패") : !CanMerge ? Loc.T("합칠 수 없음") : Checked ? Loc.T("합침 예정") : Group.NeedsReview ? Loc.T("확인 필요") : Loc.T("그대로 (직접 고름)");
    /// <summary>시리즈 제목 (합친 폴더의 이름)</summary>
    public string Title => Group.Title;
    /// <summary>권 수</summary>
    public int Volumes => Group.Volumes.Count;
    /// <summary>모든 권의 쪽 수</summary>
    public int Pages => Group.Pages;
    /// <summary>합친 폴더가 생길 자리 (작가 폴더 기준)</summary>
    public string Place => System.IO.Path.GetRelativePath(Group.Artist, Group.Target);
    /// <summary>합친 폴더가 생길 자리 (진행 보고와 맞추는 열쇠)</summary>
    public string Path => Group.Target;
    /// <summary>줄을 골랐을 때 보이는 까닭 (정리 결과가 있으면 그것)</summary>
    public string Status => Note ?? Describe.Reason(Group);
}

/// <summary>시리즈 목록의 풀기 줄 (합친 시리즈 하나 — 체크하면 기록대로 원래 권 폴더·원래 쪽 이름으로 되돌림)</summary>
public sealed class SeriesUndoRow : ResultRow
{
    /// <summary>시리즈 계획의 합친 시리즈 하나</summary>
    public required SeriesUndo Undo { get; init; }

    /// <summary>줄 틀(PlanRowStyle)이 보는 칸 — 이 목록은 묶음 금을 긋지 않음</summary>
    public bool FirstInGroup => false;

    protected override bool Checkable => !Undo.Blocked;
    protected override string FailNote(string error) => Loc.F($"풀지 못했다냥 — {error}");
    /// <summary>지금 풀 대상인지</summary>
    public bool WillUndo => Chosen;

    /// <summary>작가 폴더 이름 (목록을 작가로 묶음)</summary>
    public string ArtistName => System.IO.Path.GetFileName(Undo.Artist) is { Length: > 0 } name ? name : Undo.Artist;
    /// <summary>처리 칸의 글 (풀었음·실패·풀 수 없음·풀기 예정·그대로)</summary>
    public string ActionText =>
        Moved ? Loc.T("풀었음") : Failed ? Loc.T("실패") : Undo.Blocked ? Loc.T("풀 수 없음") : Checked ? Loc.T("풀기 예정") : Loc.T("그대로 (풀 수 있음)");
    /// <summary>합친 폴더의 이름</summary>
    public string Title => Undo.Title;
    /// <summary>되살릴 권 수</summary>
    public int Volumes => Undo.Volumes.Count;
    /// <summary>합친 쪽 수</summary>
    public int Pages => Undo.Pages;
    /// <summary>합친 폴더의 자리 (작가 폴더 기준)</summary>
    public string Place => System.IO.Path.GetRelativePath(Undo.Artist, Undo.Target);
    /// <summary>합친 폴더 (진행 보고와 맞추는 열쇠)</summary>
    public string Path => Undo.Target;
    /// <summary>줄을 골랐을 때 보이는 까닭 (정리 결과가 있으면 그것)</summary>
    public string Status => Note ?? Describe.Reason(Undo);
}

/// <summary>시리즈 미리보기의 한 권: 차례 이름표와 앞쪽 몇 장</summary>
public sealed class SeriesVolumeView : INotifyPropertyChanged
{
    /// <summary>"1권 · 40쪽 · 폴더 이름" 같은 이름표</summary>
    public required string Label { get; init; }
    /// <summary>권 폴더의 전체 경로 (이름표의 도움말)</summary>
    public required string Path { get; init; }

    private BitmapSource? _first, _second, _third;
    /// <summary>앞쪽 세 장의 작은 그림 (읽기 전에는 null)</summary>
    public BitmapSource? First { get => _first; set { _first = value; PropertyChanged?.Invoke(this, new(nameof(First))); } }
    public BitmapSource? Second { get => _second; set { _second = value; PropertyChanged?.Invoke(this, new(nameof(Second))); } }
    public BitmapSource? Third { get => _third; set { _third = value; PropertyChanged?.Invoke(this, new(nameof(Third))); } }

    public event PropertyChangedEventHandler? PropertyChanged;
}
