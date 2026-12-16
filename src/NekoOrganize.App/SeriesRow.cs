using System.ComponentModel;
using System.Windows.Media.Imaging;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>시리즈 목록의 한 줄 (시리즈 후보 하나 — 체크하면 그 권들을 한 폴더로 합침)</summary>
/// <remarks>글은 보여 줄 때마다 지음 (언어가 바뀌면 Refresh). 상태는 플래그로 듦</remarks>
public sealed class SeriesRow : INotifyPropertyChanged
{
    public required SeriesGroup Group { get; init; }

    /// <summary>체크할 수 있는 후보인지 (합치면 안 되는 후보는 체크 상자가 없음)</summary>
    public bool CanMerge => !Group.Blocked;
    /// <summary>줄 틀(PlanRowStyle)이 보는 칸 — 이 목록은 묶음 금을 긋지 않음</summary>
    public bool FirstInGroup => false;

    private bool _checked;
    /// <summary>합칠 것으로 골라 둠</summary>
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Refresh(); CheckedChanged?.Invoke(); }
    }
    /// <summary>체크가 바뀌면 알림 (메인 창이 [시리즈 정리] 단추의 수를 다시 셈)</summary>
    public Action? CheckedChanged { get; set; }

    /// <summary>합쳐졌는지 (줄 틀이 흐리게 보임)</summary>
    public bool Moved { get; private set; }
    /// <summary>합치다 실패했는지</summary>
    public bool Failed { get; private set; }
    /// <summary>실패한 까닭이나 알릴 것 (러너가 준 글)</summary>
    public string? Note { get; private set; }

    private bool _locked;
    /// <summary>작업이 도는 동안 체크를 못 바꾸게 잠금</summary>
    public bool Locked
    {
        get => _locked;
        set { if (_locked == value) return; _locked = value; Refresh(); }
    }

    public bool CanToggle => CanMerge && !Moved && !Locked;
    /// <summary>지금 합칠 대상인지</summary>
    public bool WillMerge => CanMerge && Checked && !Moved;

    /// <summary>작가 폴더 이름 (목록을 작가로 묶음)</summary>
    public string ArtistName => System.IO.Path.GetFileName(Group.Artist) is { Length: > 0 } name ? name : Group.Artist;
    public string ActionText =>
        Moved ? Loc.T("합침") : Failed ? Loc.T("실패") : !CanMerge ? Loc.T("합칠 수 없음") : Checked ? Loc.T("합침 예정") : Group.NeedsReview ? Loc.T("확인 필요") : Loc.T("그대로 (직접 고름)");
    public string Title => Group.Title;
    public int Volumes => Group.Volumes.Count;
    public int Pages => Group.Pages;
    /// <summary>합친 폴더가 생길 자리 (작가 폴더 기준)</summary>
    public string Place => System.IO.Path.GetRelativePath(Group.Artist, Group.Target);
    public string Path => Group.Target;
    public string Status => Note ?? Describe.Reason(Group);

    /// <summary>정리의 결과를 적음</summary>
    public void SetResult(string? error, string? warning)
    {
        Moved = error == null;
        Failed = error != null;
        Note = error != null ? Loc.F($"합치지 못했다냥 — {error}") : warning;
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>모든 글을 다시 지음 (상태·언어가 바뀌었을 때)</summary>
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

/// <summary>시리즈 미리보기의 한 권: 차례 이름표와 앞쪽 몇 장</summary>
public sealed class SeriesVolumeView : INotifyPropertyChanged
{
    /// <summary>"1권 · 40쪽 · 폴더 이름" 같은 이름표</summary>
    public required string Label { get; init; }
    public required string Path { get; init; }

    private BitmapSource? _first, _second, _third;
    public BitmapSource? First { get => _first; set { _first = value; PropertyChanged?.Invoke(this, new(nameof(First))); } }
    public BitmapSource? Second { get => _second; set { _second = value; PropertyChanged?.Invoke(this, new(nameof(Second))); } }
    public BitmapSource? Third { get => _third; set { _third = value; PropertyChanged?.Invoke(this, new(nameof(Third))); } }

    public event PropertyChangedEventHandler? PropertyChanged;
}
