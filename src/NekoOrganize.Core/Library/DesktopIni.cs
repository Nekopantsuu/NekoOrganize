// 작품 폴더의 desktop.ini 표식: 표지 아이콘의 틀(앱 표식 절)을 짓고, 바이트가 다시 지은 것과 똑같을 때만 우리 것으로 읽음 (순수 — 파일은 안 봄)
using System.Globalization;
using System.Text;
using NekoOrganize.Core.Engine;

namespace NekoOrganize.Core.Library;

/// <summary>desktop.ini의 앱 표식 절에 적는 값 — 작품 폴더의 표지 아이콘이 우리 것이라는 증명</summary>
/// <param name="Key">표지 열쇠 (32자 16진 대문자 — 표지 쪽까지의 쪽들과 그리는 법의 판)</param>
/// <param name="Page">표지로 쓴 쪽의 파일 이름</param>
/// <param name="Ico">.cover.ico 바이트의 SHA-256 (64자 16진 대문자)</param>
/// <param name="Was">쓰기 직전 디스크에 있던 우리 .cover.ico의 SHA-256 (없으면 빈 값 — 바꾸다 멈춘 옛 ICO도 우리 것으로 앎)</param>
/// <param name="SystemAdded">폴더의 시스템 속성을 앱이 붙였는지 (added — 걷을 때 이때만 그 비트를 뗌. 원래 있었으면 kept)</param>
public sealed record CoverMarker(string Key, string Page, string Ico, string Was, bool SystemAdded);

/// <summary>표지 아이콘을 단 작품 폴더의 desktop.ini를 짓고 읽음</summary>
/// <remarks>틀 1: BOM(FF FE) + UTF-16LE, 빈 줄 없이 9줄, 줄마다 CRLF(끝 줄 포함). 틀을 바꾸면 Version을 올리고 틀 1도 계속 읽음</remarks>
public static class DesktopIni
{
    /// <summary>폴더 설정 파일의 이름</summary>
    public const string FileName = "desktop.ini";

    /// <summary>앱 표식 절의 틀 판 (Version= 값)</summary>
    public const int FormatVersion = 1;

    /// <summary>우리 것일 수 있는 desktop.ini의 최대 바이트 (넘으면 남의 것)</summary>
    public const int MaxBytes = 8192;

    private const string Added = "added", Kept = "kept";

    /// <summary>표식으로 desktop.ini의 바이트를 지음</summary>
    /// <param name="marker">적을 표식</param>
    /// <returns>BOM + UTF-16LE 글 (셸이 두 절을 다 읽고 한글·일본어 값이 안 깨지는 꼴)</returns>
    public static byte[] Build(CoverMarker marker)
    {
        string[] lines =
        [
            "[.ShellClassInfo]",
            $"IconResource={CoverIcon.FileName},0",
            "[NekoOrganize]",
            "Version=" + FormatVersion.ToString(CultureInfo.InvariantCulture),
            "Key=" + marker.Key,
            "Page=" + marker.Page,
            "Ico=" + marker.Ico,
            "Was=" + marker.Was,
            "System=" + (marker.SystemAdded ? Added : Kept),
        ];
        return [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(string.Join("\r\n", lines) + "\r\n")];
    }

    /// <summary>desktop.ini의 바이트가 앱이 지은 표식인지 봄</summary>
    /// <param name="bytes">desktop.ini의 바이트 전부</param>
    /// <returns>뽑은 값으로 다시 지은 바이트가 똑같으면 그 표식, 아니면 null (남의 것 — 탐색기·사람이 틀을 한 글자라도 고친 것 포함)</returns>
    public static CoverMarker? Read(byte[] bytes)
    {
        if (bytes.Length is < 2 or > MaxBytes) return null;   // 8KB를 넘거나 BOM 자리도 없으면 남의 것
        var lines = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2).Split("\r\n");
        if (lines.Length != 10) return null;   // 9줄이 아니면 남의 것 (끝 줄 뒤 CRLF로 빈 조각이 하나 더 생김)
        var marker = new CoverMarker(ValueOf(lines[4]), ValueOf(lines[5]), ValueOf(lines[6]), ValueOf(lines[7]), ValueOf(lines[8]) == Added);
        // BOM·절·키 이름·Version·System은 뽑은 값으로 다시 지은 바이트와 견줘 한 번에 봄
        return Build(marker).AsSpan().SequenceEqual(bytes) ? marker : null;
    }

    /// <summary>한 줄의 값: 첫 = 뒤 그대로 (자르지 않음. = 가 없으면 줄 전체 → 다시 지은 바이트가 달라 남의 것)</summary>
    private static string ValueOf(string line) => line[(line.IndexOf('=') + 1)..];
}
