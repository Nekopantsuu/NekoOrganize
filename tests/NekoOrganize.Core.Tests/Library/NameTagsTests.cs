using NekoOrganize.Core.Library;

namespace NekoOrganize.Core.Tests.Library;

/// <summary>NameTags — 폴더 이름의 낱말로 분류를 덧붙이는 규칙. 낱말이 엉뚱하게 걸려 분류가 올라가면 진짜 좋은 판이 치워진다.</summary>
public class NameTagsTests
{
    private static readonly NameTags Tags = new(["무검열", "uncensored"], ["번역", "korean"], ["미번역"]);

    private static BookClassification Classify(BookClass baseClass, params string[] segments) => Tags.Classify(baseClass, segments);

    [Fact]
    public void NoTagInTheName_KeepsTheFolderClass()
    {
        foreach (var c in BookClasses.All)
            Assert.Equal(new BookClassification(c, null, null), Classify(c, "작가", "그냥 제목"));
    }

    [Fact]
    public void UncensoredTagInTheBookName_AddsUncensored_AndSaysWhichWord()
    {
        Assert.Equal(new BookClassification(BookClass.Uncensored, "무검열", null), Classify(BookClass.Raw, "작가", "제목 [무검열]"));
    }

    [Fact]
    public void TranslatedTagInAParentFolder_AddsTranslated()
    {
        Assert.Equal(new BookClassification(BookClass.Translated, null, "번역"), Classify(BookClass.Raw, "번역 모음", "제목"));
    }

    [Fact]
    public void BothTags_GiveTheTopClass()
    {
        Assert.Equal(new BookClassification(BookClass.UncensoredTranslated, "uncensored", "korean"), Classify(BookClass.Raw, "Title [Korean] [Uncensored]"));
    }

    [Theory]
    [InlineData(BookClass.Uncensored, "제목 (번역)", BookClass.UncensoredTranslated)]
    [InlineData(BookClass.Translated, "제목 (무검열)", BookClass.UncensoredTranslated)]
    [InlineData(BookClass.UncensoredTranslated, "제목", BookClass.UncensoredTranslated)]
    [InlineData(BookClass.Translated, "제목", BookClass.Translated)]
    public void Tags_OnlyAdd_NeverTakeAway(BookClass baseClass, string name, BookClass expected)
    {
        Assert.Equal(expected, Classify(baseClass, name).Class);
    }

    [Fact]
    public void TagTheFolderClassAlreadyCovers_IsNotGivenAsTheReason()
    {
        // 근거는 "이름 때문에 올라간 성질"만 말한다 — 폴더가 이미 무검열인데 이름의 낱말을 근거로 보이면 헷갈린다
        Assert.Equal(new BookClassification(BookClass.Uncensored, null, null), Classify(BookClass.Uncensored, "제목 [무검열]"));
    }

    [Fact]
    public void IgnoredWord_IsRemovedBeforeLooking()
    {
        // "미번역"의 "번역"에 걸리면 원본이 번역본으로 올라간다
        Assert.Equal(BookClass.Raw, Classify(BookClass.Raw, "제목 [미번역]").Class);
        Assert.Equal(BookClass.Translated, Classify(BookClass.Raw, "제목 [번역]").Class);
        Assert.Equal(BookClass.Translated, Classify(BookClass.Raw, "미번역 모음", "번역한 것").Class);   // 조각마다 따로 본다
    }

    [Fact]
    public void RemovingAnIgnoredWord_DoesNotGlueItsNeighboursIntoATag()
    {
        var tags = new NameTags([], ["한글"], ["XX"]);

        Assert.Equal(BookClass.Raw, tags.Classify(BookClass.Raw, ["한XX글"]).Class);
    }

    [Theory]
    [InlineData("Title UNCENSORED")]
    [InlineData("title uncensored")]
    [InlineData("Title [UnCensored]")]
    public void Matching_IgnoresCase(string name) => Assert.Equal(BookClass.Uncensored, Classify(BookClass.Raw, name).Class);

    [Fact]
    public void IgnoredWord_IgnoresCaseToo()
    {
        var tags = new NameTags([], ["raw"], ["RAWR"]);

        Assert.Equal(BookClass.Raw, tags.Classify(BookClass.Raw, ["title rawr"]).Class);
    }

    [Fact]
    public void TheFirstListedTagThatMatches_IsTheReason()
    {
        var tags = new NameTags(["decensored", "uncensored"], [], []);

        Assert.Equal("uncensored", tags.Classify(BookClass.Raw, ["Title (Uncensored)"]).UncensoredTag);
        Assert.Equal("decensored", tags.Classify(BookClass.Raw, ["Title (Uncensored) (Decensored)"]).UncensoredTag);
    }

    [Fact]
    public void None_NeverChangesTheClass()
    {
        Assert.Equal(new BookClassification(BookClass.Raw, null, null), NameTags.None.Classify(BookClass.Raw, ["제목 [무검열] [번역]"]));
    }

    [Theory]
    [InlineData("무검열, 무수정 ,, uncensored ,", new[] { "무검열", "무수정", "uncensored" })]
    [InlineData("a,A, a ", new[] { "a" })]            // 대소문자만 다른 낱말은 하나
    [InlineData("", new string[0])]
    [InlineData(" , ,", new string[0])]              // 빈 낱말은 어떤 이름에나 걸린다 — 버린다
    [InlineData(null, new string[0])]
    [InlineData("한 낱말", new[] { "한 낱말" })]       // 낱말 안의 빈칸은 그대로
    public void Split_CommaSeparatedWords(string? text, string[] expected) => Assert.Equal(expected, NameTags.Split(text));
}
