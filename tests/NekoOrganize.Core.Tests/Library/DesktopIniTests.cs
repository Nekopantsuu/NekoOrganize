using System.Text;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>DesktopIni — 표지 아이콘을 단 작품 폴더의 desktop.ini(앱 표식 절) 짓기와, 바이트가 뽑은 값으로 다시 지은 것과 똑같을 때만 우리 것으로 읽는 증명.
/// 순수 함수라 파일을 만들지 않는다. 한 바이트라도 다른 것을 우리 것으로 읽으면 탐색기·사람이 고친 desktop.ini를 앱이 덮거나 옮기게 된다.</summary>
public class DesktopIniTests
{
    private const string Key = "0123456789ABCDEF0123456789ABCDEF";
    private const string IcoHash = "89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF";
    private const string WasHash = "0123456701234567012345670123456701234567012345670123456701234567";

    /// <summary>시험에 두루 쓰는 표식 하나</summary>
    private static readonly CoverMarker Ours = new(Key, "표지 01.jpg", IcoHash, WasHash, SystemAdded: true);

    /// <summary>Ours의 글을 손으로 적은 것 — 틀 조각(짝수 번째)과 값 조각(홀수 번째: Key·Page·Ico·Was)</summary>
    private static readonly string[] OursParts =
    [
        "[.ShellClassInfo]\r\nIconResource=.cover.ico,0\r\n[NekoOrganize]\r\nVersion=1\r\nKey=", Key,
        "\r\nPage=", "표지 01.jpg",
        "\r\nIco=", IcoHash,
        "\r\nWas=", WasHash,
        "\r\nSystem=added\r\n",
    ];

    [Fact]
    public void Build_IsUtf16LeWithBomAndCrlf_InThisOrder()
    {
        // 셸은 UTF-16LE + BOM일 때만 두 절을 다 읽고 한글·일본어 값이 안 깨짐 — 줄마다 CRLF(끝 줄 포함), 빈 줄 없이 이 차례
        var added = DesktopIni.Build(new CoverMarker(Key, "표지 表紙 01.jpg", IcoHash, WasHash, SystemAdded: true));

        Assert.Equal(Utf16LeWithBom(
            "[.ShellClassInfo]\r\n" +
            "IconResource=.cover.ico,0\r\n" +
            "[NekoOrganize]\r\n" +
            "Version=1\r\n" +
            "Key=0123456789ABCDEF0123456789ABCDEF\r\n" +
            "Page=표지 表紙 01.jpg\r\n" +
            "Ico=89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF\r\n" +
            "Was=0123456701234567012345670123456701234567012345670123456701234567\r\n" +
            "System=added\r\n"), added);
        Assert.Equal(new byte[] { 0xFF, 0xFE, 0x5B, 0x00, 0x2E, 0x00 }, added[..6]);   // BOM 뒤 "[." — 리틀 엔디언

        // 옛 ICO가 없으면 Was는 빈 값, 시스템 속성이 원래 있던 폴더는 kept
        var kept = DesktopIni.Build(new CoverMarker(Key, "001.jpg", IcoHash, "", SystemAdded: false));

        Assert.Equal(Utf16LeWithBom(
            "[.ShellClassInfo]\r\n" +
            "IconResource=.cover.ico,0\r\n" +
            "[NekoOrganize]\r\n" +
            "Version=1\r\n" +
            "Key=0123456789ABCDEF0123456789ABCDEF\r\n" +
            "Page=001.jpg\r\n" +
            "Ico=89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF89ABCDEF\r\n" +
            "Was=\r\n" +
            "System=kept\r\n"), kept);
    }

    [Fact]
    public void Read_RoundTrips_KoreanAndJapanesePageNames()
    {
        // 값은 첫 = 뒤 그대로 (자르지 않음) — 한글·일본어·이모지, 쪽 이름 속 =·;·[]·앞 빈칸도 그대로 돌아옴
        string[] pages = ["표지 01.webp", "表紙ページ.png", "001.jpg", " a=b; [c].jpg", "😺 표지.png"];
        foreach (var page in pages)
        {
            var added = new CoverMarker(Key, page, IcoHash, WasHash, SystemAdded: true);
            var kept = new CoverMarker(Key, page, IcoHash, "", SystemAdded: false);

            Assert.Equal(added, DesktopIni.Read(DesktopIni.Build(added)));
            Assert.Equal(kept, DesktopIni.Read(DesktopIni.Build(kept)));
        }
    }

