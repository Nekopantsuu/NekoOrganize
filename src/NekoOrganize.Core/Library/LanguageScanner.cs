using IoPath = System.IO.Path;

namespace NekoOrganize.Core.Library;

/// <summary>언어로 나누기의 대상 작품 하나</summary>
/// <param name="Book">작품 (Root = 든 판 폴더)</param>
/// <param name="InRaw">미번역 판 폴더에 든 작품인지 (아니면 번역 판 폴더)</param>
/// <param name="Held">NekoManga 결과가 얽혀 읽지도 옮기지도 않는 작품인지</param>
public sealed record LanguageBook(Book Book, bool InRaw, bool Held);

/// <summary>작가 폴더에서 언어로 나눌 작품을 찾음 (미번역·번역 판 폴더만 — 무검열과 이 앱의 폴더는 안 봄)</summary>
public static class LanguageScanner
{
    /// <summary>작가 폴더의 미번역·번역 작품을 훑음</summary>
    /// <param name="artist">작가 폴더와 그 판 폴더들</param>
    /// <param name="tags">이름 낱말 규칙 (훑기가 요구함 — 판정에는 안 씀)</param>
    /// <param name="problems">못 읽은 폴더를 여기에 더함</param>
    /// <param name="found">작품을 찾을 때마다 찾은 수를 알림</param>
    /// <param name="everyClass">true면 무검열 판 폴더의 작품도 넣음 (시리즈 합치기가 씀 — InRaw는 미번역 판 폴더일 때만 true)</param>
    /// <returns>작품들 (경로 순). NekoManga 결과 폴더 자신은 작품이 아니라 안 들어감</returns>
    /// <remarks>결과가 얽힌 작품(Held): 안에 결과 폴더가 있음 · 어떤 결과의 owner가 원본으로 가리킴 · 결과 기록을 못 읽어 결과인지 모름 · 어떤 결과의 owner를 못 읽음(원본을 몰라 이 작가의 작품 전부).
    /// 끝난 결과든 번역 중이든 같음 — 묶기에 기대지 않고 훑을 때 바로 판단함</remarks>
    public static IReadOnlyList<LanguageBook> Scan(ArtistFolder artist, NameTags tags, ICollection<ScanProblem> problems, Action<int>? found = null, CancellationToken ct = default, bool everyClass = false)
    {
        // 결과가 어느 판 폴더에 있든 원본을 가리킬 수 있어 판 폴더를 전부 훑음
        var resultFolders = new List<string>();
        var all = BookScanner.Scan(artist.ClassFolders, tags, problems, found, ct, resultFolders);
        var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var books = new List<Book>();
        foreach (var book in all)
        {
            switch (NekoResults.HasOwners(book.Path))
            {
                case true:
                    resultFolders.Add(book.Path);   // _neko를 뗀 결과 — 작품으로 안 봄
                    break;
                case null:
                    held.Add(book.Path);            // 결과인지 모름 — 손대지 않음
                    books.Add(book);
                    break;
                default:
                    books.Add(book);
                    break;
            }
        }
        bool holdAll = false;   // 원본을 모르는 결과가 있으면 이 작가의 작품은 아무것도 안 건드림
        foreach (var result in resultFolders)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var sources = NekoResults.SourceFolders(result, out bool complete);
                foreach (var source in sources) held.Add(source);
                if (!complete)
                {
                    holdAll = true;
                    problems.Add(new ScanProblem(result, Loc.T("번역 결과의 기록을 다 읽지 못해 어느 작품의 것인지 모른다냥 — 이 작가의 작품은 그대로 둔다냥")));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                holdAll = true;
                problems.Add(new ScanProblem(result, Loc.F($"번역 결과 폴더를 읽지 못했다냥 — {ex.Message}")));
            }
        }
        var classOf = artist.ClassFolders.ToDictionary(f => f.Path, f => f.Class, StringComparer.OrdinalIgnoreCase);
        var items = new List<LanguageBook>();
        foreach (var book in books)
        {
            // 무검열 판 폴더의 작품은 대상이 아님
            if (!classOf.TryGetValue(book.Root, out var folderClass) || (!everyClass && folderClass is not (BookClass.Raw or BookClass.Translated))) continue;
            bool tied = holdAll || held.Contains(book.Path) || resultFolders.Any(r => IsUnder(r, book.Path));
            items.Add(new LanguageBook(book, folderClass == BookClass.Raw, tied));
        }
        items.Sort((a, b) => string.Compare(a.Book.Path, b.Book.Path, StringComparison.OrdinalIgnoreCase));
        return items;
    }

    /// <summary>path가 folder 안(아래)에 있는지</summary>
    private static bool IsUnder(string path, string folder)
    {
        var parent = IoPath.TrimEndingDirectorySeparator(IoPath.GetFullPath(folder)) + IoPath.DirectorySeparatorChar;
        return IoPath.GetFullPath(path).StartsWith(parent, StringComparison.OrdinalIgnoreCase);
    }
}
