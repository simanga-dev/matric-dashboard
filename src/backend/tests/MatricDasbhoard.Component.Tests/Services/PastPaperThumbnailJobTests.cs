using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Infrastructure.Features.Jobs;
using MatricDasbhoard.Infrastructure.Features.Jobs.Extensions;
using MatricDasbhoard.Infrastructure.Features.Jobs.RecurringJobs;
using MatricDasbhoard.Infrastructure.Features.Jobs.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>Hangfire wiring for thumbnail generation: one-off job retries, the backfill job, and the queue.</summary>
public class PastPaperThumbnailJobTests
{
    private const string PaperKey = "exam_papers/2025 November NSC Examination Papers/Mathematics/Maths P1.pdf";

    private readonly IPastPaperThumbnailService _thumbnails = Substitute.For<IPastPaperThumbnailService>();

    private PastPaperThumbnailJob CreateJob() =>
        new(_thumbnails, NullLogger<PastPaperThumbnailJob>.Instance);

    [Fact]
    public async Task Job_Success_DoesNotForceRegeneration()
    {
        _thumbnails.GenerateAsync(PaperKey, false, Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperThumbnailOutcome>.Success(PastPaperThumbnailOutcome.Generated));

        await CreateJob().ExecuteAsync(PaperKey, CancellationToken.None);

        await _thumbnails.Received(1).GenerateAsync(PaperKey, false, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ErrorType.Validation)]
    [InlineData(ErrorType.NotFound)]
    public async Task Job_PermanentFailure_CompletesWithoutThrowingSoItIsNotRetried(ErrorType errorType)
    {
        _thumbnails.GenerateAsync(PaperKey, false, Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperThumbnailOutcome>.Failure(ErrorMessages.PastPapers.ThumbnailRenderFailed, errorType));

        var exception = await Record.ExceptionAsync(() => CreateJob().ExecuteAsync(PaperKey, CancellationToken.None));

        Assert.Null(exception);
    }

