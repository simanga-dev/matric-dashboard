using FluentValidation;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;

namespace MatricDasbhoard.WebApi.Features.PastPapers.Dtos.UploadPastPaper;

/// <summary>
/// Validates <see cref="UploadPastPaperRequest"/> fields at runtime. The upload service re-checks every
/// rule, so this validator only provides early, field-level feedback.
/// </summary>
public class UploadPastPaperRequestValidator : AbstractValidator<UploadPastPaperRequest>
{
    /// <summary>
    /// Initializes validation rules for past paper upload requests.
    /// </summary>
    /// <param name="timeProvider">The clock used to bound the year.</param>
    public UploadPastPaperRequestValidator(TimeProvider timeProvider)
    {
        // Auto-validation runs even when model binding already failed (e.g. no file part), so the file can
        // be null here despite the non-nullable property. [ApiController] then returns 400 for the binding
        // error before the action runs.
        When(x => x.File is not null, () =>
        {
            RuleFor(x => x.File.Length)
                .GreaterThan(0)
                .WithMessage("The file must not be empty.")
                .LessThanOrEqualTo(PastPaperUploadRules.MaxFileSizeBytes)
                .WithMessage("The file must not exceed 50 MB.");

            RuleFor(x => x.File.FileName)
                .Must(PastPaperUploadRules.HasPdfExtension)
                .WithMessage("Only PDF files (.pdf) are accepted.");

            RuleFor(x => x.File)
                .Must(HasPdfSignature)
                .WithMessage("The file is not a valid PDF document.")
                .When(x => x.File.Length > 0);

            RuleFor(x => x)
                .Must(x => PastPaperUploadRules.ResolveFileName(x.FileName, x.File.FileName).Length > 0)
                .OverridePropertyName(nameof(UploadPastPaperRequest.FileName))
                .WithMessage("The file name is empty or contains no valid characters.");
        });

        RuleFor(x => x.Subject)
            .NotEmpty()
            .WithMessage("A subject is required.")
            .Must(subject => PastPaperKeyParser.Subjects.Contains(subject.Trim(), StringComparer.OrdinalIgnoreCase))
            .WithMessage("The subject is not a recognised past paper subject.")
            .When(x => !string.IsNullOrWhiteSpace(x.Subject), ApplyConditionTo.CurrentValidator);

        RuleFor(x => x.Year)
            .Must(year => year >= PastPaperUploadRules.MinYear
                          && year <= PastPaperUploadRules.MaxYear(timeProvider.GetUtcNow()))
            .WithMessage("The year is outside the supported range.");

        RuleFor(x => x.Session)
            .IsInEnum()
            .WithMessage("The examination session is not valid.");

        RuleFor(x => x.FileName)
            .MaximumLength(PastPaperUploadRules.MaxFileNameLength)
            .When(x => !string.IsNullOrEmpty(x.FileName));

    }

    /// <summary>
    /// Reads the first bytes of the upload and checks the PDF signature, without trusting the client
    /// supplied content type. Synchronous because ASP.NET automatic validation cannot run async rules;
    /// the form is fully buffered before binding, so this read never blocks on the network.
    /// </summary>
    private static bool HasPdfSignature(IFormFile file)
    {
        Span<byte> header = stackalloc byte[PastPaperUploadRules.SignatureLength];
        using var stream = file.OpenReadStream();
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return PastPaperUploadRules.HasPdfSignature(header[..read]);
    }
}