    [Fact]
    public void Read_AnyByteChanged_IsNotOurs()
    {
        // 값 밖(BOM·절·키 이름·=·줄 끝·Version·System)의 바이트가 하나라도 다르면 남의 것.
        // 값(Key·Page·Ico·Was) 안이 바뀌면 바뀐 값의 표식이거나 남의 것 — 어느 쪽이든 원래 표식으로는 증명되지 않음
        var bytes = DesktopIni.Build(Ours);
        Assert.Equal(Utf16LeWithBom(string.Concat(OursParts)), bytes);
        var inValue = new bool[bytes.Length];
        for (int p = 0, at = 2; p < OursParts.Length; at += OursParts[p].Length * 2, p++)
            if (p % 2 == 1) Array.Fill(inValue, true, at, OursParts[p].Length * 2);

        // 바이트 하나를 바꿈 (0x20은 영문 대소문자를 바꿈)
        for (int i = 0; i < bytes.Length; i++)
            foreach (byte flip in new byte[] { 0x01, 0x20 })
            {
                var changed = (byte[])bytes.Clone();
                changed[i] ^= flip;
                AssertNotOurs(changed, inValue[i], $"바이트 {i} ^ 0x{flip:X2}");
            }

        // 글자 하나를 뺌 (줄 끝의 CR이나 LF만, = 만 빠진 것 포함)
        for (int i = 2; i < bytes.Length; i += 2)
            AssertNotOurs([.. bytes[..i], .. bytes[(i + 2)..]], inValue[i], $"바이트 {i}의 글자를 뺌");
    }

    [Fact]
    public void Read_Utf8_NoBom_OrAnExtraSection_IsNotOurs()
    {
        // 같은 글이라도 인코딩이 다르거나(셸이 첫 절을 잃거나 한글 값이 깨지는 꼴) 절·줄이 더해진 것(탐색기 "사용자 지정"이 [ViewState]·FolderType을 더함)은 남의 것
        var text = string.Concat(OursParts);
        Assert.Equal(Ours, DesktopIni.Read(Utf16LeWithBom(text)));   // 견줄 바탕: 같은 글을 UTF-16LE + BOM으로 쓰면 우리 것

        byte[][] foreign =
        [
            [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)],                              // UTF-8 + BOM
            Encoding.UTF8.GetBytes(text),                                                                   // UTF-8, BOM 없음
            Encoding.Unicode.GetBytes(text),                                                                // UTF-16LE, BOM 없음
            [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(text)],      // UTF-16BE + BOM
            Utf16LeWithBom(text + "[ViewState]\r\nMode=\r\nVid=\r\nFolderType=Pictures\r\n"),               // 뒤에 절
            Utf16LeWithBom("[ViewState]\r\nFolderType=Pictures\r\n" + text),                                // 앞에 절
            Utf16LeWithBom(text.Replace("[NekoOrganize]\r\n", "ConfirmFileOp=0\r\n[NekoOrganize]\r\n")),   // 셸 절 안에 줄
        ];
        foreach (var bytes in foreign) Assert.Null(DesktopIni.Read(bytes));
    }

    [Fact]
    public void Read_OtherLineEndings_OrEmpty_IsNotOurs()
    {
        // 줄 끝이 LF뿐·끝에 빈 줄·끝 줄 뒤 CRLF 없음, 빈 파일·BOM뿐 → 남의 것 (던지지 않음)
        var text = string.Concat(OursParts);
        byte[][] foreign =
        [
            Utf16LeWithBom(text.Replace("\r\n", "\n")),
            Utf16LeWithBom(text + "\r\n"),
            Utf16LeWithBom(text[..^2]),
            [],
            [0xFF],
            [0xFF, 0xFE],
        ];
        foreach (var bytes in foreign) Assert.Null(DesktopIni.Read(bytes));
    }

    [Fact]
    public void Read_OverEightKilobytes_IsNotOurs()
    {
        // 우리 표식은 쪽 이름이 길어도 1KB 남짓 — 8KB(8192바이트)를 넘는 desktop.ini는 틀과 값이 맞아도 남의 것
        var atLimit = Ours with { Page = new string('가', 3823) };
        var over = Ours with { Page = new string('가', 3824) };
        var atLimitBytes = DesktopIni.Build(atLimit);
        var overBytes = DesktopIni.Build(over);
        Assert.Equal(8192, atLimitBytes.Length);
        Assert.Equal(8194, overBytes.Length);

        Assert.Equal(atLimit, DesktopIni.Read(atLimitBytes));
        Assert.Null(DesktopIni.Read(overBytes));
    }

    /// <summary>바뀐 바이트가 원래 표식(Ours)으로 증명되지 않는지 봄 — 값 밖이 바뀌었으면 남의 것(null)이어야 함</summary>
    private static void AssertNotOurs(byte[] bytes, bool inValue, string what)
    {
        var read = DesktopIni.Read(bytes);
        if (inValue) Assert.True(read != Ours, what);
        else Assert.True(read is null, what);
    }

    /// <summary>BOM(FF FE) + UTF-16LE</summary>
    private static byte[] Utf16LeWithBom(string text) => [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)];
}
