using DevWeave.Domain.Relations;

namespace DevWeave.Domain.Tests.Relations;

/// <summary>Every platform relation reads naturally from both ends, so Studio never shows a bare code.</summary>
public sealed class RelationPhrasesTests
{
    [Fact]
    public void Every_platform_relation_has_a_phrase_and_an_inverse()
    {
        foreach (var code in RelationCatalogue.All.Select(relation => relation.Code))
        {
            Assert.False(string.IsNullOrWhiteSpace(RelationPhrases.Phrase(code)), code);
            Assert.False(string.IsNullOrWhiteSpace(RelationPhrases.Inverse(code)), code);
            Assert.DoesNotContain("_", RelationPhrases.Phrase(code));
        }
    }

    [Theory]
    [InlineData("satisfies", "satisfies", "is satisfied by")]
    [InlineData("contains", "contains", "is part of")]
    [InlineData("conflicts_with", "conflicts with", "conflicts with")]
    public void A_relation_reads_from_its_source_and_its_target(string code, string phrase, string inverse)
    {
        Assert.Equal(phrase, RelationPhrases.Phrase(code));
        Assert.Equal(inverse, RelationPhrases.Inverse(code));
    }

    [Fact]
    public void An_unknown_code_reads_as_its_words_with_no_inverse()
    {
        Assert.Equal("blocked by", RelationPhrases.Phrase("blocked_by"));
        Assert.Null(RelationPhrases.Inverse("blocked_by"));
    }
}
