using System.ComponentModel;
using System.Windows.Media.Imaging;
using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>결과 목록의 한 줄 (작품 하나를 남길지 치울지)</summary>
public sealed class PlanRow : ResultRow
{
    /// <summary>계획의 한 줄 (작가 폴더 방식이면 Artist의 AsPlanItem)</summary>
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

    protected override bool Checkable => IsRemove;
    protected override string FailNote(string error) => Loc.F($"옮기지 못했다냥 — {error}");
    /// <summary>지금 치울 대상인지</summary>
    public bool WillRemove => Chosen;

    /// <summary>묶음 칸의 글 (묶음의 첫 줄에만 번호)</summary>
    public string GroupText => FirstInGroup ? Group.ToString() : "";
    /// <summary>처리 칸의 글 (옮김·실패·남김·치움·확인 필요…)</summary>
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
    /// <summary>작품 폴더 이름</summary>
    public string Name => Item.Book.Name;
    /// <summary>작품 폴더의 전체 경로 (진행 보고와 맞추는 열쇠)</summary>
    public string Path => Item.Book.Path;
    /// <summary>쪽 수</summary>
    public int Pages => Item.Book.Pages.Count;
    /// <summary>같은 쪽 칸의 글 (근거 작품과 맞은 쪽 수/이 작품의 쪽 수)</summary>
    public string MatchText => Item.Keeper != null && Item.Match != null ? $"{Item.Match.Matched}/{Pages}" : "";
    /// <summary>용량 칸의 글</summary>
    public string SizeText => Describe.Bytes(Item.Book.Bytes);
    /// <summary>줄을 골랐을 때 보이는 까닭 (정리 결과가 있으면 그것)</summary>
    public string Status => Note ?? (Artist != null ? Describe.Reason(Artist) : Describe.Reason(Item));
}

/// <summary>건너뛴 작품·문제 목록의 한 줄</summary>
public sealed class SkipRow
{
    /// <summary>건너뛴 작품이나 문제가 난 폴더의 전체 경로</summary>
    public required string Path { get; init; }
    /// <summary>판정하지 않은 까닭을 짓는 함수 (언어가 바뀌면 다시 부름)</summary>
    public required Func<string> Why { get; init; }
    /// <summary>폴더 이름 (드라이브 자체면 경로 그대로)</summary>
    public string Name => System.IO.Path.GetFileName(Path) is { Length: > 0 } name ? name : Path;
    /// <summary>목록에 보일 자리 (전체 경로 — 그 열이 남는 너비를 채움)</summary>
    public string Place => Path;
    /// <summary>까닭 칸의 글</summary>
    public string Reason => Why();
}

/// <summary>미리보기의 한 줄: 치울 작품의 쪽과 남길 작품의 짝이 된 쪽</summary>
public sealed class PreviewPair : INotifyPropertyChanged
{
    /// <summary>왼쪽(고른 작품) 쪽의 이름표</summary>
    public required string LeftLabel { get; init; }
    /// <summary>오른쪽(견준 작품) 쪽의 이름표 (없으면 빈 글)</summary>
    public string RightLabel { get; init; } = "";
    /// <summary>오른쪽(견준 작품의 쪽)이 있는지 (없으면 오른쪽 칸을 숨김)</summary>
    public bool HasRight => RightLabel.Length > 0;

    private BitmapSource? _left, _right;
    /// <summary>왼쪽 쪽의 작은 그림 (읽기 전에는 null)</summary>
    public BitmapSource? Left { get => _left; set { _left = value; PropertyChanged?.Invoke(this, new(nameof(Left))); } }
    /// <summary>오른쪽 쪽의 작은 그림 (읽기 전에는 null)</summary>
    public BitmapSource? Right { get => _right; set { _right = value; PropertyChanged?.Invoke(this, new(nameof(Right))); } }

    public event PropertyChangedEventHandler? PropertyChanged;
}
