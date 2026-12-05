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

/// <summary>Hangfire wiring for text indexing: one-off job retries, the backfill job, and the queue.</summary>
public class PastPaperIndexJobTests
{
    private const string PaperKey = "exam_papers/2025 November NSC Examination Papers/Mathematics/Maths P1.pdf";

    private readonly IPastPaperIndexService _index = Substitute.For<IPastPaperIndexService>();

    private PastPaperIndexJob CreateJob() => new(_index, NullLogger<PastPaperIndexJob>.Instance);

    [Fact]
    public async Task Job_Success_DoesNotForceReindex()
    {
        _index.IndexAsync(PaperKey, false, Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperIndexOutcome>.Success(PastPaperIndexOutcome.Indexed));

        await CreateJob().ExecuteAsync(PaperKey, CancellationToken.None);

        await _index.Received(1).IndexAsync(PaperKey, false, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ErrorType.Validation)]
    [InlineData(ErrorType.NotFound)]
    public async Task Job_PermanentFailure_CompletesWithoutThrowing(ErrorType errorType)
    {
        _index.IndexAsync(PaperKey, false, Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperIndexOutcome>.Failure(ErrorMessages.PastPapers.TextExtractionFailed, errorType));

        Assert.Null(await Record.ExceptionAsync(() => CreateJob().ExecuteAsync(PaperKey, CancellationToken.None)));
    }

    [Fact]
    public async Task Job_TransientFailure_ThrowsSoHangfireRetries()
    {
        _index.IndexAsync(PaperKey, false, Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperIndexOutcome>.Failure(
                ErrorMessages.PastPapers.TextExtractionUnavailable, ErrorType.ServiceUnavailable));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateJob().ExecuteAsync(PaperKey, CancellationToken.None));
    }

    [Fact]
    public void Job_RunsOnTheSingleWorkerPdfQueueWithBoundedRetry()
    {
        var method = typeof(PastPaperIndexJob).GetMethod(nameof(PastPaperIndexJob.ExecuteAsync));
        Assert.NotNull(method);

        var queue = Assert.Single(method.GetCustomAttributes(typeof(QueueAttribute), false).Cast<QueueAttribute>());
        var retry = Assert.Single(method.GetCustomAttributes(typeof(AutomaticRetryAttribute), false)
            .Cast<AutomaticRetryAttribute>());
        Assert.Equal(PastPaperThumbnailJob.QueueName, queue.Queue);
        Assert.InRange(retry.Attempts, 1, 5);
        Assert.Equal(AttemptsExceededAction.Fail, retry.OnAttemptsExceeded);
    }

    [Fact]
    public void Queue_EnqueuesIndexJobForKey()
    {
        var client = Substitute.For<IBackgroundJobClient>();
        client.Create(Arg.Any<Job>(), Arg.Any<IState>()).Returns("7");
        var queue = new HangfirePastPaperIndexQueue(client, NullLogger<HangfirePastPaperIndexQueue>.Instance);

        queue.Enqueue(PaperKey);

        client.Received(1).Create(
            Arg.Is<Job>(j => j.Type == typeof(PastPaperIndexJob) && (string)j.Args[0] == PaperKey),
            Arg.Any<EnqueuedState>());
    }

    [Fact]
    public async Task BackfillJob_RunsHourlyWithBoundedBatchAndShutdownToken()
    {
        using var stopping = new CancellationTokenSource();
        var lifetime = Substitute.For<IHostApplicationLifetime>();
        lifetime.ApplicationStopping.Returns(stopping.Token);
        _index.BackfillAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperIndexBackfillOutput>.Success(new PastPaperIndexBackfillOutput(1, 2, 0, 0, 0, false)));
        var job = new PastPaperIndexBackfillJob(_index, lifetime, NullLogger<PastPaperIndexBackfillJob>.Instance);

        await job.ExecuteAsync();

        Assert.Equal("past-paper-index-backfill", job.JobId);
        Assert.Equal("15 * * * *", job.CronExpression);
        Assert.True(ApplicationBuilderExtensions.DisablesRetries(job));
        await _index.Received(1).BackfillAsync(PastPaperIndexBackfillJob.BatchSize, stopping.Token);
    }

    [Fact]
    public async Task BackfillJob_Failure_DoesNotThrow()
    {
        _index.BackfillAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Result<PastPaperIndexBackfillOutput>.Failure(
                ErrorMessages.PastPapers.CatalogUnavailable, ErrorType.ServiceUnavailable));
        var job = new PastPaperIndexBackfillJob(
            _index, Substitute.For<IHostApplicationLifetime>(), NullLogger<PastPaperIndexBackfillJob>.Instance);

        Assert.Null(await Record.ExceptionAsync(job.ExecuteAsync));
    }

    [Theory]
    [InlineData(true, typeof(HangfirePastPaperIndexQueue))]
    [InlineData(false, typeof(DisabledPastPaperIndexQueue))]
    public void AddJobScheduling_RegistersIndexQueueMatchingSchedulingSetting(bool enabled, Type expected)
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

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPastPaperIndexQueue));
        Assert.Equal(expected, descriptor.ImplementationType);
    }
}
