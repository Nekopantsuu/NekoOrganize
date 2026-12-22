// 작가 폴더 훑기: 판 폴더·완료 폴더·NekoManga 결과를 훑어 작품마다 역할을 매김
using IoPath = System.IO.Path;
using static NekoOrganize.Core.Library.FolderPaths;

namespace NekoOrganize.Core.Library;

/// <summary>작가 폴더 방식에서 작품의 역할</summary>
public enum ShelfKind
{
    /// <summary>이미 완료 폴더에 든 작품</summary>
    Done,
    /// <summary>받은 판 (미번역·번역·받은 무검열 번역판) — 완료로 갈 후보</summary>
    Copy,
    /// <summary>번역을 기다리는 무검열 판 (완료로도 중복으로도 가지 않음)</summary>
    Waiting,
    /// <summary>NekoManga 번역 결과 (…_neko)</summary>
    Result,
}

/// <summary>작가 폴더 안의 작품 하나와 그 역할</summary>
/// <param name="Book">작품 (판이 매겨진 것)</param>
/// <param name="Kind">역할</param>
/// <param name="Origin">작품이 든 판 폴더의 이름 (완료면 "완료")</param>
/// <param name="Artist">작가 폴더의 경로</param>
/// <param name="ClassKnown">완료 작품의 판을 기록에서 찾았는지 (못 찾으면 판은 무검열 번역으로 침)</param>
/// <param name="Neko">NekoManga 결과이거나 결과였던 완료 작품인지</param>
/// <param name="Result">결과일 때 읽은 결과 (원본·끝남)</param>
/// <param name="Busy">안에 NekoManga 결과가 든 완료 작품인지 (옮기지 않음 — 완료 안의 결과는 아직 다루지 않음)</param>
/// <param name="Paired">학습 기록에 이미 짝으로 적힌 판인지 (검열판이 먼저 학습으로 간 무검열판 — 뒤에 떠날 때도 학습으로 감)</param>
/// <param name="OtherLanguage">미번역 폴더 아래 일본어가 아닌 언어 폴더(중국어·영어)에 든 판인지 (같은 칸에서 일본어 판 뒤로 감)</param>
public sealed record ShelfItem(Book Book, ShelfKind Kind, string Origin, string Artist, bool ClassKnown = true, bool Neko = false, NekoResult? Result = null, bool Busy = false, bool OtherLanguage = false, bool Paired = false);

