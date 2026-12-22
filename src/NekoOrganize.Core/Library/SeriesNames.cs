using System.Globalization;
using System.Text.RegularExpressions;

namespace NekoOrganize.Core.Library;

/// <summary>작품 폴더 이름에서 읽은 시리즈 정보</summary>
/// <param name="Key">시리즈를 가르는 열쇠 (제목에서 권 표시·괄호·빈칸·부호를 뺀 소문자 글). 못 읽으면 빈 글</param>
/// <param name="Title">합친 폴더의 이름으로 쓸 제목 (작가 괄호 + 권 표시를 뺀 제목)</param>
/// <param name="Number">권 번호 (없으면 null — 번호 없는 첫 권이거나 단편)</param>
/// <param name="Special">특별편·번외편인지 (맨 뒤에 둠)</param>
public sealed record SeriesName(string Key, string Title, double? Number, bool Special);

/// <summary>작품 폴더 이름을 시리즈 제목과 권 번호로 가름 (순수 — 글만 봄)</summary>
/// <remarks>이름으로 하는 추측이라 틀릴 수 있음 — 합치기 전에 사용자가 목록에서 확인함</remarks>
public static partial class SeriesNames
{
    // 번역하지 않는 값: 폴더 이름에서 찾는 낱말
    [GeneratedRegex(@"tokubetsu|bangai|omake|extra|special|gaiden|side\s*story|特別|番外|おまけ|外伝|특별|번외|외전", RegexOptions.IgnoreCase)]   // loc:none
    private static partial Regex SpecialWord();

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|（[^）]*）|~[^~]*~|〜[^〜]*〜|〈[^〉]*〉|<[^>]*>|【[^】]*】|《[^》]*》")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"^\s*(?:\([^)]*\)\s*)*(\[[^\]]*\])")]
    private static partial Regex ArtistPrefix();

    [GeneratedRegex(@"^(?<title>.*?\D)\s*(?:vol(?:ume)?\.?|ch(?:apter)?\.?|part|#|第)?\s*(?<n>\d{1,3}(?:\.\d)?)\s*(?:권|화|편|부|話|巻|卷)?$", RegexOptions.IgnoreCase)]   // loc:none
    private static partial Regex Numbered();

    [GeneratedRegex(@"^(?<title>.+?)\s*(?<w>前編|前篇|中編|中篇|後編|後篇|zenpen|chuuhen|kouhen|전편|중편|후편|상편|하편)$", RegexOptions.IgnoreCase)]   // loc:none
    private static partial Regex Worded();

    [GeneratedRegex(@"^(?<title>.+?)\s+(?<w>上|中|下|상|중|하|II|III|IV|V)$")]   // loc:none
    private static partial Regex Lettered();

    [GeneratedRegex(@"[\s\p{P}\p{S}]+")]
    private static partial Regex Filler();

    /// <summary>폴더 이름을 읽음</summary>
    /// <param name="folderName">작품 폴더 이름 (예: "[작가] 제목 2 [판] ｜ 번역 제목 (1234) [Korean]")</param>
    /// <returns>시리즈 정보. 제목을 못 읽으면 Key가 빈 글</returns>
    public static SeriesName Parse(string folderName)
    {
        // "원제 ｜ 번역 제목" 꼴이면 원제 쪽으로 가름 (권마다 번역 제목의 표기가 달라지기 쉬움)
        var name = folderName.Split('｜', '|')[0];
        if (name.Trim().Length == 0) name = folderName;
        bool special = SpecialWord().IsMatch(name);
        var artist = ArtistPrefix().Match(name) is { Success: true } m ? m.Groups[1].Value : "";
        var title = Bracketed().Replace(name, " ").Trim().TrimStart('#', ' ').TrimEnd(' ', '-', '_', '.', ',', '~', '!', '?');
        double? number = null;
        if (Numbered().Match(title) is { Success: true } numbered)
        {
            number = double.Parse(numbered.Groups["n"].Value, CultureInfo.InvariantCulture);
            title = numbered.Groups["title"].Value;
        }
        else if (Worded().Match(title) is { Success: true } worded)
        {
            number = OrderOf(worded.Groups["w"].Value);
            title = worded.Groups["title"].Value;
        }
        else if (Lettered().Match(title) is { Success: true } lettered)
        {
            number = OrderOf(lettered.Groups["w"].Value);
            title = lettered.Groups["title"].Value;
        }
        title = title.Trim().TrimEnd('-', '_', '.', ',', '#', ' ');
        var key = Filler().Replace(title.ToLowerInvariant(), "");
        return new SeriesName(key, (artist.Length > 0 ? artist + " " : "") + title, number, special);
    }

    /// <summary>폴더 이름 맨 앞의 [작가]를 읽음 (앞의 (행사명)은 건너뜀, [서클 (작가)]는 바깥 괄호 그대로)</summary>
    /// <returns>괄호 안의 글 (다듬음). 맨 앞에 [작가]가 없으면 빈 글</returns>
    internal static string ArtistOf(string folderName) =>
        ArtistPrefix().Match(folderName) is { Success: true } m ? m.Groups[1].Value[1..^1].Trim() : "";

    /// <summary>상·중·하, 전편·후편, 로마 숫자의 차례</summary>
    private static double OrderOf(string word) => word.ToLowerInvariant() switch
    {
        "上" or "상" or "前編" or "前篇" or "zenpen" or "전편" or "상편" => 1,   // loc:none
        "中" or "중" or "中編" or "中篇" or "chuuhen" or "중편" or "ii" => 2,   // loc:none
        "iv" => 4,
        "v" => 5,
        _ => 3,   // 下·하·後編·후편·하편·III
    };
}
