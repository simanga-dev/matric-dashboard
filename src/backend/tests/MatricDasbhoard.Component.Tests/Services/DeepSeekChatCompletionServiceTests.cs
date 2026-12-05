using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;
using MatricDasbhoard.Application.Features.Chat.Dtos;
using MatricDasbhoard.Application.Features.Chat.Enums;
using MatricDasbhoard.Component.Tests.Fixtures;
using MatricDasbhoard.Infrastructure.Features.Chat.Options;
using MatricDasbhoard.Infrastructure.Features.Chat.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>The DeepSeek client against a fake HTTP handler: request shape and every failure mapping.</summary>
public class DeepSeekChatCompletionServiceTests
{
    private const string ApiKey = "sk-test-secret-key";

    private static readonly IReadOnlyList<ChatMessage> Messages =
    [
        new(ChatRole.System, "rules"),
        new(ChatRole.User, "question")
    ];

    private static DeepSeekChatCompletionService Create(HttpMessageHandler handler, string apiKey = ApiKey,
        int timeoutSeconds = 30, ILogger<DeepSeekChatCompletionService>? logger = null, bool enabled = true) =>
        new(new HttpClient(handler), Options.Create(new DeepSeekOptions
        {
            Enabled = enabled,
            ApiKey = apiKey,
            BaseUrl = "https://api.deepseek.test/",
            Model = "deepseek-chat",
            TimeoutSeconds = timeoutSeconds,
            MaxTokens = 512
        }), TimeProvider.System, logger ?? NullLogger<DeepSeekChatCompletionService>.Instance);

    private static object Reply(string? content) => new { choices = new[] { new { message = new { role = "assistant", content } } } };

    [Fact]
    public async Task Complete_Success_PostsOpenAiCompatibleRequestAndReturnsContent()
    {
        var handler = new MockHttpMessageHandler().WithJsonResponse(Reply("  Energy is conserved [1].  "));

        var result = await Create(handler).CompleteAsync(Messages, CancellationToken.None);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("Energy is conserved [1].", result.Value);
        var request = Assert.Single(handler.SentRequests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.deepseek.test/chat/completions", request.RequestUri?.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal(ApiKey, request.Headers.Authorization?.Parameter);

        using var body = JsonDocument.Parse(handler.CapturedBodies[0] ?? "{}");
        Assert.Equal("deepseek-chat", body.RootElement.GetProperty("model").GetString());
        Assert.Equal(512, body.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.False(body.RootElement.GetProperty("stream").GetBoolean());
        var messages = body.RootElement.GetProperty("messages");
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal("question", messages[1].GetProperty("content").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.PaymentRequired)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Complete_ErrorStatus_ReturnsServiceUnavailableWithoutRetry(HttpStatusCode status)
    {
        var handler = new MockHttpMessageHandler().WithStatusCode(status);

        var result = await Create(handler).CompleteAsync(Messages, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.AskUnavailable, result.Error);
        Assert.Single(handler.SentRequests);
    }

    [Fact]
    public async Task Complete_Timeout_ReturnsServiceUnavailable()
    {
        var result = await Create(new HangingHandler(), timeoutSeconds: 1).CompleteAsync(Messages, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
    }

    [Fact]
    public async Task Complete_CallerCancels_Throws()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Create(new HangingHandler()).CompleteAsync(Messages, cts.Token));
    }

    [Fact]
    public async Task Complete_NetworkError_ReturnsServiceUnavailable()
    {
        var result = await Create(new ThrowingHandler()).CompleteAsync(Messages, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
    }

    [Theory]
    [InlineData("{\"choices\":[]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"   \"}}]}")]
    [InlineData("not json")]
    public async Task Complete_EmptyOrMalformedReply_ReturnsServiceUnavailable(string json)
    {
        var handler = new RawHandler(json);

        var result = await Create(handler).CompleteAsync(Messages, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
    }

    [Fact]
    public async Task Complete_Unconfigured_DoesNotCallProvider()
    {
        var handler = new MockHttpMessageHandler();
        var sut = Create(handler, apiKey: " ");

        var result = await sut.CompleteAsync(Messages, CancellationToken.None);

        Assert.False(sut.IsConfigured);
        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.AskNotConfigured, result.Error);
        Assert.Empty(handler.SentRequests);
    }

    [Fact]
    public async Task Complete_KillSwitchOff_DoesNotCallProviderEvenWithKey()
    {
        var handler = new MockHttpMessageHandler();
        var sut = Create(handler, enabled: false);

        var result = await sut.CompleteAsync(Messages, CancellationToken.None);

        Assert.False(sut.IsConfigured);
        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.AskNotConfigured, result.Error);
        Assert.Empty(handler.SentRequests);
    }

    [Fact]
    public async Task Complete_NeverLogsKeyOrPrompt()
    {
        var logger = new RecordingLogger();
        var handler = new MockHttpMessageHandler().WithStatusCode(HttpStatusCode.Unauthorized).WithJsonResponse(Reply("answer text"));
        var sut = Create(handler, logger: logger);

        await sut.CompleteAsync(Messages, CancellationToken.None);
        await sut.CompleteAsync(Messages, CancellationToken.None);

        Assert.NotEmpty(logger.Messages);
        Assert.All(logger.Messages, m =>
        {
            Assert.DoesNotContain(ApiKey, m, StringComparison.Ordinal);
            Assert.DoesNotContain("question", m, StringComparison.Ordinal);
            Assert.DoesNotContain("answer text", m, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("https://api.deepseek.com", true)]
    [InlineData("http://localhost:8080", true)]
    [InlineData("http://api.deepseek.com", false)]
    [InlineData("https://user:pass@api.deepseek.com", false)]
    [InlineData("https://api.deepseek.com/?key=1", false)]
    [InlineData("not a url", false)]
    public void Options_BaseUrlMustBeHttpsWithoutCredentials(string baseUrl, bool valid)
    {
        var options = new DeepSeekOptions { BaseUrl = baseUrl };
        var results = new List<ValidationResult>();

        var ok = Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);

        Assert.Equal(valid, ok);
    }

    [Fact]
    public void Options_EmptyApiKeyIsValidButUnconfigured()
    {
        var options = new DeepSeekOptions();

        Assert.True(Validator.TryValidateObject(options, new ValidationContext(options), [], validateAllProperties: true));
        Assert.False(options.IsConfigured);
        Assert.True(options.Enabled);
        Assert.True(new DeepSeekOptions { ApiKey = "k" }.IsConfigured);
        Assert.False(new DeepSeekOptions { ApiKey = "k", Enabled = false }.IsConfigured);
        Assert.Equal("https://api.deepseek.com/chat/completions", options.ChatCompletionsUri().ToString());
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException(HttpRequestError.ConnectionError, "connection refused");
    }

    private sealed class RawHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
    }

    private sealed class RecordingLogger : ILogger<DeepSeekChatCompletionService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception) + exception);
    }
}
