using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.SearchPastPapers;

namespace MatricDasbhoard.Api.Tests.Validators;

public class SearchPastPapersRequestValidatorTests
{
    private readonly SearchPastPapersRequestValidator _validator = new();

    [Theory]
    [InlineData("ab")]
    [InlineData("what is the formula for kinetic energy")]
    public void Valid_Query_Passes(string q)
    {
        Assert.True(_validator.Validate(new SearchPastPapersRequest { Q = q }).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData(" a ")]
    public void ShortQuery_FailsOnQ(string q)
    {
        var result = _validator.Validate(new SearchPastPapersRequest { Q = q });

        Assert.Contains(result.Errors, e => e.PropertyName == "q");
    }

    [Fact]
    public void LongQuery_Fails()
    {
        Assert.False(_validator.Validate(new SearchPastPapersRequest { Q = new string('x', 201) }).IsValid);
    }

    [Fact]
    public void DefaultPageSize_IsTenAndFiftyIsTheMaximum()
    {
        Assert.Equal(10, new SearchPastPapersRequest().PageSize);
        Assert.True(_validator.Validate(new SearchPastPapersRequest { Q = "ok", PageSize = 50 }).IsValid);
        Assert.False(_validator.Validate(new SearchPastPapersRequest { Q = "ok", PageSize = 51 }).IsValid);
    }
}
