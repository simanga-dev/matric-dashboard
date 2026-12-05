using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Application.Features.PastPapers.Parsing;
using MatricDasbhoard.Component.Tests.Fixtures;
using MatricDasbhoard.Domain.Enums;
using MatricDasbhoard.Infrastructure.Features.PastPapers.Persistence;
using MatricDasbhoard.Infrastructure.Persistence;
using MatricDasbhoard.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatricDasbhoard.Component.Tests.Services;

/// <summary>
/// Runs <see cref="PastPaperIndexRepository"/> against PostgreSQL with the real migrations, so the generated
/// tsvector column, GIN index, parameterised full-text SQL, and snippet markers are exercised. The fixture is
/// shared by the class, so each test uses words unique to it.
/// </summary>
public sealed class PastPaperIndexRepositoryPostgresTests(PostgisFixture fixture) : IClassFixture<PostgisFixture>
{
    private static readonly DateTime Now = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private static PastPaperIndexRepository Repository(MatricDasbhoardDbContext db) =>
        new(db, NullLogger<BaseEntityRepository<Domain.Entities.PastPaperIndexState>>.Instance,
            NullLogger<PastPaperIndexRepository>.Instance);

    private static (string Id, string Key) Paper()
    {
        var key = $"exam_papers/2024/November/Mathematics/{Guid.NewGuid():N}.pdf";
        return (PastPaperId.FromKey(key), key);
    }

