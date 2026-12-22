using NekoOrganize.Core;
using NekoOrganize.Core.Library;

namespace NekoOrganize.App;

/// <summary>언어로 나누기 목록의 한 줄 (작품 하나가 읽은 언어에 따라 어디로 가는지)</summary>
public sealed class LangRow : ResultRow
{
    /// <summary>언어로 나누기 계획의 한 줄</summary>
    public required LanguageItem Item { get; init; }

    /// <summary>옮기는 줄인지 (체크 상자를 보임)</summary>
    public bool IsMove => Item.Moves;
    /// <summary>줄 틀(PlanRowStyle)이 보는 칸 — 이 목록은 묶음 금을 긋지 않음</summary>
    public bool FirstInGroup => false;

    protected override bool Checkable => IsMove;
    protected override string FailNote(string error) => Loc.F($"옮기지 못했다냥 — {error}");
    /// <summary>지금 옮길 대상인지</summary>
    public bool WillMove => Chosen;

    /// <summary>작가 폴더 이름 (목록을 작가로 묶음)</summary>
    public string ArtistName => System.IO.Path.GetFileName(Item.Artist) is { Length: > 0 } name ? name : Item.Artist;
    /// <summary>처리 칸의 글 (옮김·실패·갈 폴더·그대로·확인 필요)</summary>
    public string ActionText =>
        Moved ? Loc.T("옮김") : Failed ? Loc.T("실패") : IsMove && !Checked ? Loc.T("그대로 (직접 고름)") : Describe.Action(Item);
    /// <summary>읽은 언어 칸의 글 (확실하지 않으면 뒤에 ?)</summary>
    public string LanguageText => Describe.Language(Item.Verdict.Language) + (Item.Verdict.Sure || Item.Verdict.Language == NekoOrganize.Core.Engine.BookLanguage.Unknown ? "" : " ?");
    /// <summary>작품 폴더 이름</summary>
    public string Name => Item.Book.Name;
    /// <summary>작품 폴더의 전체 경로 (진행 보고와 맞추는 열쇠)</summary>
    public string Path => Item.Book.Path;
    /// <summary>작품이 든 폴더 (작가 폴더 기준)</summary>
    public string Place => System.IO.Path.GetRelativePath(Item.Artist, System.IO.Path.GetDirectoryName(Item.Book.Path) ?? Item.Book.Path);
    /// <summary>쪽 수</summary>
    public int Pages => Item.Book.Pages.Count;
    /// <summary>줄을 골랐을 때 보이는 까닭 (정리 결과가 있으면 그것)</summary>
    public string Status => Note ?? Describe.Reason(Item);
}
