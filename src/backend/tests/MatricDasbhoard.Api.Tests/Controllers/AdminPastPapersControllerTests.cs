using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatricDasbhoard.Api.Tests.Contracts;
using MatricDasbhoard.Api.Tests.Fixtures;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Identity.Constants;
using MatricDasbhoard.Shared;

namespace MatricDasbhoard.Api.Tests.Controllers;

/// <summary>Past paper upload endpoint through the full HTTP pipeline (auth, binding, validation, mapping).</summary>
public class AdminPastPapersControllerTests : IClassFixture<CustomWebApplicationFactory>, IDisposable
{
    private const string Url = "/api/v1/past-papers";
    private const string PaperId = "0123456789abcdef0123456789abcdef";
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n%test content\n");

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public AdminPastPapersControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        factory.ResetMocks();
        _client = factory.CreateClient();
    }

    public void Dispose() => _client.Dispose();

    private static MultipartFormDataContent Form(
        byte[]? file = null, string fileName = "Mathematics P1 Eng.pdf", string? subject = "Mathematics",
        string? year = "2025", string? session = "November", string? displayName = null)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(file ?? Pdf);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "File", fileName);
        AddField(form, "Subject", subject);
        AddField(form, "Year", year);
        AddField(form, "Session", session);
        AddField(form, "FileName", displayName);
        return form;
    }

    private static void AddField(MultipartFormDataContent form, string name, string? value)
    {
        if (value is not null)
        {
            form.Add(new StringContent(value), name);
        }
    }

    private async Task<HttpResponseMessage> PostAsync(MultipartFormDataContent form, string? authorization)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = form };
        if (authorization is not null)
        {
            request.Headers.Add("Authorization", authorization);
        }

        return await _client.SendAsync(request);
    }

    private void ReturnsUploaded() =>
        _factory.PastPaperAdminService.UploadAsync(Arg.Any<UploadPastPaperInput>(), Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperOutput>.Success(new PastPaperOutput(
                PaperId, "Mathematics P1 Eng Nov 2025", "Mathematics", 2025, PastPaperSession.November, 12, 1,
                PastPaperKind.QuestionPaper, PastPaperLanguage.English, null, "pdf", Pdf.Length, null)));

    private async Task AssertNotUploaded() =>
        await _factory.PastPaperAdminService.DidNotReceive()
            .UploadAsync(Arg.Any<UploadPastPaperInput>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task Upload_Anonymous_Returns401()
    {
        using var response = await PostAsync(Form(), authorization: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertNotUploaded();
    }

    [Fact]
    public async Task Upload_WithoutPermission_Returns403()
    {
        using var response = await PostAsync(Form(), TestAuth.User());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNotUploaded();
    }

    [Fact]
    public async Task Upload_WithOtherPermission_Returns403()
    {
        using var response = await PostAsync(Form(), TestAuth.WithPermissions(AppPermissions.SearchIndex.Manage));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertNotUploaded();
    }

    [Fact]
    public async Task Upload_WithPermission_Returns201WithPaperAndLocation()
    {
        ReturnsUploaded();

        using var response = await PostAsync(
            Form(displayName: "Mathematics P1 Eng"), TestAuth.WithPermissions("past_papers.manage"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/v1/past-papers/{PaperId}/file", response.Headers.Location?.OriginalString);
        var contract = await response.Content.ReadFromJsonAsync<PastPaperContract>();
        Assert.Equal(new PastPaperContract(PaperId, "Mathematics P1 Eng Nov 2025", "Mathematics", 2025, "November",
            12, 1, "QuestionPaper", "English", null, "pdf", Pdf.Length, null), contract);

        await _factory.PastPaperAdminService.Received(1).UploadAsync(
            Arg.Is<UploadPastPaperInput>(i =>
                i.ContentLength == Pdf.Length
                && i.UploadedFileName == "Mathematics P1 Eng.pdf"
                && i.Subject == "Mathematics"
                && i.Year == 2025
                && i.Session == PastPaperSession.November
                && i.FileName == "Mathematics P1 Eng"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_Superuser_Returns201()
    {
        ReturnsUploaded();

        using var response = await PostAsync(Form(), TestAuth.Superuser());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("MayJune", PastPaperSession.MayJune)]
    [InlineData("febmarch", PastPaperSession.FebMarch)]
    public async Task Upload_SessionBindsFromEnumName(string session, PastPaperSession expected)
    {
        ReturnsUploaded();

        using var response = await PostAsync(Form(session: session), TestAuth.WithPermissions(AppPermissions.PastPapers.Manage));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await _factory.PastPaperAdminService.Received(1).UploadAsync(
            Arg.Is<UploadPastPaperInput>(i => i.Session == expected), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_NonPdfContent_Returns400ProblemDetails()
    {
        using var response = await PostAsync(
            Form(file: Encoding.ASCII.GetBytes("PK\u0003\u0004 zip archive")),
            TestAuth.WithPermissions(AppPermissions.PastPapers.Manage));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await AssertNotUploaded();
    }

    [Fact]
    public async Task Upload_NonPdfExtension_Returns400()
    {
        using var response = await PostAsync(
            Form(fileName: "Mathematics P1.docx"), TestAuth.WithPermissions(AppPermissions.PastPapers.Manage));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNotUploaded();
    }

    [Theory]
    [InlineData(null, "2025", "November")]
    [InlineData("Astrology", "2025", "November")]
    [InlineData("Mathematics", null, "November")]
    [InlineData("Mathematics", "1999", "November")]
    [InlineData("Mathematics", "2025", null)]
    [InlineData("Mathematics", "2025", "Winter")]
    [InlineData("Mathematics", "twenty", "November")]
    public async Task Upload_InvalidFields_Returns400(string? subject, string? year, string? session)
    {
        using var response = await PostAsync(
            Form(subject: subject, year: year, session: session),
            TestAuth.WithPermissions(AppPermissions.PastPapers.Manage));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNotUploaded();
    }

    [Fact]
    public async Task Upload_MissingFile_Returns400()
    {
        var form = new MultipartFormDataContent();
        AddField(form, "Subject", "Mathematics");
        AddField(form, "Year", "2025");
        AddField(form, "Session", "November");

        using var response = await PostAsync(form, TestAuth.WithPermissions(AppPermissions.PastPapers.Manage));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNotUploaded();
    }

    [Fact]
    public async Task Upload_DuplicateKey_Returns409ProblemDetails()
    {
        _factory.PastPaperAdminService.UploadAsync(Arg.Any<UploadPastPaperInput>(), Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperOutput>.Failure(ErrorMessages.PastPapers.AlreadyExists, ErrorType.Conflict));

        using var response = await PostAsync(Form(), TestAuth.WithPermissions(AppPermissions.PastPapers.Manage));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        Assert.Equal(ErrorMessages.PastPapers.AlreadyExists, problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Upload_StorageUnavailable_Returns503()
    {
        _factory.PastPaperAdminService.UploadAsync(Arg.Any<UploadPastPaperInput>(), Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperOutput>.Failure(
                ErrorMessages.PastPapers.UploadFailed, ErrorType.ServiceUnavailable));

        using var response = await PostAsync(Form(), TestAuth.WithPermissions(AppPermissions.PastPapers.Manage));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
