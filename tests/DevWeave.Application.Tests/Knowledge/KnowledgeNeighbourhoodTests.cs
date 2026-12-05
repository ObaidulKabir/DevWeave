using DevWeave.Application.Knowledge;

namespace DevWeave.Application.Tests.Knowledge;

public class KnowledgeNeighbourhoodTests
{
    [Fact]
    public void A_question_is_searched_by_its_distinctive_words_so_any_of_them_can_match()
    {
        Assert.Equal("refunds or first or slice", KnowledgeNeighbourhood.Keywords("Why are refunds not in the first slice?"));
    }

    [Fact]
    public void Common_and_short_words_are_left_out_and_repeats_are_searched_once()
    {
        Assert.Equal("ledger or settled", KnowledgeNeighbourhood.Keywords("Which ledger? Is the ledger settled, and should it be?"));
    }

    [Fact]
    public void A_question_with_no_distinctive_words_is_not_searched()
    {
        Assert.Null(KnowledgeNeighbourhood.Keywords("Why is it so?"));
    }

    [Fact]
    public void At_most_eight_words_are_searched_and_each_is_capped()
    {
        var keywords = KnowledgeNeighbourhood.Keywords(
            "alpha bravo charlie delta echo foxtrot golf hotel india juliet " + new string('x', 60));
        Assert.Equal("alpha or bravo or charlie or delta or echo or foxtrot or golf or hotel", keywords);
        Assert.Equal(30, KnowledgeNeighbourhood.Keywords(new string('y', 60))!.Length);
    }
}
