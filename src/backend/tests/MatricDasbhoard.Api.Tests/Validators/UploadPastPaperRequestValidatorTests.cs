using System.Text;
using FluentValidation.TestHelper;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.WebApi.Features.PastPapers.Dtos.UploadPastPaper;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;

namespace MatricDasbhoard.Api.Tests.Validators;

public class UploadPastPaperRequestValidatorTests
{
    private static readonly byte[] PdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\n%test\n");

    private readonly UploadPastPaperRequestValidator _validator =
        new(new FakeTimeProvider(new DateTimeOffset(2026, 11, 14, 0, 0, 0, TimeSpan.Zero)));

    private static FormFile File(byte[] content, string fileName = "Mathematics P1.pdf") =>
        new(new MemoryStream(content), 0, content.Length, "File", fileName);

    private static UploadPastPaperRequest Valid(
        IFormFile? file = null, string subject = "Mathematics", int year = 2025,
        PastPaperSession session = PastPaperSession.November, string? fileName = null) => new()
        {
            File = file ?? File(PdfBytes),
            Subject = subject,
            Year = year,
            Session = session,
            FileName = fileName
        };

    [Fact]
    public async Task ValidRequest_ShouldPass() =>
        (await _validator.TestValidateAsync(Valid())).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public async Task SubjectIsCaseInsensitive_ShouldPass() =>
        (await _validator.TestValidateAsync(Valid(subject: "physical sciences"))).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public async Task EmptyFile_ShouldFail() =>
        (await _validator.TestValidateAsync(Valid(file: File([]))))
            .ShouldHaveValidationErrorFor("File.Length");

    [Fact]
    public async Task FileTooLarge_ShouldFail()
    {
        var file = Substitute.For<IFormFile>();
        file.Length.Returns(PastPaperUploadRules.MaxFileSizeBytes + 1);
        file.FileName.Returns("Mathematics P1.pdf");
        file.OpenReadStream().Returns(_ => new MemoryStream(PdfBytes));

        (await _validator.TestValidateAsync(Valid(file: file))).ShouldHaveValidationErrorFor("File.Length");
    }

    [Theory]
    [InlineData("Mathematics P1.docx")]
    [InlineData("Mathematics P1.pdf.exe")]
    [InlineData("Mathematics P1")]
    public async Task NonPdfExtension_ShouldFail(string fileName) =>
        (await _validator.TestValidateAsync(Valid(file: File(PdfBytes, fileName))))
            .ShouldHaveValidationErrorFor("File.FileName");

    [Fact]
    public async Task PdfExtensionWithoutPdfSignature_ShouldFail() =>
        (await _validator.TestValidateAsync(Valid(file: File(Encoding.ASCII.GetBytes("PK\u0003\u0004 zip")))))
            .ShouldHaveValidationErrorFor(x => x.File)
            .WithErrorMessage("The file is not a valid PDF document.");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Astrology")]
    public async Task InvalidSubject_ShouldFail(string subject) =>
        (await _validator.TestValidateAsync(Valid(subject: subject))).ShouldHaveValidationErrorFor(x => x.Subject);

    [Theory]
    [InlineData(0)]
    [InlineData(1999)]
    [InlineData(2028)]
    public async Task InvalidYear_ShouldFail(int year) =>
        (await _validator.TestValidateAsync(Valid(year: year))).ShouldHaveValidationErrorFor(x => x.Year);

    [Theory]
    [InlineData(2000)]
    [InlineData(2027)]
    public async Task BoundaryYear_ShouldPass(int year) =>
        (await _validator.TestValidateAsync(Valid(year: year))).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public async Task UndefinedSession_ShouldFail() =>
        (await _validator.TestValidateAsync(Valid(session: (PastPaperSession)99)))
            .ShouldHaveValidationErrorFor(x => x.Session);

    [Fact]
    public async Task FileNameTooLong_ShouldFail() =>
        (await _validator.TestValidateAsync(Valid(fileName: new string('a', PastPaperUploadRules.MaxFileNameLength + 1))))
            .ShouldHaveValidationErrorFor(x => x.FileName);

    [Theory]
    [InlineData("///")]
    [InlineData("‮​")]
    [InlineData("...")]
    public async Task FileNameEmptyAfterSanitizing_ShouldFail(string fileName) =>
        (await _validator.TestValidateAsync(Valid(fileName: fileName))).ShouldHaveValidationErrorFor(x => x.FileName);

    [Fact]
    public async Task UploadedNameEmptyAfterSanitizing_ShouldFail() =>
        (await _validator.TestValidateAsync(Valid(file: File(PdfBytes, "<>.pdf"))))
            .ShouldHaveValidationErrorFor(x => x.FileName);
}
