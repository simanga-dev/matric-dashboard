using System.Net;
using System.Net.Http.Json;
using System.Threading.RateLimiting;
using MatricDasbhoard.Api.Tests.Fixtures;
using MatricDasbhoard.Application.Features.Authentication.Dtos;
using MatricDasbhoard.Application.Features.Chat.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Identity.Constants;
using MatricDasbhoard.Shared;
using MatricDasbhoard.WebApi.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MatricDasbhoard.Api.Tests.Controllers;

/// <summary>
/// The past-paper-ask policy with tight limits: the global daily ceiling is shared across users and each user
/// may have one question in flight.
/// </summary>
public class PastPaperAskRateLimitTests : IClassFixture<CustomWebApplicationFactory>
{
    private const string Url = "/api/v1/past-papers/ask";

    private readonly CustomWebApplicationFactory _factory;

    public PastPaperAskRateLimitTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        factory.ResetMocks();
        factory.ChatCompletionService.IsConfigured.Returns(true);
        factory.UserService.GetCurrentUserAsync(Arg.Any<CancellationToken>()).Returns(Result<UserOutput>.Success(
            new UserOutput(Guid.NewGuid(), "u@example.com", null, null, null, null, false, [], [], IsEmailConfirmed: true)));
        var paper = new PastPaperOutput(new string('a', 32), "Maths P1", "Mathematics", 2024, PastPaperSession.November,
            12, 1, PastPaperKind.QuestionPaper, PastPaperLanguage.English, null, "pdf", 1, null);
        factory.PastPaperSearchService.RetrieveSourcesAsync(Arg.Any<string>(), Arg.Any<PastPaperFilterInput>(),
                Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<PastPaperSourceChunk>>.Success([new PastPaperSourceChunk(paper, 1, "text")]));
    }

    private WebApplicationFactory<Program> WithLimits(int globalPerDay, int perUser = 100) =>
        _factory.WithWebHostBuilder(builder => builder
            .UseSetting("RateLimiting:PastPaperAsk:GlobalPermitsPerDay", globalPerDay.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .UseSetting("RateLimiting:PastPaperAsk:PermitLimit", perUser.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .UseSetting("RateLimiting:PastPaperAsk:ConcurrentRequestLimit", "1"));

    private static async Task<HttpResponseMessage> AskAsync(HttpClient client, string email)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = JsonContent.Create(new { question = "What is a derivative?" })
        };
        request.Headers.TryAddWithoutValidation("Authorization",
            $"Test email={email} permissions={AppPermissions.PastPapers.Ask}");
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task GlobalDailyCeiling_IsSharedAcrossUsers()
    {
        _factory.ChatCompletionService.CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>())
            .Returns(Result<string>.Success("Answer [1]."));
        await using var app = WithLimits(globalPerDay: 2);
        using var client = app.CreateClient();

        using var first = await AskAsync(client, "a@example.com");
        using var second = await AskAsync(client, "b@example.com");
        using var third = await AskAsync(client, "c@example.com");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal("application/problem+json", third.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task SameUser_OneQuestionInFlight()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<Result<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _factory.ChatCompletionService.CompleteAsync(Arg.Any<IReadOnlyList<ChatMessage>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                started.TrySetResult();
                return release.Task;
            });
        await using var app = WithLimits(globalPerDay: 100);
        using var client = app.CreateClient();
        try
        {
            var slow = AskAsync(client, "same@example.com");
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var concurrent = await AskAsync(client, "same@example.com").WaitAsync(TimeSpan.FromSeconds(10));
            release.SetResult(Result<string>.Success("Answer [1]."));
            using var slowResponse = await slow.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(HttpStatusCode.TooManyRequests, concurrent.StatusCode);
            Assert.Equal(HttpStatusCode.OK, slowResponse.StatusCode);
        }
        finally
        {
            // Never leave a request blocked, or disposing the host would wait for it forever.
            release.TrySetResult(Result<string>.Success("Answer [1]."));
        }
    }

    [Fact]
    public void SharedRateLimiter_DisposingTheWrapperLeavesTheSharedLimiterUsable()
    {
        using var shared = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = 2, Window = TimeSpan.FromDays(1), QueueLimit = 0
        });
        var wrapper = new SharedRateLimiter(shared);
        using (wrapper.AttemptAcquire())
        {
        }

        wrapper.Dispose();

        using var lease = shared.AttemptAcquire();
        Assert.True(lease.IsAcquired);
        using var exhausted = shared.AttemptAcquire();
        Assert.False(exhausted.IsAcquired);
    }
}
