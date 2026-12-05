using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using MatricDasbhoard.Infrastructure.Features.FileStorage.Options;
using MatricDasbhoard.Infrastructure.Features.FileStorage.Services;
using MatricDasbhoard.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>Conditional (create-only) streaming uploads against a substituted S3 client.</summary>
public class S3FileStorageServiceCreateTests
{
    private readonly IAmazonS3 _s3 = Substitute.For<IAmazonS3>();
    private readonly S3FileStorageService _sut;

    public S3FileStorageServiceCreateTests()
    {
        var options = Options.Create(new FileStorageOptions
        {
            Endpoint = "http://storage.test",
            AccessKey = "a",
            SecretKey = "s",
            BucketName = "bucket"
        });
        _sut = new S3FileStorageService(_s3, options, NullLogger<S3FileStorageService>.Instance);
    }

    private void PutThrows(HttpStatusCode status, string errorCode) =>
        _s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns<PutObjectResponse>(_ => throw new AmazonS3Exception("rejected")
            {
                StatusCode = status,
                ErrorCode = errorCode
            });

    [Fact]
    public async Task CreateAsync_SendsIfNoneMatchStarAndStreamsWithoutClosing()
    {
        using var content = new MemoryStream([1, 2, 3, 4]);
        _s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PutObjectResponse());

        var result = await _sut.CreateAsync("exam_papers/a/b/c.pdf", content, 4, "application/pdf", CancellationToken.None);

        Assert.True(result.IsSuccess);
        await _s3.Received(1).PutObjectAsync(
            Arg.Is<PutObjectRequest>(r =>
                r.BucketName == "bucket"
                && r.Key == "exam_papers/a/b/c.pdf"
                && r.IfNoneMatch == "*"
                && r.ContentType == "application/pdf"
                && r.Headers.ContentLength == 4
                && ReferenceEquals(r.InputStream, content)
                && !r.AutoCloseStream),
            Arg.Any<CancellationToken>());
        Assert.True(content.CanRead);
    }

    [Theory]
    [InlineData(HttpStatusCode.PreconditionFailed, "PreconditionFailed")]
    [InlineData(HttpStatusCode.Conflict, "ConditionalRequestConflict")]
    public async Task CreateAsync_KeyExistsOrConcurrentWrite_ReturnsConflict(HttpStatusCode status, string errorCode)
    {
        PutThrows(status, errorCode);

        var result = await _sut.CreateAsync("k.pdf", new MemoryStream([1]), 1, "application/pdf", CancellationToken.None);

        Assert.Equal(ErrorType.Conflict, result.ErrorType);
        Assert.Equal(ErrorMessages.FileStorage.AlreadyExists, result.Error);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "OperationAborted")]
    [InlineData(HttpStatusCode.InternalServerError, "InternalError")]
    [InlineData(HttpStatusCode.Forbidden, "AccessDenied")]
    public async Task CreateAsync_OtherStorageErrors_ReturnServiceUnavailable(HttpStatusCode status, string errorCode)
    {
        PutThrows(status, errorCode);

        var result = await _sut.CreateAsync("k.pdf", new MemoryStream([1]), 1, "application/pdf", CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, result.ErrorType);
        Assert.Equal(ErrorMessages.FileStorage.UploadFailed, result.Error);
    }
}
