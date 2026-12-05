using System.Net;
using MatricDasbhoard.Api.Tests.Fixtures;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Shared;
using Microsoft.AspNetCore.Hosting;

namespace MatricDasbhoard.Api.Tests.Controllers;

/// <summary>The past-paper-search policy's shared concurrency limit.</summary>
public class PastPaperSearchRateLimitTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public PastPaperSearchRateLimitTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        factory.ResetMocks();
    }

    [Fact]
    public async Task GlobalConcurrencyLimit_RejectsSearchesBeyondTheLimit()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<Result<PastPaperSearchOutput>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _factory.PastPaperSearchService.SearchAsync(Arg.Any<SearchPastPapersInput>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                started.TrySetResult();
                return release.Task;
            });
        await using var app = _factory.WithWebHostBuilder(builder => builder
            .UseSetting("RateLimiting:PastPaperSearch:GlobalConcurrentLimit", "1"));
        using var client = app.CreateClient();

        try
        {
            var slow = client.GetAsync("/api/v1/past-papers/search?q=energy");
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var rejected = await client.GetAsync("/api/v1/past-papers/search?q=motion").WaitAsync(TimeSpan.FromSeconds(10));
            release.SetResult(Result<PastPaperSearchOutput>.Success(new PastPaperSearchOutput([], 0, 1, 10)));
            using var completed = await slow.WaitAsync(TimeSpan.FromSeconds(10));
            using var afterwards = await client.GetAsync("/api/v1/past-papers/search?q=force").WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
            Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
            Assert.Equal(HttpStatusCode.OK, afterwards.StatusCode);
        }
        finally
        {
            release.TrySetResult(Result<PastPaperSearchOutput>.Success(new PastPaperSearchOutput([], 0, 1, 10)));
        }
    }
}
