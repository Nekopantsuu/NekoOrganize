using IoPath = System.IO.Path;

namespace NekoOrganize.Core.Library;

/// <summary>시리즈 후보를 사용자가 보고 골라야 하는 까닭</summary>
public enum SeriesReview
{
    /// <summary>바로 합쳐도 됨</summary>
    None,
    /// <summary>NekoManga 결과가 얽힌 권이 있음</summary>
    Tied,
    /// <summary>같은 번호의 권이 둘 이상</summary>
    SameNumber,
    /// <summary>번호 없는 권이 둘 이상이라 차례를 모름</summary>
    NoOrder,
    /// <summary>그림이 같은 권이 섞여 있음 (같은 권을 두 번 받은 것)</summary>
    SamePictures,
    /// <summary>권 폴더에 쪽 말고 다른 것(다른 작품·딸린 파일)이 있음</summary>
    OtherContent,
    /// <summary>합칠 자리에 같은 이름이 이미 있음</summary>
    TargetExists,
    /// <summary>합치면 경로가 너무 길어짐</summary>
    LongPath,
    /// <summary>전에 합쳤다가 푼 시리즈일 수 있음 (푼 기록에 있거나 푼 기록을 못 읽음 — 다시 합칠지 사용자가 봄)</summary>
    Undone,
}

/// <summary>시리즈의 한 권</summary>
/// <param name="Book">작품</param>
/// <param name="Number">이름에서 읽은 권 번호 (없으면 null)</param>
/// <param name="Special">특별편·번외편인지</param>
public sealed record SeriesVolume(Book Book, double? Number, bool Special);

/// <summary>시리즈 후보 하나 (같은 폴더 안의 같은 제목의 권들)</summary>
/// <param name="Artist">작가 폴더의 전체 경로</param>
/// <param name="Title">시리즈 제목 (합친 폴더의 이름)</param>
/// <param name="Volumes">권들 (합칠 차례)</param>
/// <param name="Target">합친 폴더가 될 자리 (권들이 든 폴더 안)</param>
/// <param name="Review">사용자가 보고 골라야 하는 까닭 (없으면 None)</param>
public sealed record SeriesGroup(string Artist, string Title, IReadOnlyList<SeriesVolume> Volumes, string Target, SeriesReview Review = SeriesReview.None)
{
    /// <summary>체크를 풀어 두는 후보인지</summary>
    public bool NeedsReview => Review != SeriesReview.None;

    /// <summary>체크해도 합치지 않는 후보인지 (얽힌 권·딸린 것·자리·경로는 눈으로 봐도 안 풀림)</summary>
    public bool Blocked => Review is SeriesReview.Tied or SeriesReview.OtherContent or SeriesReview.TargetExists or SeriesReview.LongPath;

    /// <summary>모든 권의 쪽 수</summary>
    public int Pages => Volumes.Sum(v => v.Book.Pages.Count);
}

/// <summary>시리즈 합치기의 찾기 결과</summary>
/// <param name="Groups">시리즈 후보 (자리의 경로 순)</param>
/// <param name="Basis">이 계획을 만든 바탕 (BasisOf의 글). 모르면 빈 글</param>
public sealed record SeriesPlan(IReadOnlyList<SeriesGroup> Groups, string Basis = "")
{
    /// <summary>기록에서 찾은 합친 시리즈 (풀기 줄 — 막힌 것도 까닭과 함께 보임)</summary>
    public IReadOnlyList<SeriesUndo> Undos { get; init; } = [];

    /// <summary>계획의 바탕(모음 폴더, 판 폴더 이름, 이름 낱말)을 한 글로 적음</summary>
    public static string BasisOf(AppSettings s) => BasisOf(ArtistLibrary.ParseRoots(s.ArtistRoots), s);

    /// <summary>계획의 바탕을 한 글로 적음 — 모음 폴더는 실제로 훑은 것</summary>
    public static string BasisOf(IEnumerable<string> scanned, AppSettings s)
    {
        return $"series\n{PlanBasis.Roots(scanned)}\n#{PlanBasis.ClassNames(s)}#{PlanBasis.Tags(s)}";   // loc:none
    }

    /// <summary>이 계획이 지금 설정과 같은 바탕에서 나왔는지</summary>
    public bool IsCurrentFor(AppSettings s) => Basis.Length > 0 && Basis == BasisOf(s);
}

/// <summary>같은 폴더 안의 작품 이름을 견줘 시리즈 후보를 묶고 합칠 차례·자리를 정함 (순수 — 파일은 받은 함수로만 봄)</summary>
public static class SeriesPlanner
{
    /// <summary>시리즈 제목이 어느 권의 폴더 이름과 같을 때 합친 폴더 이름 뒤에 붙이는 글 (디스크의 이름 — 번역하지 않음)</summary>
    public const string SameNameSuffix = " 모음";   // loc:none