    [PostgisFact]
    public async Task SaveIndexed_ThenSearch_RanksAndHighlightsWithSafeMarkers()
    {
        await using var db = fixture.Context();
        var repository = Repository(db);
        var (id, key) = Paper();
        var saved = await repository.SaveIndexedAsync(id, key, Now, 3,
        [
            new PastPaperTextChunk(1, 0, "Zygomorphic flowers attract pollinators through bilateral symmetry."),
            new PastPaperTextChunk(2, 1, "Describe zygomorphic petals. Zygomorphic symmetry is common in orchids."),
            new PastPaperTextChunk(3, 2, "Unrelated text about quadratic equations.")
        ], Now, CancellationToken.None);
        Assert.True(saved.IsSuccess, saved.Error);

        var strict = await repository.SearchAsync("zygomorphic symmetry", PastPaperTextQueryMode.AllTerms, null, 10, CancellationToken.None);

        Assert.True(strict.IsSuccess, strict.Error);
        Assert.Equal([2, 1], strict.Value.Select(m => m.PageNumber));
        Assert.All(strict.Value, m => Assert.Equal(id, m.PaperId));
        Assert.True(strict.Value[0].Rank >= strict.Value[1].Rank);

        var snippets = await repository.GetSnippetsAsync("zygomorphic symmetry", PastPaperTextQueryMode.AllTerms, null,
            strict.Value.Select(m => m.ChunkId).ToList(), CancellationToken.None);
        Assert.True(snippets.IsSuccess, snippets.Error);
        Assert.Contains("<<Zygomorphic>>", snippets.Value[strict.Value[0].ChunkId], StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", snippets.Value[strict.Value[0].ChunkId], StringComparison.Ordinal);

        var contents = await repository.GetContentsAsync([strict.Value[1].ChunkId], CancellationToken.None);
        Assert.StartsWith("Zygomorphic flowers", contents.Value[strict.Value[1].ChunkId], StringComparison.Ordinal);
    }

    [PostgisFact]
    public async Task Search_PaperIdRestriction_IsAppliedInSqlBeforeTheLimit()
    {
        await using var db = fixture.Context();
        var repository = Repository(db);
        var (kept, keptKey) = Paper();
        var (other, otherKey) = Paper();
        foreach (var (id, key, weight) in new[] { (other, otherKey, 5), (kept, keptKey, 1) })
        {
            var text = string.Join(' ', Enumerable.Repeat("brachiopod", weight)) + " fossil record";
            await repository.SaveIndexedAsync(id, key, Now, 1, [new PastPaperTextChunk(1, 0, text)], Now, CancellationToken.None);
        }

        var unrestricted = await repository.SearchAsync("brachiopod", PastPaperTextQueryMode.AllTerms, null, 1, CancellationToken.None);
        var restricted = await repository.SearchAsync("brachiopod", PastPaperTextQueryMode.AnyTerm, [kept], 1, CancellationToken.None);
        var none = await repository.SearchAsync("brachiopod", PastPaperTextQueryMode.AllTerms, [], 10, CancellationToken.None);
        var snippets = await repository.GetSnippetsAsync("brachiopod", PastPaperTextQueryMode.AllTerms, [kept],
            [unrestricted.Value[0].ChunkId, restricted.Value[0].ChunkId], CancellationToken.None);

        Assert.Equal(other, Assert.Single(unrestricted.Value).PaperId);
        Assert.Equal(kept, Assert.Single(restricted.Value).PaperId);
        Assert.Empty(none.Value);
        Assert.Equal([restricted.Value[0].ChunkId], snippets.Value.Keys);
    }

    [PostgisFact]
    public async Task Search_ExceedingTheStatementTimeout_ReturnsServiceUnavailableAndConnectionStaysUsable()
    {
        await using var db = fixture.Context();
        var repository = Repository(db);
        var (id, key) = Paper();
        var chunks = Enumerable.Range(0, 4000)
            .Select(i => new PastPaperTextChunk(1, i, $"slowpoke tardigrade {i} " + string.Join(' ', Enumerable.Repeat("slowpoke", 50))))
            .ToList();
        await repository.SaveIndexedAsync(id, key, Now, 1, chunks, Now, CancellationToken.None);
        var impatient = new PastPaperIndexRepository(db,
            NullLogger<BaseEntityRepository<Domain.Entities.PastPaperIndexState>>.Instance,
            NullLogger<PastPaperIndexRepository>.Instance) { StatementTimeoutMilliseconds = 1 };

        var timedOut = await impatient.SearchAsync("slowpoke tardigrade", PastPaperTextQueryMode.AnyTerm, null, 500, CancellationToken.None);
        var normal = await repository.SearchAsync("tardigrade", PastPaperTextQueryMode.AllTerms, null, 5, CancellationToken.None);

        Assert.Equal(ErrorType.ServiceUnavailable, timedOut.ErrorType);
        Assert.Equal(ErrorMessages.PastPapers.SearchUnavailable, timedOut.Error);
        Assert.True(normal.IsSuccess, normal.Error);
        Assert.Equal(5, normal.Value.Count);
        Assert.Equal("0", await db.Database.SqlQueryRaw<string>("SELECT current_setting('statement_timeout') AS \"Value\"").SingleAsync());
    }

    [PostgisFact]
    public async Task Search_NaturalLanguage_StrictMissesButAnyTermMatches()
    {
        await using var db = fixture.Context();
        var repository = Repository(db);
        var (id, key) = Paper();
        await repository.SaveIndexedAsync(id, key, Now, 1,
            [new PastPaperTextChunk(1, 0, "The xylophagous beetle bores into hardwood.")], Now, CancellationToken.None);
        const string question = "what do xylophagous insects eat in winter";

        var strict = await repository.SearchAsync(question, PastPaperTextQueryMode.AllTerms, null, 10, CancellationToken.None);
        var any = await repository.SearchAsync(question, PastPaperTextQueryMode.AnyTerm, null, 10, CancellationToken.None);

        Assert.Empty(strict.Value);
        Assert.Equal(id, Assert.Single(any.Value).PaperId);
    }

    [PostgisFact]
    public async Task Search_HostileInput_IsTreatedAsTextNotSql()
    {
        await using var db = fixture.Context();
        var repository = Repository(db);

        foreach (var query in new[] { "'); DROP TABLE \"PastPaperChunks\"; --", "a & | ! <-> :* (", "\"unterminated", "&" })
        {
            var strict = await repository.SearchAsync(query, PastPaperTextQueryMode.AllTerms, null, 5, CancellationToken.None);
            var any = await repository.SearchAsync(query, PastPaperTextQueryMode.AnyTerm, null, 5, CancellationToken.None);
            Assert.True(strict.IsSuccess, strict.Error);
            Assert.True(any.IsSuccess, any.Error);
        }

        Assert.Equal(1, await db.Database.SqlQueryRaw<int>(
            "SELECT (to_regclass('public.\"PastPaperChunks\"') IS NOT NULL)::int AS \"Value\"").SingleAsync());
    }

    [PostgisFact]
    public async Task Reindex_ReplacesChunks_FailureClearsThem_AndRemoveDeletesState()
    {
        var (id, key) = Paper();
        await using (var db = fixture.Context())
        {
            var repository = Repository(db);
            await repository.SaveIndexedAsync(id, key, Now, 2,
            [
                new PastPaperTextChunk(1, 0, "Obsolete quokka content one."),
                new PastPaperTextChunk(2, 1, "Obsolete quokka content two.")
            ], Now, CancellationToken.None);
        }

        await using (var db = fixture.Context())
        {
            var repository = Repository(db);
            var saved = await repository.SaveIndexedAsync(id, key, Now.AddDays(1), 1,
                [new PastPaperTextChunk(1, 0, "Fresh numbat content.")], Now.AddDays(1), CancellationToken.None);
            Assert.True(saved.IsSuccess, saved.Error);
            Assert.Empty((await repository.SearchAsync("quokka", PastPaperTextQueryMode.AllTerms, null, 10, CancellationToken.None)).Value);
            Assert.Single((await repository.SearchAsync("numbat", PastPaperTextQueryMode.AllTerms, null, 10, CancellationToken.None)).Value);

            var state = await repository.FindStateAsync(id, CancellationToken.None);
            Assert.NotNull(state);
            Assert.Equal(PastPaperIndexStatus.Indexed, state.Status);
            Assert.Equal(1, state.ChunkCount);
            Assert.True(state.IsCurrentFor(key, Now.AddDays(1)));
        }

        await using (var db = fixture.Context())
        {
            var repository = Repository(db);
            Assert.True((await repository.SaveFailedAsync(id, key, Now.AddDays(2), Now.AddDays(2), CancellationToken.None)).IsSuccess);
            Assert.Empty((await repository.SearchAsync("numbat", PastPaperTextQueryMode.AllTerms, null, 10, CancellationToken.None)).Value);
            Assert.Equal(PastPaperIndexStatus.Failed, (await repository.FindStateAsync(id, CancellationToken.None))?.Status);

            var removed = await repository.RemoveAsync([id], CancellationToken.None);
            Assert.Equal(1, removed.Value);
            Assert.Null(await repository.FindStateAsync(id, CancellationToken.None));
        }
    }
}
