using NekoOrganize.Core.Engine;
using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>LanguagePlanner·PagePicker — 읽은 언어로 작품이 갈 자리를 정하고, 읽을 쪽을 고름. 경로 글만 다룸(파일·모델 없음).
/// 자리를 잘못 지으면 번역본이 미번역 폴더로 가거나, 다 옮긴 뒤 다시 찾았을 때 또 옮기려 듦.</summary>
public class LanguagePlannerTests
{
    private const string A = @"C:\lib\A";
    private static readonly string Raw = Path.Combine(A, "미번역");
    private static readonly string Translated = Path.Combine(A, "번역");
    private static readonly LanguageNames Names = LanguageNames.Default;

    private static Book BookAt(string root, params string[] relative) =>
        new(Path.Combine([root, .. relative]), root, root == Raw ? BookClass.Raw : BookClass.Translated, null, null, [new BookPage("001.jpg", 10, 0)]);

    private static (LanguageAction Action, string? Target) Decide(Book book, BookLanguage language, bool sure = true) =>
        LanguagePlanner.Decide(book, book.Root == Raw, new LanguageVerdict(language, sure), Raw, Translated, Names);

    [Fact]
    public void Decide_KoreanInTheRawFolder_GoesToTranslated()
    {
        Assert.Equal((LanguageAction.ToTranslated, Path.Combine(Translated, "x")), Decide(BookAt(Raw, "x"), BookLanguage.Korean));
    }

    [Theory]
    [InlineData(BookLanguage.Japanese, "일본어")]
    [InlineData(BookLanguage.Chinese, "중국어")]
    [InlineData(BookLanguage.English, "영어")]
    public void Decide_OtherLanguage_GoesToItsFolderUnderRaw_FromEitherSide(BookLanguage language, string folder)
    {
        var target = Path.Combine(Raw, folder, "x");

        Assert.Equal((LanguageAction.ToLanguageFolder, target), Decide(BookAt(Translated, "x"), language));
        Assert.Equal((LanguageAction.ToLanguageFolder, target), Decide(BookAt(Raw, "x"), language));
    }

    [Fact]
    public void Decide_AlreadyInTheRightPlace_Stays()
    {
        // 다 옮긴 뒤 다시 찾으면 전부 그대로여야 함
        Assert.Equal((LanguageAction.Stay, null), Decide(BookAt(Translated, "x"), BookLanguage.Korean));
        Assert.Equal((LanguageAction.Stay, null), Decide(BookAt(Raw, "일본어", "x"), BookLanguage.Japanese));
        Assert.Equal((LanguageAction.Stay, null), Decide(BookAt(Raw, "일본어", "시리즈", "1권"), BookLanguage.Japanese));
    }

    [Fact]
    public void Decide_InALanguageFolderButReadsDifferently_TheFolderIsReplaced_NotStacked()
    {
        Assert.Equal((LanguageAction.ToLanguageFolder, Path.Combine(Raw, "중국어", "x")), Decide(BookAt(Raw, "일본어", "x"), BookLanguage.Chinese));
        Assert.Equal((LanguageAction.ToTranslated, Path.Combine(Translated, "x")), Decide(BookAt(Raw, "일본어", "x"), BookLanguage.Korean));
    }

    [Fact]
    public void Decide_KeepsTheFoldersBelowTheVersionFolder()
    {
        Assert.Equal((LanguageAction.ToLanguageFolder, Path.Combine(Raw, "일본어", "시리즈", "1권")), Decide(BookAt(Raw, "시리즈", "1권"), BookLanguage.Japanese));
        Assert.Equal((LanguageAction.ToLanguageFolder, Path.Combine(Raw, "일본어", "시리즈", "1권")), Decide(BookAt(Translated, "시리즈", "1권"), BookLanguage.Japanese));
        Assert.Equal((LanguageAction.ToTranslated, Path.Combine(Translated, "시리즈", "1권")), Decide(BookAt(Raw, "시리즈", "1권"), BookLanguage.Korean));
    }

    [Fact]
    public void Decide_ALanguageNamedFolderUnderTranslated_IsAnOrdinaryFolder()
    {
        // 번역 폴더 안의 "일본어"는 이 앱이 만든 것이 아님 — 떼지 않음
        Assert.Equal((LanguageAction.Stay, null), Decide(BookAt(Translated, "일본어", "x"), BookLanguage.Korean));
        Assert.Equal((LanguageAction.ToLanguageFolder, Path.Combine(Raw, "일본어", "일본어", "x")), Decide(BookAt(Translated, "일본어", "x"), BookLanguage.Japanese));
    }

