using System.ComponentModel.DataAnnotations;
using MatricDasbhoard.WebApi.Options;

namespace MatricDasbhoard.Api.Tests.Validation;

public class RateLimitingOptionsValidationTests
{
    private static List<ValidationResult> Validate(object instance)
    {
        var context = new ValidationContext(instance);
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(instance, context, results, validateAllProperties: true);
        return results;
    }

    #region PermitLimit

    [Theory]
    [InlineData(1)]
    [InlineData(120)]
    [InlineData(10000)]
    public void PermitLimit_ValidRange_NoErrors(int limit)
    {
        var options = new RateLimitingOptions.GlobalLimitOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1)
        };

        var results = Validate(options);

        Assert.DoesNotContain(results, r => r.MemberNames.Contains(nameof(RateLimitingOptions.GlobalLimitOptions.PermitLimit)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10001)]
    public void PermitLimit_OutOfRange_ReturnsError(int limit)
    {
        var options = new RateLimitingOptions.GlobalLimitOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1)
        };

        var results = Validate(options);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(RateLimitingOptions.GlobalLimitOptions.PermitLimit)));
    }

    #endregion

    #region Window

    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    [InlineData(3600)]
    public void Window_Positive_NoErrors(int seconds)
    {
        var options = new RateLimitingOptions.GlobalLimitOptions
        {
            PermitLimit = 100,
            Window = TimeSpan.FromSeconds(seconds)
        };

        var results = Validate(options);

        Assert.DoesNotContain(results, r => r.MemberNames.Contains(nameof(RateLimitingOptions.GlobalLimitOptions.Window)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Window_ZeroOrNegative_ReturnsError(int seconds)
    {
        var options = new RateLimitingOptions.GlobalLimitOptions
        {
            PermitLimit = 100,
            Window = TimeSpan.FromSeconds(seconds)
        };

        var results = Validate(options);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(RateLimitingOptions.GlobalLimitOptions.Window)));
    }

    #endregion

    #region QueueLimit

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(500)]
    [InlineData(1000)]
    public void QueueLimit_ValidRange_NoErrors(int limit)
    {
        var options = new RateLimitingOptions.GlobalLimitOptions
        {
            PermitLimit = 100,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = limit
        };

        var results = Validate(options);

        Assert.DoesNotContain(results, r => r.MemberNames.Contains(nameof(RateLimitingOptions.GlobalLimitOptions.QueueLimit)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1001)]
    public void QueueLimit_OutOfRange_ReturnsError(int limit)
    {
        var options = new RateLimitingOptions.GlobalLimitOptions
        {
            PermitLimit = 100,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = limit
        };

        var results = Validate(options);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(RateLimitingOptions.GlobalLimitOptions.QueueLimit)));
    }

    #endregion

    #region Defaults

    [Fact]
    public void GlobalLimitOptions_DefaultValues_Valid()
    {
        var options = new RateLimitingOptions.GlobalLimitOptions();

        var results = Validate(options);

        Assert.Empty(results);
    }

    [Fact]
    public void RegistrationLimitOptions_DefaultValues_Valid()
    {
        var options = new RateLimitingOptions.RegistrationLimitOptions();

        var results = Validate(options);

        Assert.Empty(results);
    }

    [Fact]
    public void AuthLimitOptions_DefaultValues_Valid()
    {
        var options = new RateLimitingOptions.AuthLimitOptions();

        var results = Validate(options);

        Assert.Empty(results);
    }

    [Fact]
    public void SensitiveLimitOptions_DefaultValues_Valid()
    {
        var options = new RateLimitingOptions.SensitiveLimitOptions();

        var results = Validate(options);

        Assert.Empty(results);
    }

    [Fact]
    public void AdminMutationsLimitOptions_DefaultValues_Valid()
    {
        var options = new RateLimitingOptions.AdminMutationsLimitOptions();

        var results = Validate(options);

        Assert.Empty(results);
    }

    [Fact]
    public void PastPaperUploadsLimitOptions_DefaultValues_Valid()
    {
        var options = new RateLimitingOptions.PastPaperUploadsLimitOptions();

        var results = Validate(options);

        Assert.Empty(results);
        Assert.Equal(2, options.ConcurrentUploadLimit);
        Assert.Equal(10, options.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), options.Window);
    }

    #endregion

    [Theory]
    [InlineData(500, 1, true)]
    [InlineData(0, 1, false)]
    [InlineData(500, 0, false)]
    [InlineData(500, 11, false)]
    public void PastPaperAsk_GlobalCeilingAndConcurrency_AreRangeChecked(int globalPerDay, int concurrent, bool valid)
    {
        var options = new RateLimitingOptions.PastPaperAskLimitOptions
        {
            GlobalPermitsPerDay = globalPerDay,
            ConcurrentRequestLimit = concurrent
        };

        Assert.Equal(valid, Validate(options).Count == 0);
    }

    [Fact]
    public void PastPaperAsk_Defaults_AreStrict()
    {
        var options = new RateLimitingOptions.PastPaperAskLimitOptions();

        Assert.Equal(5, options.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(5), options.Window);
        Assert.Equal(500, options.GlobalPermitsPerDay);
        Assert.Equal(1, options.ConcurrentRequestLimit);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(0, false)]
    [InlineData(1001, false)]
    public void PastPaperSearch_GlobalConcurrentLimit_IsRangeChecked(int limit, bool valid)
    {
        var options = new RateLimitingOptions.PastPaperSearchLimitOptions { GlobalConcurrentLimit = limit };

        Assert.Equal(valid, Validate(options).Count == 0);
        Assert.Equal(6, new RateLimitingOptions.PastPaperSearchLimitOptions().GlobalConcurrentLimit);
    }
}
