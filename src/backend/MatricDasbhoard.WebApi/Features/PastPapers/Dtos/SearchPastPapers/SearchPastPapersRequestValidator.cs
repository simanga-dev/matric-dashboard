using FluentValidation;
using MatricDasbhoard.Application.Features.PastPapers.Search;

namespace MatricDasbhoard.WebApi.Features.PastPapers.Dtos.SearchPastPapers;

/// <summary>
/// Validates <see cref="SearchPastPapersRequest"/> fields at runtime.
/// </summary>
public class SearchPastPapersRequestValidator : AbstractValidator<SearchPastPapersRequest>
{
    /// <summary>
    /// Initializes validation rules for past paper content search requests.
    /// </summary>
    public SearchPastPapersRequestValidator()
    {
        // Model binding turns "?q=" into null, so stop at NotEmpty before the length checks run.
        RuleFor(x => x.Q)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(PastPaperSearchQuery.MaxLength)
            .Must(q => q.Trim().Length >= PastPaperSearchQuery.MinLength)
            .WithMessage($"'q' must be at least {PastPaperSearchQuery.MinLength} characters long.")
            .OverridePropertyName("q");

        RuleFor(x => x.PageNumber)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, SearchPastPapersRequest.MaxPageSize);

        RuleFor(x => x.Subject)
            .MaximumLength(100)
            .When(x => !string.IsNullOrEmpty(x.Subject));

        RuleFor(x => x.Year)
            .InclusiveBetween(2000, 2100)
            .When(x => x.Year is not null);

        RuleFor(x => x.Grade)
            .InclusiveBetween(10, 12)
            .When(x => x.Grade is not null);

        RuleFor(x => x.PaperNumber)
            .InclusiveBetween(1, 4)
            .When(x => x.PaperNumber is not null);

        RuleFor(x => x.Session)
            .IsInEnum()
            .When(x => x.Session is not null);

        RuleFor(x => x.Language)
            .IsInEnum()
            .When(x => x.Language is not null);

        RuleFor(x => x.Kind)
            .IsInEnum()
            .When(x => x.Kind is not null);
    }
}
