using System.ComponentModel;
using System.Windows.Media.Imaging;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>결과 목록의 한 줄 (작품 하나를 남길지 치울지)</summary>
/// <remarks>글은 보여 줄 때마다 지음 (언어가 바뀌면 Refresh). 상태는 플래그로 듦 (글을 견주지 않음)</remarks>
public sealed class PlanRow : INotifyPropertyChanged
{
    public required PlanItem Item { get; init; }
    /// <summary>묶음 번호 (1부터)</summary>
    public required int Group { get; init; }
    /// <summary>묶음의 첫 줄인지 (묶음 번호를 보이고 위에 금을 그음)</summary>
    public bool FirstInGroup { get; init; }
    /// <summary>작가 폴더 방식에서 줄의 작가 (목록을 작가로 묶음, 기존 방식은 null)</summary>
    public string? ArtistName { get; init; }

    /// <summary>작가 폴더 방식의 줄 (있으면 Item은 이 줄의 AsPlanItem — 미리보기·크기에 씀)</summary>
    public ArtistPlanItem? Artist { get; init; }

    /// <summary>체크해서 옮길 수 있는 줄인지 (기존 방식은 치움 줄, 작가 폴더 방식은 완료·중복·학습으로 옮기는 줄)</summary>
    public bool IsRemove => Artist?.Moves ?? Item.Action == PlanAction.Remove;

    private bool _checked;
    /// <summary>치움 줄에서: 치울 것으로 골라 둠 (체크를 풀면 남김)</summary>
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Refresh(); CheckedChanged?.Invoke(); }
    }
    /// <summary>체크가 바뀌면 알림 (메인 창이 [중복 정리] 단추의 편수를 다시 셈)</summary>
    public Action? CheckedChanged { get; set; }

    /// <summary>보관 폴더로 옮겨졌는지</summary>
    public bool Moved { get; private set; }
    /// <summary>옮기다 실패했는지</summary>
    public bool Failed { get; private set; }
    /// <summary>실패한 까닭이나 알릴 것 (러너가 준 글)</summary>
    public string? Note { get; private set; }

    private bool _locked;
    /// <summary>작업이 도는 동안 체크를 못 바꾸게 잠금 (도는 중에 풀어도 이미 넘긴 줄은 옮겨짐)</summary>
    public bool Locked
    {
        get => _locked;
        set { if (_locked == value) return; _locked = value; Refresh(); }
    }
    /// <summary>옮긴 자리 (보관 폴더 안). 안 옮겼으면 null</summary>
    public string? MovedTo { get; private set; }

    /// <summary>체크를 바꿀 수 있는지 (치움 줄이고 아직 안 옮겨졌고 작업이 안 돌 때)</summary>
    public bool CanToggle => IsRemove && !Moved && !Locked;
    /// <summary>지금 치울 대상인지</summary>
    public bool WillRemove => IsRemove && Checked && !Moved;

    public string GroupText => FirstInGroup ? Group.ToString() : "";
    public string ActionText =>
        Moved ? Loc.T("옮김") : Failed ? Loc.T("실패")
        : Artist != null ? (!IsRemove || Checked ? Describe.Action(Artist.Action) : Artist.NeedsReview ? Loc.T("확인 필요") : Loc.T("그대로 (직접 고름)"))
        : !IsRemove ? Loc.T("남김") : Checked ? Loc.T("치움")
        : Item.NeedsReview ? Loc.T("확인 필요") : Loc.T("남김 (직접 고름)");
    /// <summary>분류 이름 (NekoManga 결과·이름 낱말 때문에 올라간 분류는 표시를 붙임 — 까닭은 도움말에)</summary>
    public string ClassText =>
        (Artist?.Item.Kind == ShelfKind.Result ? "🐱 " : Item.Book.UncensoredTag != null || Item.Book.TranslatedTag != null ? "🏷 " : "") + BookClasses.Name(Item.Book.Class);
    /// <summary>분류 칸의 도움말: 분류의 전체 이름과 그 분류가 된 까닭</summary>
    public string ClassTip => BookClasses.Name(Item.Book.Class) + "\n"
        + (Artist?.Item.Kind == ShelfKind.Result ? Loc.T("NekoManga 번역 결과다냥 (무검열인지는 원본을 따른다냥)") : Describe.ClassReason(Item.Book));
    public string Name => Item.Book.Name;
    public string Path => Item.Book.Path;
    public int Pages => Item.Book.Pages.Count;
    public string MatchText => Item.Keeper != null && Item.Match != null ? $"{Item.Match.Matched}/{Pages}" : "";
    public string SizeText => Describe.Bytes(Item.Book.Bytes);
    public string Status => Note ?? (Artist != null ? Describe.Reason(Artist) : Describe.Reason(Item));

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

/// <summary>건너뛴 작품·문제 목록의 한 줄</summary>
public sealed class SkipRow
{
    public required string Path { get; init; }
    /// <summary>판정하지 않은 까닭을 짓는 함수 (언어가 바뀌면 다시 부름)</summary>
    public required Func<string> Why { get; init; }
    public string Name => System.IO.Path.GetFileName(Path) is { Length: > 0 } name ? name : Path;
    /// <summary>목록에 보일 자리 (긴 경로는 끝쪽 조각만, 전체는 도움말로)</summary>
    public string Place => Describe.ShortPath(Path, 56);
    public string Reason => Why();
}

/// <summary>미리보기의 한 줄: 치울 작품의 쪽과 남길 작품의 짝이 된 쪽</summary>
public sealed class PreviewPair : INotifyPropertyChanged
{
    public required string LeftLabel { get; init; }
    public string RightLabel { get; init; } = "";
    /// <summary>오른쪽(견준 작품의 쪽)이 있는지 (없으면 오른쪽 칸을 숨김)</summary>
    public bool HasRight => RightLabel.Length > 0;

    private BitmapSource? _left, _right;
    public BitmapSource? Left { get => _left; set { _left = value; PropertyChanged?.Invoke(this, new(nameof(Left))); } }
    public BitmapSource? Right { get => _right; set { _right = value; PropertyChanged?.Invoke(this, new(nameof(Right))); } }

    public event PropertyChangedEventHandler? PropertyChanged;
}