/// <summary>작가 폴더 하나를 훑음</summary>
public static class ArtistScanner
{
    /// <summary>작가 폴더의 판 폴더·완료 폴더·결과 폴더를 훑어 역할을 매김</summary>
    /// <param name="artist">작가 폴더와 그 판 폴더들</param>
    /// <param name="tags">이름 낱말 규칙 (판 폴더의 작품에만 씀)</param>
    /// <param name="problems">못 읽은 폴더·빈 결과 폴더를 여기에 더함 (훑기는 계속 감)</param>
    /// <param name="hashOf">원본 쪽의 지문 (null이면 파일을 읽어 냄)</param>
    /// <param name="found">작품을 찾을 때마다 판 폴더에서 찾은 수를 알림</param>
    /// <param name="languages">언어 폴더 이름 (null이면 언어를 안 매김)</param>
    /// <returns>작품과 역할 (경로 순)</returns>
    public static IReadOnlyList<ShelfItem> Scan(ArtistFolder artist, NameTags tags, ICollection<ScanProblem> problems,
        Func<string, string>? hashOf = null, Action<int>? found = null, CancellationToken ct = default, LanguageNames? languages = null)
    {
        var rawFolders = artist.ClassFolders.Where(f => f.Class == BookClass.Raw).Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var items = new List<ShelfItem>();
        var resultFolders = new List<string>();
        foreach (var book in BookScanner.Scan(artist.ClassFolders, tags, problems, found, ct, resultFolders))
        {
            // _neko를 뗀 결과(안에 .neko의 owner가 있음)도 결과로 읽음 — 원본으로 보면 번역 글이 그려진 그림이 학습의 정답 쪽이 됨. .neko를 못 읽으면 결과인지 몰라 알리고 둠
            switch (NekoResults.HasOwners(book.Path))
            {
                case true:
                    resultFolders.Add(book.Path);
                    break;
                case null:
                    problems.Add(new ScanProblem(book.Path, Loc.T("결과 기록(.neko)을 읽지 못해 원본인지 번역 결과인지 모른다냥 — 손대지 않았다냥")));
                    break;
                default:
                    items.Add(new ShelfItem(book, book.Class == BookClass.Uncensored ? ShelfKind.Waiting : ShelfKind.Copy, NameOf(book.Root), artist.Path,
                        OtherLanguage: languages != null && rawFolders.Contains(book.Root) && languages.IsOtherLanguage(book.RelativePath)));
                    break;
            }
        }

        // 완료 폴더: 판은 기록에서, 기록이 없으면 무검열 번역으로 치고 모름 표시
        if (Directory.Exists(artist.DonePath)) items.AddRange(ScanDone(artist, problems, ct));

        var unread = new List<string>();   // 비었거나 못 읽은 결과 폴더
        foreach (var path in resultFolders)
        {
            ct.ThrowIfCancellationRequested();
            if (ReadResult(artist, path, items, problems, hashOf) is { } item) items.Add(item);
            else unread.Add(path);
        }
        // 비었거나 못 읽은 결과가 안에 든 작품은 번역 중일 수 있어 옮기지 않음 (결과가 줄로 안 잡혀도)
        var paired = PairedPaths(artist);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Kind is not (ShelfKind.Copy or ShelfKind.Waiting)) continue;
            if (unread.Any(r => IsUnder(r, items[i].Book.Path))) items[i] = items[i] with { Busy = true };
            if (items[i].Kind == ShelfKind.Waiting && paired.Contains(items[i].Book.Path)) items[i] = items[i] with { Paired = true };
        }
        items.Sort((a, b) => string.Compare(a.Book.Path, b.Book.Path, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    /// <summary>완료 폴더의 작품을 훑어 판을 매김 (판은 완료 기록에서, 기록에 없으면 무검열 번역으로 치고 모름 표시)</summary>
    /// <param name="artist">작가 폴더</param>
    /// <param name="problems">깨지거나 못 읽은 기록·완료 안의 NekoManga 결과를 여기에 더함</param>
    /// <returns>완료 작품들 (안에 결과가 든 것은 Busy)</returns>
    private static IEnumerable<ShelfItem> ScanDone(ArtistFolder artist, ICollection<ScanProblem> problems, CancellationToken ct)
    {
        IReadOnlyDictionary<string, DoneEntry> records;
        try
        {
            records = DoneShelf.Load(artist.DonePath, out bool broken);
            // 깨진 기록은 판을 모르는 것으로 보고 알림 (다음 정리에서 .broken으로 비켜 둠)
            if (broken) problems.Add(new ScanProblem(IoPath.Combine(artist.DonePath, DoneShelf.RecordFile), Loc.T("완료 폴더의 기록이 깨졌다냥 — 판을 모르는 것으로 본다냥")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // 기록을 못 읽으면(잠김·권한) 완료 작품의 판을 모름으로 보고 알림
            problems.Add(new ScanProblem(IoPath.Combine(artist.DonePath, DoneShelf.RecordFile), Loc.F($"완료 폴더의 기록을 읽지 못했다냥 — 판을 모르는 것으로 본다냥 ({ex.Message})")));
            records = new Dictionary<string, DoneEntry>();
        }
        // 완료 안의 NekoManga 결과는 작품으로 안 잡고 알림 (아직 다루지 않음) — 그것이 든 완료 작품은 옮기지 않음
        var doneResults = new List<string>();
        var doneBooks = BookScanner.Scan([new LibraryFolder(BookClass.UncensoredTranslated, artist.DonePath)], NameTags.None, problems, null, ct, doneResults).ToList();
        foreach (var path in doneResults)
            problems.Add(new ScanProblem(path, Loc.T("완료 안의 NekoManga 결과 폴더는 아직 다루지 않는다냥 — 그 폴더와 그것이 든 작품은 그대로 둔다냥")));
        foreach (var book in doneBooks)
        {
            var top = TopFolderName(book);
            bool busy = doneResults.Any(r => IsUnder(r, book.Path));
            yield return top != null && records.TryGetValue(top, out var entry)
                ? new ShelfItem(book with { Class = entry.Class }, ShelfKind.Done, ArtistNames.DoneFolder, artist.Path, Neko: entry.Neko, Busy: busy)
                : new ShelfItem(book, ShelfKind.Done, ArtistNames.DoneFolder, artist.Path, ClassKnown: false, Busy: busy);
        }
    }

    /// <summary>학습 기록(학습\&lt;작품&gt;\pairs.json)에 적힌 판의 경로들 (못 읽는 기록은 건너뜀)</summary>
    private static HashSet<string> PairedPaths(ArtistFolder artist)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(artist.TrainingPath)) return paths;
            foreach (var work in Directory.EnumerateDirectories(artist.TrainingPath))
                if (TrainingPairs.Load(work) is { } book) paths.UnionWith(book.KnownPaths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return paths;
    }

    /// <summary>결과 폴더 하나를 읽어 작품으로 만듦</summary>
    /// <returns>결과 작품. 쪽이 없거나 못 읽으면 null (problems에 까닭)</returns>
    /// <remarks>판의 무검열은 원본 작품의 판에서, 원본을 못 찾으면 결과가 든 판 폴더에서 정함 (_neko가 무검열을 뜻하지는 않음). 번역은 식자 기록이 있거나 원본이 번역판일 때만 (검열 제거만 한 결과는 번역판이 아님)</remarks>
    private static ShelfItem? ReadResult(ArtistFolder artist, string path, IReadOnlyList<ShelfItem> scanned, ICollection<ScanProblem> problems, Func<string, string>? hashOf)
    {
        try
        {
            var pages = BookScanner.ListPages(path);
            if (pages.Count == 0)
            {
                problems.Add(new ScanProblem(path, Loc.T("번역 결과 폴더가 비어 있다냥")));
                return null;
            }
            var result = NekoResults.Read(path, hashOf);
            // 못 읽은 owner·원본 쪽 때문에 끝나지 않은 것으로 보면 까닭을 알림 ("번역 중"으로만 보이지 않게)
            if (result.Unreadable > 0 && result.State != NekoState.Finished)
                problems.Add(new ScanProblem(path, Loc.F($"번역 결과에서 기록(owner)이나 원본 쪽을 {result.Unreadable}개 읽지 못했다냥 — 끝나지 않은 것으로 본다냥")));
            var home = artist.ClassFolders.First(f => string.Equals(path, f.Path, StringComparison.OrdinalIgnoreCase) || IsUnder(path, f.Path));   // 판 폴더 자신일 수도 (NekoManga 출력 폴더를 판 폴더로 씀)
            var source = result.SourcePath is { } sp
                ? scanned.FirstOrDefault(i => i.Kind is ShelfKind.Copy or ShelfKind.Waiting && string.Equals(i.Book.Path, sp, StringComparison.OrdinalIgnoreCase))
                : null;
            bool uncensored = BookClasses.IsUncensored(source?.Book.Class ?? home.Class);
            bool translated = NekoResults.HasLetters(path, pages) || BookClasses.IsTranslated(source?.Book.Class ?? home.Class);
            var book = new Book(path, home.Path, BookClasses.Of(uncensored, translated), null, null, pages);
            return new ShelfItem(book, ShelfKind.Result, NameOf(home.Path), artist.Path, Neko: true, Result: result);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // 결과 하나를 못 읽어도 나머지는 계속 훑음
            problems.Add(new ScanProblem(path, Loc.F($"번역 결과 폴더를 읽지 못했다냥 — {ex.Message}")));
            return null;
        }
    }

    /// <summary>완료 작품이 든 완료 폴더 바로 아래 폴더의 이름</summary>
    /// <returns>이름. 작품이 완료 폴더 자신이면 null</returns>
    private static string? TopFolderName(Book book)
    {
        var relative = IoPath.GetRelativePath(book.Root, book.Path);
        if (relative == ".") return null;
        int cut = relative.IndexOf(IoPath.DirectorySeparatorChar);
        return cut < 0 ? relative : relative[..cut];
    }

    /// <summary>폴더의 이름 (드라이브 뿌리면 경로 그대로)</summary>
    private static string NameOf(string folder) => IoPath.GetFileName(folder) is { Length: > 0 } name ? name : folder;
}