    [Fact]
    public async Task Job_TransientFailure_ThrowsSoHangfireRetries()
    {
        _thumbnails.GenerateAsync(PaperKey, false, Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperThumbnailOutcome>.Failure(
                ErrorMessages.PastPapers.ThumbnailStorageFailed, ErrorType.ServiceUnavailable));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateJob().ExecuteAsync(PaperKey, CancellationToken.None));
    }

    [Fact]
    public void Job_HasBoundedAutomaticRetry()
    {
        var method = typeof(PastPaperThumbnailJob).GetMethod(nameof(PastPaperThumbnailJob.ExecuteAsync));
        Assert.NotNull(method);
        var retry = Assert.Single(method.GetCustomAttributes(typeof(AutomaticRetryAttribute), false)
            .Cast<AutomaticRetryAttribute>());

        Assert.Equal(PastPaperThumbnailJob.RetryAttempts, retry.Attempts);
        Assert.InRange(retry.Attempts, 1, 5);
        Assert.Equal(AttemptsExceededAction.Fail, retry.OnAttemptsExceeded);
    }

    [Fact]
    public void Job_RunsOnTheDedicatedThumbnailQueue()
    {
        var method = typeof(PastPaperThumbnailJob).GetMethod(nameof(PastPaperThumbnailJob.ExecuteAsync));
        Assert.NotNull(method);

        var queue = Assert.Single(method.GetCustomAttributes(typeof(QueueAttribute), false).Cast<QueueAttribute>());
        Assert.Equal(PastPaperThumbnailJob.QueueName, queue.Queue);
    }

    [Fact]
    public void Queue_EnqueuesThumbnailJobForKey()
    {
        var client = Substitute.For<IBackgroundJobClient>();
        client.Create(Arg.Any<Job>(), Arg.Any<IState>()).Returns("42");
        var queue = new HangfirePastPaperThumbnailQueue(client, NullLogger<HangfirePastPaperThumbnailQueue>.Instance);

        queue.Enqueue(PaperKey);

        client.Received(1).Create(
            Arg.Is<Job>(j => j.Type == typeof(PastPaperThumbnailJob)
                && j.Method.Name == nameof(PastPaperThumbnailJob.ExecuteAsync)
                && (string)j.Args[0] == PaperKey),
            Arg.Any<EnqueuedState>());
    }

    [Fact]
    public async Task BackfillJob_RunsDailyAndPassesTheShutdownToken()
    {
        using var stopping = new CancellationTokenSource();
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStopping.Returns(stopping.Token);
        _thumbnails.BackfillMissingAsync(Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperThumbnailBackfillOutput>.Success(new PastPaperThumbnailBackfillOutput(1, 2, 0, false)));
        var job = new PastPaperThumbnailBackfillJob(
            _thumbnails, lifetime, NullLogger<PastPaperThumbnailBackfillJob>.Instance);

        await job.ExecuteAsync();

        Assert.Equal("past-paper-thumbnail-backfill", job.JobId);
        Assert.Equal("30 3 * * *", job.CronExpression);
        await _thumbnails.Received(1).BackfillMissingAsync(stopping.Token);
    }

    [Fact]
    public void BackfillJob_IsRegisteredThroughTheNoRetryEntryPoint()
    {
        var backfill = new PastPaperThumbnailBackfillJob(
            _thumbnails, Substitute.For<IHostApplicationLifetime>(), NullLogger<PastPaperThumbnailBackfillJob>.Instance);
        var jobManager = Substitute.For<IRecurringJobManager>();

        ApplicationBuilderExtensions.AddOrUpdateRecurringJob(jobManager, backfill.JobId, backfill.CronExpression, [backfill]);

        Assert.True(ApplicationBuilderExtensions.DisablesRetries(backfill));
        jobManager.Received(1).AddOrUpdate(
            backfill.JobId,
            Arg.Is<Job>(j => j.Method.Name == nameof(ApplicationBuilderExtensions.ExecuteJobWithoutRetryAsync)),
            backfill.CronExpression,
            Arg.Any<RecurringJobOptions>());
    }

    [Fact]
    public void NoRetryEntryPoint_HasZeroAutomaticRetries()
    {
        var method = typeof(ApplicationBuilderExtensions).GetMethod(
            nameof(ApplicationBuilderExtensions.ExecuteJobWithoutRetryAsync));
        Assert.NotNull(method);

        var retry = Assert.Single(method.GetCustomAttributes(typeof(AutomaticRetryAttribute), false)
            .Cast<AutomaticRetryAttribute>());
        Assert.Equal(0, retry.Attempts);
    }

    [Fact]
    public void OtherRecurringJobs_KeepTheRetryingEntryPoint()
    {
        var other = Substitute.For<IRecurringJobDefinition>();
        other.JobId.Returns("other");
        var jobManager = Substitute.For<IRecurringJobManager>();

        ApplicationBuilderExtensions.AddOrUpdateRecurringJob(jobManager, "other", "0 * * * *", [other]);

        Assert.False(ApplicationBuilderExtensions.DisablesRetries(other));
        jobManager.Received(1).AddOrUpdate(
            "other",
            Arg.Is<Job>(j => j.Method.Name == nameof(ApplicationBuilderExtensions.ExecuteJobAsync)),
            "0 * * * *",
            Arg.Any<RecurringJobOptions>());
    }

    [Theory]
    [InlineData(true, typeof(HangfirePastPaperThumbnailQueue))]
    [InlineData(false, typeof(DisabledPastPaperThumbnailQueue))]
    public void AddJobScheduling_RegistersQueueMatchingSchedulingSetting(bool enabled, Type expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JobScheduling:Enabled"] = enabled ? "true" : "false",
                ["ConnectionStrings:Database"] = "Host=localhost;Database=unused"
            })
            .Build();
        var services = new ServiceCollection();

        services.AddJobScheduling(configuration);

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPastPaperThumbnailQueue));
        Assert.Equal(expected, descriptor.ImplementationType);
    }

    [Fact]
    public async Task BackfillJob_ListingFailure_DoesNotThrow()
    {
        _thumbnails.BackfillMissingAsync(Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperThumbnailBackfillOutput>.Failure(
                ErrorMessages.PastPapers.CatalogUnavailable, ErrorType.ServiceUnavailable));
        var job = new PastPaperThumbnailBackfillJob(
            _thumbnails, Substitute.For<IHostApplicationLifetime>(), NullLogger<PastPaperThumbnailBackfillJob>.Instance);

        var exception = await Record.ExceptionAsync(job.ExecuteAsync);

        Assert.Null(exception);
    }
}
