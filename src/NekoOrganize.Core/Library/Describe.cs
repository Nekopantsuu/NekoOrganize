using System.Globalization;
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>화면에 보일 설명 글을 지음 (용량, 분류의 근거, 남김·치움의 까닭, 찾기 요약). 지금 화면 언어로</summary>
/// <remarks>창은 이 글을 그대로 보여 줌. 보여 줄 때마다 불러야 언어가 바뀐 뒤에도 맞음</remarks>
public static class Describe
{
    /// <summary>바이트 수를 읽기 좋은 글로 (소수점은 지역 설정과 무관하게 점)</summary>
    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.0} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024 * 1024):0.00} GB"),
    };

    /// <summary>긴 경로를 뿌리와 끝쪽 조각만 남겨 줄임 (가운데는 …)</summary>
    /// <param name="path">폴더 경로</param>
    /// <param name="max">넘지 않으려는 글자 수 (마지막 조각은 넘어도 늘 남김)</param>
    /// <returns>줄인 경로. 짧거나 줄여도 짧아지지 않으면 그대로</returns>
    public static string ShortPath(string path, int max = 34)
    {
        if (path.Length <= max) return path;
        var root = Path.GetPathRoot(path) ?? "";
        if (root.Length > 0 && !root.EndsWith('\\')) root += '\\';
        var segments = path.Length > root.Length ? path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries) : [];
        if (segments.Length < 2) return path;   // 줄일 조각이 없음
        string head = root + "…\\", tail = segments[^1];
        for (int i = segments.Length - 2; i >= 0; i--)
        {
            var longer = segments[i] + '\\' + tail;
            if (head.Length + longer.Length > max) break;
            tail = longer;
        }
        var shortened = head + tail;
        return shortened.Length < path.Length ? shortened : path;
    }

    /// <summary>작품의 분류가 어디서 왔는지 (폴더 지정인지, 이름의 어느 낱말 때문인지)</summary>
    public static string ClassReason(Book book)
    {
        if (book.UncensoredTag == null && book.TranslatedTag == null) return Loc.T("폴더에 지정한 분류다냥");
        // 이름 낱말이 켠 성질을 빼면 폴더에 지정한 분류
        var folderClass = BookClasses.Of(BookClasses.IsUncensored(book.Class) && book.UncensoredTag == null,
                                         BookClasses.IsTranslated(book.Class) && book.TranslatedTag == null);
        var words = string.Join("·", new[] { book.UncensoredTag, book.TranslatedTag }.Where(w => w != null).Select(w => $"'{w}'"));
        return Loc.F($"폴더 분류는 {BookClasses.Name(folderClass)}인데, 이름에 {words} 낱말이 있어 {BookClasses.Name(book.Class)}로 봤다냥");
    }

    /// <summary>계획의 한 줄이 왜 남김/치움인지</summary>
    public static string Reason(PlanItem item)
    {
        int pages = item.Book.Pages.Count;
        if (item.Keeper == null || item.Match == null) return Loc.T("이 묶음에서 가장 우선인 작품이다냥");
        string keeper = item.Keeper.Name;
        if (item.Action == PlanAction.Remove)
            return item.OnlyHere == 0
                ? Loc.F($"쪽 {pages}장이 전부 '{keeper}'에 있다냥")
                : Loc.F($"쪽 {pages}장 가운데 {item.Match.Matched}장이 '{keeper}'에 있다냥 · 이 작품에만 있는 {item.OnlyHere}장도 같이 옮겨진다냥");
        // 남김: 쪽이 모자라서인지, 쪽은 다 짝이 됐는데 증거·대비가 모자라서인지
        return item.OnlyHere == 0
            ? Loc.F($"쪽은 '{keeper}'의 것과 다 짝이 되지만 같은 작품이라는 증거가 모자라 남긴다냥")
            : Loc.F($"쪽 {pages}장 가운데 {item.Match.Matched}장만 '{keeper}'에 있어서 남긴다냥");
    }

    /// <summary>작품을 판정하지 않은 까닭</summary>
    public static string Skip(SkipReason reason) => reason switch
    {
        SkipReason.UnreadablePages => Loc.T("읽지 못한 쪽이 있어 판정하지 않았다냥 (깨진 그림이거나 AVIF·HEIC·JXL)"),
        _ => Loc.F($"그림 쪽이 {BookMatcher.MinEvidencePages}장보다 적어 판정하지 않았다냥"),
    };

    /// <summary>훑다가 생긴 문제의 글 (작가 폴더 짐작이 있으면 덧붙임)</summary>
    public static string Problem(ScanProblem problem) => problem.Guess is { } guess
        ? problem.Message + Loc.F($" — [{guess.Name}] 작품이라 '{System.IO.Path.GetFileName(guess.Folder)}' 작가 폴더에 넣으면 되겠다냥")
        : problem.Message;

    /// <summary>찾기 결과의 한 줄 요약</summary>
    public static string Summary(DedupePlan plan)
    {
        var removals = plan.Removals.ToList();
        var found = plan.Groups.Count == 0 ? Loc.F($"작품 {plan.BookCount}편을 봤는데 겹치는 작품이 없다냥 ♪")
            : removals.Count == 0 ? Loc.F($"작품 {plan.BookCount}편 가운데 묶음 {plan.Groups.Count}개 · 치울 작품은 없다냥")
            : Loc.F($"작품 {plan.BookCount}편 가운데 묶음 {plan.Groups.Count}개 · 치울 작품 {removals.Count}편 ({Bytes(removals.Sum(r => r.Book.Bytes))})");
        int review = removals.Count(r => r.NeedsReview);
        if (review > 0) found += Loc.F($" · 그 가운데 {review}편은 이 작품에만 있는 쪽이 많아 체크를 풀어 두었다냥");
        return plan.Skipped.Count > 0 ? found + Loc.F($" · 건너뛴 작품 {plan.Skipped.Count}편") : found;
    }

    /// <summary>작가 폴더 방식의 할 일 이름 (목록의 칸)</summary>
    public static string Action(ArtistAction action) => action switch
    {
        ArtistAction.ToDone => Loc.T("완료로"),
        ArtistAction.StayDone => Loc.T("그대로"),
        ArtistAction.ToDuplicate => Loc.T("중복으로"),
        ArtistAction.ToTraining => Loc.T("학습으로"),
        ArtistAction.Wait => Loc.T("기다림"),
        _ => Loc.T("번역 중"),
    };

    /// <summary>작가 폴더 방식의 한 줄이 왜 그 할 일인지</summary>
    public static string Reason(ArtistPlanItem item)
    {
        var shelf = item.Item;
        switch (item.Action)
        {
            case ArtistAction.ToDone:
                if (shelf.Kind != ShelfKind.Result) return Loc.T("이 작품에서 가장 좋은 판이라 완료에 모은다냥");
                return shelf.Result?.State == NekoState.NoSource
                    ? Loc.T("원본을 못 찾은 NekoManga 번역이다냥 — 다 번역됐는지 보고 골라 줘냥")
                    : Loc.T("NekoManga 번역이 끝나 완료에 모은다냥");
            case ArtistAction.StayDone:
                return Loc.T("이미 완료에 있는 가장 좋은 판이다냥");
            case ArtistAction.Wait:
                return Loc.T("NekoManga 번역을 기다리는 무검열 판이다냥");
            case ArtistAction.InProgress:
                // 번역 중인 결과 · 안에 결과가 든 완료 작품 · 번역 중인 결과의 원본
                return shelf.Kind == ShelfKind.Result ? Loc.T("NekoManga 번역이 아직 덜 끝났다냥")
                    : shelf.Busy ? Loc.T("안에 NekoManga 결과가 든 완료 작품이라 그대로 둔다냥")
                    : Loc.T("번역 중인 NekoManga 결과의 원본이라 그대로 둔다냥");
        }
        // 떠남: 원본은 NekoManga 판이 끝나서, 판을 모르는 완료 작품은 사용자가 보고, 그 밖은 쪽이 남는 판에 있어서
        if (shelf.Kind == ShelfKind.Waiting)
            return item.Action == ArtistAction.ToTraining
                ? Loc.T("NekoManga 번역이 끝나 무검열 원본은 학습 자료로 간다냥")
                : Loc.T("NekoManga 번역이 끝나 무검열 원본은 중복으로 간다냥");
        // owner로 이어진 원본 (지문 맞춤 없이 결과와 함께 떠남)
        if (item.Linked)
            return item.Action == ArtistAction.ToTraining
                ? Loc.T("이 판을 NekoManga로 번역한 결과가 끝나서 원본은 학습 자료로 간다냥")
                : Loc.T("이 판을 NekoManga로 번역한 결과가 끝나서 원본은 중복으로 간다냥");
        if (shelf is { Kind: ShelfKind.Done, ClassKnown: false } && item.Keeper != null)
            return Loc.F($"판을 모르는 완료 작품인데 '{item.Keeper.Name}'에 밀려난다냥 — 보고 골라 줘냥");
        var reason = Reason(item.AsPlanItem());
        return item.Action == ArtistAction.ToTraining ? reason + Loc.T(" · 무검열판과 짝이 되는 검열판이라 학습 자료로 간다냥") : reason;
    }

    /// <summary>작가 폴더 방식의 찾기 결과 한 줄 요약</summary>
    public static string Summary(ArtistPlan plan)
    {
        var items = plan.Groups.SelectMany(g => g.Items).ToList();
        int artists = plan.Groups.Select(g => g.Artist).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int Count(params ArtistAction[] actions) => items.Count(i => actions.Contains(i.Action));
        var found = Loc.F($"작가 {artists}명 · 완료로 {Count(ArtistAction.ToDone)}편 · 중복으로 {Count(ArtistAction.ToDuplicate)}편 · 학습으로 {Count(ArtistAction.ToTraining)}편 · 기다림 {plan.Waiting}편");
        int review = items.Count(i => i.Moves && i.NeedsReview);
        if (review > 0) found += Loc.F($" · 그 가운데 {review}편은 보고 골라야 해서 체크를 풀어 두었다냥");
        return plan.Skipped.Count > 0 ? found + Loc.F($" · 건너뛴 작품 {plan.Skipped.Count}편") : found;
    }

    /// <summary>시리즈 후보가 왜 그 처리인지 (권 수·쪽 수, 확인이 필요한 까닭)</summary>
    public static string Reason(SeriesGroup group) => group.Review switch
    {
        SeriesReview.Tied => Loc.T("NekoManga 결과가 얽힌 권이 있어 합치지 않는다냥"),
        SeriesReview.SameNumber => Loc.T("같은 번호의 권이 둘 이상이다냥 — 같은 권을 두 번 받은 것일 수 있으니 보고 골라 줘냥"),
        SeriesReview.NoOrder => Loc.T("번호 없는 권이 둘 이상이라 차례를 모른다냥 — 이름순으로 넣으니 보고 골라 줘냥"),
        SeriesReview.SamePictures => Loc.T("그림이 같은 권이 섞여 있다냥 — 합치면 같은 쪽이 두 번 들어가니 먼저 중복을 정리해 줘냥"),
        SeriesReview.OtherContent => Loc.T("권 폴더에 쪽 말고 다른 것(다른 작품·딸린 파일)이 있어 합치지 않는다냥"),
        SeriesReview.TargetExists => Loc.T("합칠 자리에 같은 이름의 폴더가 이미 있어 합치지 않는다냥"),
        SeriesReview.LongPath => Loc.F($"합치면 경로가 {HoldFolder.MaxExplorerPath}자를 넘어 합치지 않는다냥 — 폴더 이름을 줄여 줘냥"),
        SeriesReview.Undone => Loc.T("전에 합쳤다가 푼 시리즈일 수 있다냥 — 다시 합칠지 보고 골라 줘냥"),
        _ => Loc.F($"권 {group.Volumes.Count}개 · {group.Pages}쪽을 이 차례로 한 폴더에 넣는다냥"),
    };

    /// <summary>시리즈 미리보기의 권 이름표 ("1권 · 40쪽 · 폴더 이름", 특별편은 "특별편")</summary>
    /// <param name="order">합치는 차례 (1부터)</param>
    public static string Volume(SeriesVolume volume, int order) => volume.Special
        ? Loc.F($"{order}번째 · 특별편 · {volume.Book.Pages.Count}쪽 · {volume.Book.Name}")
        : Loc.F($"{order}번째 · {volume.Book.Pages.Count}쪽 · {volume.Book.Name}");

    /// <summary>합친 시리즈(풀기 줄)가 왜 그 처리인지</summary>
    public static string Reason(SeriesUndo undo) => undo.Block switch
    {
        SeriesUndoBlock.Gone => Loc.T("합친 폴더가 없다냥 — 옮겨졌거나 이름이 바뀌어서 풀지 않는다냥"),
        SeriesUndoBlock.Changed => Loc.T("합친 뒤에 쪽이 바뀌었다냥 — 기록과 달라서 풀지 않는다냥"),
        SeriesUndoBlock.OtherContent => Loc.T("합친 폴더에 쪽 말고 다른 것이 생겨서 풀지 않는다냥"),
        SeriesUndoBlock.Tied => Loc.T("NekoManga 결과가 얽힌 폴더라 풀지 않는다냥"),
        SeriesUndoBlock.Occupied => Loc.T("원래 권 자리에 같은 이름이 다시 생겼다냥 — 덮지 않는다냥"),
        SeriesUndoBlock.Broken => Loc.T("기록이 이상하다냥 — 쪽 이름이 겹치거나 원래 자리가 다른 폴더라 풀지 않는다냥"),
        _ => Loc.F($"권 {undo.Volumes.Count}개 · {undo.Pages}쪽을 기록대로 원래 권 폴더·원래 쪽 이름으로 되돌린다냥"),
    };

    /// <summary>풀기 미리보기의 권 이름표 ("2번째 · 40쪽 · 권 폴더 이름")</summary>
    /// <param name="order">권의 차례 (1부터)</param>
    public static string UndoVolume(SeriesUndoVolume volume, int order) =>
        Loc.F($"{order}번째 · {volume.Files.Count}쪽 · {System.IO.Path.GetFileName(volume.Path)}");

    /// <summary>시리즈 찾기 결과 한 줄 요약</summary>
    public static string Summary(SeriesPlan plan)
    {
        var found = Loc.F($"시리즈 {plan.Groups.Count}개를 찾았다냥 — 바로 합칠 수 있는 것 {plan.Groups.Count(g => !g.NeedsReview)}개 · 확인 필요 {plan.Groups.Count(g => g.NeedsReview && !g.Blocked)}개 · 합칠 수 없는 것 {plan.Groups.Count(g => g.Blocked)}개");
        // 기록에서 찾은 합친 시리즈가 있으면 그 수와 풀 수 있는 수
        return plan.Undos.Count > 0 ? found + Loc.F($" · 합친 시리즈 {plan.Undos.Count}개 (풀 수 있는 것 {plan.Undos.Count(u => !u.Blocked)}개)") : found;
    }

    /// <summary>표지 줄의 상태 이름 (목록의 칸)</summary>
    public static string State(CoverItem item) => item.State switch
    {
        CoverState.Tied or CoverState.Unreadable or CoverState.ForeignIni or CoverState.ForeignIco => Loc.T("손대지 않음"),
        CoverState.Current => Loc.T("표지 있음"),
        CoverState.Stale => Loc.T("표지가 낡음"),
        CoverState.Leftover => Loc.T("남은 표지"),
        CoverState.New => Loc.T("표지 없음"),
        _ => Loc.T("입힐 수 없음"),
    };

    /// <summary>표지 줄이 왜 그 상태인지 (고른 줄의 까닭)</summary>
    public static string Reason(CoverItem item) => (item.State, item.Reason) switch
    {
        (CoverState.Tied, _) => Loc.T("NekoManga 결과가 얽힌 폴더라 손대지 않는다냥"),
        (CoverState.Unreadable, _) => Loc.T("표지 파일을 읽지 못해 이 앱이 만든 것인지 몰라 손대지 않는다냥"),
        (CoverState.ForeignIni, _) => Loc.T("이 앱이 만들지 않은 desktop.ini가 있어 손대지 않는다냥"),
        (CoverState.ForeignIco, _) => Loc.T("이 앱이 만들지 않은 표지 아이콘 파일이 있어 손대지 않는다냥"),
        (CoverState.Current, CoverReason.IcoOffline) => Loc.T("표지가 맞게 달려 있다냥 — 아이콘 파일이 온라인 전용이라 열어 보지 않았다냥"),
        (CoverState.Current, _) => Loc.T("표지가 맞게 달려 있다냥"),
        (CoverState.Stale, CoverReason.PageChanged) => Loc.T("표지로 쓴 쪽이나 그 앞의 쪽이 바뀌어서 다시 입힌다냥"),
        (CoverState.Stale, CoverReason.IconMissing) => Loc.T("표지 아이콘 파일이 없어져서 다시 입힌다냥"),
        (CoverState.Stale, CoverReason.IconOld) => Loc.T("표지를 바꾸다 멈춘 것 같아 다시 입힌다냥"),
        (CoverState.Stale, CoverReason.SystemMissing) => Loc.T("폴더의 시스템 속성이 빠져서 다시 입힌다냥"),
        (CoverState.New, _) when item.NeedsReview => Loc.T("전에 걷은 작품이다냥 — 다시 입힐지 보고 골라 줘냥"),
        (CoverState.New, _) => Loc.T("아직 표지가 없어 첫 쪽으로 입힌다냥"),
        (CoverState.Leftover, _) => Loc.F($"{Blocker(item.Reason)} — 달려 있던 표지는 걷을 수 있다냥"),
        (CoverState.Blocked, _) => Blocker(item.Reason),
        _ => State(item),
    };

    /// <summary>표지를 달 수 없는 까닭의 글</summary>
    private static string Blocker(CoverReason reason) => reason switch
    {
        CoverReason.OutsideDone => Loc.F($"{ArtistNames.DoneFolder} 폴더 밖이라 표지를 달 수 없다냥"),
        CoverReason.NoPages => Loc.T("폴더에 쪽이 없어 표지를 달 수 없다냥"),
        CoverReason.DoneRoot => Loc.F($"{ArtistNames.DoneFolder} 폴더 자신이라 표지를 달지 않는다냥"),
        CoverReason.NotLeaf => Loc.T("안에 다른 작품이 있어 표지를 달지 않는다냥"),
        CoverReason.Hidden => Loc.T("숨긴 폴더라 표지를 달지 않는다냥"),
        CoverReason.OtherContent => Loc.T("폴더에 쪽 말고 다른 것이 있어 표지를 달지 않는다냥"),
        CoverReason.NoReadablePage => Loc.T("이 앱이 읽을 수 있는 쪽이 없어 표지를 달 수 없다냥"),
        CoverReason.LongPath => Loc.F($"desktop.ini까지 경로가 {HoldFolder.MaxExplorerPath}자를 넘어 표지를 달 수 없다냥"),
        _ => Loc.T("표지를 달 수 없다냥"),
    };

    /// <summary>표지 찾기 결과 한 줄 요약</summary>
    public static string Summary(CoverPlan plan)
    {
        var items = plan.Items;
        if (items.Count == 0) return Loc.T("표지를 찾지 못했다냥 — 달 작품도 걷을 표지도 없다냥");
        int Count(params CoverState[] states) => items.Count(i => states.Contains(i.State));
        var found = Loc.F($"새로 입힐 것 {Count(CoverState.New)}개 · 낡은 것 {Count(CoverState.Stale)}개 · 이미 있는 것 {Count(CoverState.Current)}개 · 남은 표지 {Count(CoverState.Leftover)}개 · 입힐 수 없는 것 {Count(CoverState.Blocked)}개 · 손대지 않는 것 {Count(CoverState.Tied, CoverState.Unreadable, CoverState.ForeignIni, CoverState.ForeignIco)}개");
        int review = items.Count(i => i.NeedsReview);
        return review > 0 ? found + Loc.F($" · 확인 필요 {review}개는 체크를 풀어 두었다냥") : found;
    }

    /// <summary>읽은 언어의 이름 (목록의 칸)</summary>
    public static string Language(BookLanguage language) => language switch
    {
        BookLanguage.Korean => Loc.T("한국어"),
        BookLanguage.Japanese => Loc.T("일본어"),
        BookLanguage.Chinese => Loc.T("중국어"),
        BookLanguage.English => Loc.T("영어"),
        _ => Loc.T("모름"),
    };

    /// <summary>언어로 나누기의 할 일 이름 (목록의 칸) — 옮기는 줄은 갈 폴더(작가 폴더 기준)를 보임</summary>
    public static string Action(LanguageItem item) => item.Action switch
    {
        LanguageAction.Stay or LanguageAction.Held => Loc.T("그대로"),
        LanguageAction.Review => Loc.T("확인 필요"),
        _ => Loc.F($"{Path.GetRelativePath(item.Artist, Path.GetDirectoryName(item.Target!)!)} 폴더로"),
    };

    /// <summary>언어로 나누기의 한 줄이 왜 그 할 일인지 (읽은 글자 수와 함께)</summary>
    public static string Reason(LanguageItem item)
    {
        var l = item.Letters;
        if (item.Action == LanguageAction.Held) return Loc.T("NekoManga 결과가 얽힌 작품이라 읽지도 옮기지도 않는다냥");
        if (item.PagesFailed > 0) return Loc.F($"못 읽은 쪽이 {item.PagesFailed}장 있어 정하지 않았다냥 — 직접 봐 줘냥");
        if (item.Verdict.Language == BookLanguage.Unknown) return Loc.F($"말풍선에서 읽힌 글자가 너무 적다냥 ({l.Total}자) — 직접 봐 줘냥");
        if (!item.Verdict.Sure) return Loc.F($"글이 섞여 있어 정하지 않았다냥 — 한글 {l.Hangul} · 가나 {l.Kana} · 한자 {l.Han} · 로마자 {l.Latin}자 ({item.PagesRead}쪽)");
        return Loc.F($"{Language(item.Verdict.Language)}로 읽혔다냥 — 한글 {l.Hangul} · 가나 {l.Kana} · 한자 {l.Han} · 로마자 {l.Latin}자 ({item.PagesRead}쪽)");
    }

    /// <summary>언어로 나누기의 찾기 결과 한 줄 요약</summary>
    public static string Summary(LanguagePlan plan)
    {
        int Count(params LanguageAction[] actions) => plan.Items.Count(i => actions.Contains(i.Action));
        return Loc.F($"다 읽었다냥 — 작품 {plan.Items.Count}편 · 번역으로 {Count(LanguageAction.ToTranslated)}편 · 언어 폴더로 {Count(LanguageAction.ToLanguageFolder)}편 · 확인 필요 {Count(LanguageAction.Review)}편 · 그대로 {Count(LanguageAction.Stay, LanguageAction.Held)}편");
    }
}