    /// <summary>작가 하나의 시리즈 후보를 만듦</summary>
    /// <param name="artist">작가 폴더의 전체 경로</param>
    /// <param name="books">그 작가의 작품들 (Held = NekoManga 결과가 얽힘)</param>
    /// <param name="samePictures">그 작품들 가운데 그림이 같은 것이 있는지</param>
    /// <param name="exists">그 경로에 폴더나 파일이 있는지</param>
    /// <param name="hasOther">그 작품 폴더에 쪽 말고 다른 것이 있는지</param>
    /// <param name="undone">그 권 폴더가 전에 합쳤다가 푼 시리즈의 권인지 (없으면 아무것도 푼 적 없음)</param>
    /// <returns>권이 둘 이상인 후보 (자리의 경로 순). 번역·미번역, 언어 폴더가 다르면 폴더가 달라 같이 묶이지 않음</returns>
    public static IReadOnlyList<SeriesGroup> Plan(string artist, IReadOnlyList<LanguageBook> books,
        Func<IReadOnlyList<Book>, bool> samePictures, Func<string, bool> exists, Func<string, bool> hasOther, Func<string, bool>? undone = null)
    {
        var groups = new List<SeriesGroup>();
        var named = books.Where(b => !string.Equals(b.Book.Path, b.Book.Root, StringComparison.OrdinalIgnoreCase))
            .Select(b => (Book: b, Name: SeriesNames.Parse(b.Book.Name))).Where(x => x.Name.Key.Length > 0);
        // 같은 폴더(판 폴더나 그 아래 폴더) 안의 같은 제목끼리
        foreach (var set in named.GroupBy(x => (Folder: IoPath.GetDirectoryName(x.Book.Book.Path)!.ToUpperInvariant(), x.Name.Key)).Where(g => g.Count() > 1))
        {
            var members = set.ToList();
            // 차례: 번호 있는 권(번호 없는 권은 첫 권으로) → 특별편 (번호, 이름 순)
            var ordered = members.OrderBy(m => m.Name.Special).ThenBy(m => m.Name.Number ?? (m.Name.Special ? 0 : 1))
                .ThenBy(m => m.Book.Book.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var volumes = ordered.Select(m => new SeriesVolume(m.Book.Book, m.Name.Number, m.Name.Special)).ToList();
            var first = ordered[0];
            var target = IoPath.Combine(IoPath.GetDirectoryName(first.Book.Book.Path)!, FolderName(first.Name.Title));
            // 제목이 어느 권의 폴더 이름과 같으면 그 자리는 못 씀 → 이름 뒤에 덧붙임
            if (members.Any(m => string.Equals(m.Book.Book.Path, target, StringComparison.OrdinalIgnoreCase))) target += SameNameSuffix;
            var regular = members.Where(m => !m.Name.Special).ToList();
            var review = SeriesReview.None;
            if (members.Any(m => m.Book.Held)) review = SeriesReview.Tied;
            else if (regular.Count(m => m.Name.Number == null) > 1) review = SeriesReview.NoOrder;
            else if (regular.GroupBy(m => m.Name.Number ?? 1).Any(g => g.Count() > 1)) review = SeriesReview.SameNumber;
            else if (samePictures([.. volumes.Select(v => v.Book)])) review = SeriesReview.SamePictures;
            else if (volumes.Any(v => hasOther(v.Book.Path))) review = SeriesReview.OtherContent;
            else if (exists(target)) review = SeriesReview.TargetExists;
            else if (FileNames(volumes).SelectMany(v => v).Any(n => target.Length + 1 + n.To.Length >= HoldFolder.MaxExplorerPath)) review = SeriesReview.LongPath;
            else if (undone != null && volumes.Any(v => undone(v.Book.Path))) review = SeriesReview.Undone;   // 막지는 않고 체크만 풂
            groups.Add(new SeriesGroup(artist, first.Name.Title, volumes, target, review));
        }
        groups.Sort((a, b) => string.Compare(a.Target, b.Target, StringComparison.OrdinalIgnoreCase));
        return groups;
    }

    /// <summary>합친 폴더에서의 쪽 이름: &lt;권&gt;-&lt;쪽&gt;.&lt;확장자&gt; (이름순이 곧 읽는 차례가 되게 자릿수를 맞춤)</summary>
    /// <param name="volumes">권들 (합칠 차례)</param>
    /// <returns>권마다, 쪽마다 (원래 이름, 새 이름)</returns>
    public static IReadOnlyList<IReadOnlyList<(string From, string To)>> FileNames(IReadOnlyList<SeriesVolume> volumes)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int volumeDigits = volumes.Count.ToString(inv).Length;
        int pageDigits = Math.Max(3, volumes.Max(v => v.Book.Pages.Count).ToString(inv).Length);
        var all = new List<IReadOnlyList<(string From, string To)>>();
        for (int i = 0; i < volumes.Count; i++)
        {
            var volume = (i + 1).ToString("D" + volumeDigits, inv);
            all.Add([.. volumes[i].Book.Pages.Select((p, n) =>
                (p.Name, volume + "-" + (n + 1).ToString("D" + pageDigits, inv) + IoPath.GetExtension(p.Name).ToLowerInvariant()))]);
        }
        return all;
    }

    /// <summary>제목을 폴더 이름으로 (못 쓰는 글자를 빼고, 끝의 점·빈칸을 뗌)</summary>
    private static string FolderName(string title)
    {
        var clean = string.Concat(title.Select(c => IoPath.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim().TrimEnd('.', ' ');
        return clean.Length > 0 ? clean : "series";   // loc:none
    }
}
