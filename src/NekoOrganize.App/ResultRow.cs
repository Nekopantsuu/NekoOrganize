using System.ComponentModel;

namespace NekoOrganize.App;

/// <summary>결과 목록 줄의 공통 꼴: 체크 · 작업 중 잠금 · 정리 결과 · 글 다시 짓기 (중복 묶음·언어·시리즈 목록이 같이 씀)</summary>
/// <remarks>글은 보여 줄 때마다 지음 (언어가 바뀌면 Refresh). 상태는 플래그로 듦 (글을 견주지 않음)</remarks>
public abstract class ResultRow : INotifyPropertyChanged
{
    /// <summary>체크해서 정리할 수 있는 줄인지 (아니면 체크 상자를 안 보임)</summary>
    protected abstract bool Checkable { get; }

    /// <summary>정리하지 못했을 때 줄에 보일 글</summary>
    /// <param name="error">러너가 준 까닭</param>
    protected abstract string FailNote(string error);

    private bool _checked;
    /// <summary>정리할 것으로 골라 둠 (체크를 풀면 그대로 둠)</summary>
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Refresh(); CheckedChanged?.Invoke(); }
    }
    /// <summary>체크가 바뀌면 알림 (메인 창이 정리 단추의 수를 다시 셈)</summary>
    public Action? CheckedChanged { get; set; }

    private bool _locked;
    /// <summary>작업이 도는 동안 체크를 못 바꾸게 잠금 (도는 중에 풀어도 이미 넘긴 줄은 정리됨)</summary>
    public bool Locked
    {
        get => _locked;
        set { if (_locked == value) return; _locked = value; Refresh(); }
    }

    /// <summary>정리됐는지 (줄 틀이 흐리게 보임)</summary>
    public bool Moved { get; private set; }
    /// <summary>정리하다 실패했는지</summary>
    public bool Failed { get; private set; }
    /// <summary>실패한 까닭이나 알릴 것 (러너가 준 글)</summary>
    public string? Note { get; private set; }
    /// <summary>옮긴 자리. 안 옮겼으면 null</summary>
    public string? MovedTo { get; private set; }

    /// <summary>체크를 바꿀 수 있는지 (정리할 수 있는 줄이고 아직 안 정리됐고 작업이 안 돌 때)</summary>
    public bool CanToggle => Checkable && !Moved && !Locked;
    /// <summary>체크 상자를 보일 줄인지 (정리할 수 있는 줄 — 목록 틀이 봄)</summary>
    public bool CanCheck => Checkable;
    /// <summary>지금 정리할 대상인지</summary>
    protected bool Chosen => Checkable && Checked && !Moved;

    /// <summary>정리의 결과를 적음</summary>
    /// <param name="error">못 정리한 까닭 (정리했으면 null)</param>
    /// <param name="warning">정리했지만 알릴 것</param>
    /// <param name="movedTo">옮긴 자리</param>
    public void SetResult(string? error, string? warning, string? movedTo = null)
    {
        Moved = error == null;
        Failed = error != null;
        MovedTo = error == null ? movedTo : null;
        Note = error != null ? FailNote(error) : warning;
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>모든 글을 다시 지음 (상태·언어가 바뀌었을 때)</summary>
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