    [Theory]
    [InlineData(BookLanguage.Korean, false)]     // 섞여서 확실하지 않음
    [InlineData(BookLanguage.Unknown, false)]    // 글자가 모자람
    [InlineData(BookLanguage.Unknown, true)]     // 있을 수 없는 꼴이어도 옮기지 않음
    public void Decide_NotSure_IsForReview_AndHasNoTarget(BookLanguage language, bool sure)
    {
        Assert.Equal((LanguageAction.Review, null), Decide(BookAt(Raw, "x"), language, sure));
    }

    [Fact]
    public void Decide_TheVersionFolderItselfIsABook_IsForReview()
    {
        // 판 폴더 바로 아래에 그림이 든 꼴은 옮길 이름이 없음
        var book = new Book(Raw, Raw, BookClass.Raw, null, null, [new BookPage("001.jpg", 10, 0)]);

        Assert.Equal((LanguageAction.Review, null), Decide(book, BookLanguage.Japanese));
    }

    [Theory]
    [InlineData("일본어", "중국어", "영어", true)]
    [InlineData("", "중국어", "영어", false)]            // 빈 이름
    [InlineData("일본어", "일본어", "영어", false)]       // 같은 이름 둘
    [InlineData("일/본", "중국어", "영어", false)]        // 폴더 이름으로 못 쓰는 글자
    [InlineData("일본어.", "중국어", "영어", false)]      // 끝의 점은 Windows가 떼어 버림
    [InlineData("완료", "중국어", "영어", false)]         // 이 앱의 폴더
    [InlineData("일본어 번역본", "중국어", "영어", false)] // 번역을 켜는 이름 낱말이 듦 → 그 아래 작품이 번역으로 읽힘
    public void Names_Problem_BlocksNamesThatCannotBeUsed(string japanese, string chinese, string english, bool ok)
    {
        var tags = NameTags.From(new AppSettings());

        Assert.Equal(ok, new LanguageNames(japanese, chinese, english).Problem(tags) == null);
    }

    [Fact]
    public void Names_Problem_IgnoresNameWords_WhenTheyAreSwitchedOff()
    {
        Assert.Null(new LanguageNames("일본어 번역본", "중국어", "영어").Problem(NameTags.None));
    }

    [Fact]
    public void Basis_ChangesWithTheRootsFolderNamesAndLanguageNames_ButNotWithOtherSettings()
    {
        var s = new AppSettings { ArtistRoots = "D:/a" };
        var basis = LanguagePlan.BasisOf(s);

        Assert.Equal(basis, LanguagePlan.BasisOf(new AppSettings { ArtistRoots = "d:/A/", MinSharedPercent = 70 }));
        Assert.NotEqual(basis, LanguagePlan.BasisOf(new AppSettings { ArtistRoots = "D:/b" }));
        Assert.NotEqual(basis, LanguagePlan.BasisOf(new AppSettings { ArtistRoots = "D:/a", ArtistTranslatedNames = "번역" }));
        Assert.NotEqual(basis, LanguagePlan.BasisOf(new AppSettings { ArtistRoots = "D:/a", LanguageEnglishName = "English" }));
        Assert.NotEqual(basis, LanguagePlan.BasisOf(new AppSettings { ArtistRoots = "D:/a", TagsTranslated = "한글" }));
        Assert.True(new LanguagePlan([], basis).IsCurrentFor(s));
        Assert.False(new LanguagePlan([]).IsCurrentFor(s));   // 바탕을 모르는 계획은 안 통함
    }

    [Fact]
    public void Spread_FewPages_ReadsAll()
    {
        Assert.Equal([0, 1, 2], PagePicker.Spread(3, 8));
        Assert.Empty(PagePicker.Spread(0, 8));
    }

    [Fact]
    public void Spread_ManyPages_SkipsTheEnds_AndSpreadsEvenly()
    {
        var picked = PagePicker.Spread(100, 8);

        Assert.Equal(8, picked.Count);
        Assert.Equal(picked.Distinct().Order(), picked);          // 겹치지 않고 차례대로
        Assert.True(picked[0] >= 10 && picked[^1] <= 89);          // 표지·후기 쪽(앞뒤 10%)은 안 읽음
        Assert.True(picked[^1] - picked[0] >= 60);                 // 한쪽에 몰리지 않음
    }

    [Fact]
    public void Spread_JustOverTheWantedCount_StillReadsThatMany()
    {
        var picked = PagePicker.Spread(10, 8);

        Assert.Equal(8, picked.Count);
        Assert.DoesNotContain(0, picked);    // 표지는 뺌
        Assert.DoesNotContain(9, picked);
    }
}
