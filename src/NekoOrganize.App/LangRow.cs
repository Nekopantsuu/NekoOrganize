using System.ComponentModel;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>언어로 나누기 목록의 한 줄 (작품 하나가 읽은 언어에 따라 어디로 가는지)</summary>
/// <remarks>글은 보여 줄 때마다 지음 (언어가 바뀌면 Refresh). 상태는 플래그로 듦 (글을 견주지 않음)</remarks>
public sealed class LangRow : INotifyPropertyChanged
{
    public required LanguageItem Item { get; init; }

    /// <summary>옮기는 줄인지 (체크 상자를 보임)</summary>
    public bool IsMove => Item.Moves;
    /// <summary>줄 틀(PlanRowStyle)이 보는 칸 — 이 목록은 묶음 금을 긋지 않음</summary>
    public bool FirstInGroup => false;

    private bool _checked;
    /// <summary>옮기는 줄에서: 옮길 것으로 골라 둠 (체크를 풀면 그대로 둠)</summary>
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Refresh(); CheckedChanged?.Invoke(); }
    }
    /// <summary>체크가 바뀌면 알림 (메인 창이 [언어 정리] 단추의 편수를 다시 셈)</summary>
    public Action? CheckedChanged { get; set; }

    /// <summary>옮겨졌는지</summary>
    public bool Moved { get; private set; }
    /// <summary>옮기다 실패했는지</summary>
    public bool Failed { get; private set; }
    /// <summary>실패한 까닭이나 알릴 것 (러너가 준 글)</summary>
    public string? Note { get; private set; }
    /// <summary>옮긴 자리. 안 옮겼으면 null</summary>
    public string? MovedTo { get; private set; }

    private bool _locked;
    /// <summary>작업이 도는 동안 체크를 못 바꾸게 잠금</summary>
    public bool Locked
    {
        get => _locked;
        set { if (_locked == value) return; _locked = value; Refresh(); }
    }

    /// <summary>체크를 바꿀 수 있는지</summary>
    public bool CanToggle => IsMove && !Moved && !Locked;
    /// <summary>지금 옮길 대상인지</summary>
    public bool WillMove => IsMove && Checked && !Moved;

    /// <summary>작가 폴더 이름 (목록을 작가로 묶음)</summary>
    public string ArtistName => System.IO.Path.GetFileName(Item.Artist) is { Length: > 0 } name ? name : Item.Artist;
    public string ActionText =>
        Moved ? Loc.T("옮김") : Failed ? Loc.T("실패") : IsMove && !Checked ? Loc.T("그대로 (직접 고름)") : Describe.Action(Item);
    public string LanguageText => Describe.Language(Item.Verdict.Language) + (Item.Verdict.Sure || Item.Verdict.Language == NekoOrganize.Core.Engine.BookLanguage.Unknown ? "" : " ?");
    public string Name => Item.Book.Name;
    public string Path => Item.Book.Path;
    /// <summary>작품이 든 폴더 (작가 폴더 기준)</summary>
    public string Place => System.IO.Path.GetRelativePath(Item.Artist, System.IO.Path.GetDirectoryName(Item.Book.Path) ?? Item.Book.Path);
    public int Pages => Item.Book.Pages.Count;
    public string Status => Note ?? Describe.Reason(Item);

    /// <summary>정리의 결과를 적음</summary>
    /// <param name="error">못 옮긴 까닭 (옮겼으면 null)</param>
    /// <param name="warning">옮겼지만 알릴 것</param>
    /// <param name="movedTo">옮긴 자리</param>
    public void SetResult(string? error, string? warning, string? movedTo)
    {
        Moved = error == null;
        Failed = error != null;
        MovedTo = error == null ? movedTo : null;
        Note = error != null ? Loc.F($"옮기지 못했다냥 — {error}") : warning;
        Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>모든 글을 다시 지음 (상태·언어가 바뀌었을 때)</summary>
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
