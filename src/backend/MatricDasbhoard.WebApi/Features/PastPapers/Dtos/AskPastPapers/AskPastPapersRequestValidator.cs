using FluentValidation;

namespace MatricDasbhoard.WebApi.Features.PastPapers.Dtos.AskPastPapers;

/// <summary>
/// Validates <see cref="AskPastPapersRequest"/> fields at runtime.
/// </summary>
public class AskPastPapersRequestValidator : AbstractValidator<AskPastPapersRequest>
{
    /// <summary>The shortest accepted question, in characters after trimming.</summary>
    public const int MinQuestionLength = 5;

    /// <summary>The longest accepted question, in characters.</summary>
    public const int MaxQuestionLength = 500;

    /// <summary>
    /// Initializes validation rules for past paper question requests.
    /// </summary>
    public AskPastPapersRequestValidator()
    {
        RuleFor(x => x.Question)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(MaxQuestionLength)
            .Must(q => q.Trim().Length >= MinQuestionLength)
            .WithMessage($"'Question' must be at least {MinQuestionLength} characters long.");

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
