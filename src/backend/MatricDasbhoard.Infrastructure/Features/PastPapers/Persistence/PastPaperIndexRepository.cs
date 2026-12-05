using MatricDasbhoard.Application.Features.PastPapers;
using MatricDasbhoard.Application.Features.PastPapers.Dtos;
using MatricDasbhoard.Application.Features.PastPapers.Enums;
using MatricDasbhoard.Domain.Entities;
using MatricDasbhoard.Infrastructure.Persistence;
using MatricDasbhoard.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Persistence;

/// <summary>
/// EF Core and PostgreSQL implementation of <see cref="IPastPaperIndexRepository"/>.
/// <para>
/// Writes go through the change tracker and a single <c>SaveChangesAsync</c>, which EF runs in one transaction,
/// so a paper's chunks and its state always change together. Chunks and states are removed outright rather than
/// soft-deleted: they are derived from object storage and can always be rebuilt.
/// </para>
/// <para>
/// Full-text queries are constant SQL with the user's text bound as a parameter, run with a short server-side
/// statement timeout. They read the unmapped <c>SearchVector</c> column (see <c>PastPaperChunkConfiguration</c>),
/// so they need PostgreSQL.
/// </para>
/// </summary>
internal sealed class PastPaperIndexRepository(
    MatricDasbhoardDbContext dbContext,
    ILogger<BaseEntityRepository<PastPaperIndexState>> baseLogger,
    ILogger<PastPaperIndexRepository> logger)
    : BaseEntityRepository<PastPaperIndexState>(dbContext, baseLogger), IPastPaperIndexRepository
{
    /// <summary>
    /// <c>ts_headline</c> options: plain-text highlight markers matching
    /// <see cref="Application.Features.PastPapers.Search.PastPaperTextChunker.HighlightStart"/> and
    /// <see cref="Application.Features.PastPapers.Search.PastPaperTextChunker.HighlightEnd"/>, and short fragments.
    /// </summary>
    internal const string HeadlineOptions =
        "StartSel=\"<<\", StopSel=\">>\", MaxWords=30, MinWords=12, ShortWord=2, MaxFragments=2, FragmentDelimiter=\" ... \"";

    /// <summary>The default server-side timeout for one full-text search or snippet query.</summary>
    internal const int DefaultStatementTimeoutMilliseconds = 3000;

    private const string AllTermsSearchSql = """
        SELECT c."Id", c."PaperId", c."PageNumber", ts_rank_cd(c."SearchVector", q.query)::float8 AS "Rank"
        FROM public."PastPaperChunks" c
        CROSS JOIN (SELECT websearch_to_tsquery('english', @query) AS query) q
        WHERE NOT c."IsDeleted" AND c."SearchVector" @@ q.query
          AND (@paperIds::text[] IS NULL OR c."PaperId"::text = ANY(@paperIds::text[]))
        ORDER BY "Rank" DESC, c."PaperId", c."ChunkIndex"
        LIMIT @limit
        """;

    private const string AnyTermSearchSql = """
        SELECT c."Id", c."PaperId", c."PageNumber", ts_rank_cd(c."SearchVector", q.query)::float8 AS "Rank"
        FROM public."PastPaperChunks" c
        CROSS JOIN (SELECT replace(plainto_tsquery('english', @query)::text, '&', '|')::tsquery AS query) q
        WHERE NOT c."IsDeleted" AND c."SearchVector" @@ q.query
          AND (@paperIds::text[] IS NULL OR c."PaperId"::text = ANY(@paperIds::text[]))
        ORDER BY "Rank" DESC, c."PaperId", c."ChunkIndex"
        LIMIT @limit
        """;

    private const string AllTermsSnippetSql = """
        SELECT c."Id", ts_headline('english', c."Content", q.query, @options) AS "Snippet"
        FROM public."PastPaperChunks" c
        CROSS JOIN (SELECT websearch_to_tsquery('english', @query) AS query) q
        WHERE c."Id" = ANY(@ids)
          AND (@paperIds::text[] IS NULL OR c."PaperId"::text = ANY(@paperIds::text[]))
        """;

    private const string AnyTermSnippetSql = """
        SELECT c."Id", ts_headline('english', c."Content", q.query, @options) AS "Snippet"
        FROM public."PastPaperChunks" c
        CROSS JOIN (SELECT replace(plainto_tsquery('english', @query)::text, '&', '|')::tsquery AS query) q
        WHERE c."Id" = ANY(@ids)
          AND (@paperIds::text[] IS NULL OR c."PaperId"::text = ANY(@paperIds::text[]))
        """;

    /// <summary>
    /// Gets the server-side timeout, in milliseconds, for one full-text search or snippet query. On expiry the
    /// query is cancelled by PostgreSQL and the caller gets a 503.
    /// </summary>
    internal int StatementTimeoutMilliseconds { get; init; } = DefaultStatementTimeoutMilliseconds;

    /// <inheritdoc />
    public async Task<PastPaperIndexState?> FindStateAsync(string paperId, CancellationToken cancellationToken) =>
        await DbContext.PastPaperIndexStates.AsNoTracking()
            .FirstOrDefaultAsync(s => s.PaperId == paperId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<PastPaperIndexState>> GetStatesAsync(CancellationToken cancellationToken) =>
        await DbContext.PastPaperIndexStates.AsNoTracking().ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<Result> SaveIndexedAsync(
        string paperId, string storageKey, DateTime? sourceLastModified, int pageCount,
        IReadOnlyList<PastPaperTextChunk> chunks, DateTime indexedAt, CancellationToken cancellationToken)
    {
        var state = await TrackStateAsync(paperId, storageKey, cancellationToken);
        await RemoveChunksAsync([paperId], cancellationToken);
        DbContext.PastPaperChunks.AddRange(chunks.Select(c =>
            new PastPaperChunk(paperId, storageKey, c.PageNumber, c.ChunkIndex, c.Content)));
        state.MarkIndexed(storageKey, sourceLastModified, pageCount, chunks.Count, indexedAt);
        return await SaveAsync(paperId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result> SaveFailedAsync(
        string paperId, string storageKey, DateTime? sourceLastModified, DateTime failedAt,
        CancellationToken cancellationToken)
    {
        var state = await TrackStateAsync(paperId, storageKey, cancellationToken);
        await RemoveChunksAsync([paperId], cancellationToken);
        state.MarkFailed(storageKey, sourceLastModified, failedAt);
        return await SaveAsync(paperId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result> SaveAttemptAsync(
        string paperId, string storageKey, DateTime attemptedAt, CancellationToken cancellationToken)
    {
        var state = await TrackStateAsync(paperId, storageKey, cancellationToken);
        state.MarkAttempted(attemptedAt);
        return await SaveAsync(paperId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<int>> RemoveAsync(
        IReadOnlyCollection<string> paperIds, CancellationToken cancellationToken)
    {
        if (paperIds.Count == 0)
        {
            return Result<int>.Success(0);
        }

        var states = await DbContext.PastPaperIndexStates.AsTracking()
            .Where(s => paperIds.Contains(s.PaperId))
            .ToListAsync(cancellationToken);
        DbContext.PastPaperIndexStates.RemoveRange(states);
        await RemoveChunksAsync(paperIds, cancellationToken);

        var saved = await SaveAsync($"{paperIds.Count} papers", cancellationToken);
        return saved.IsSuccess
            ? Result<int>.Success(states.Count)
            : Result<int>.Failure(saved.Error ?? ErrorMessages.PastPapers.IndexStorageFailed, ErrorType.ServiceUnavailable);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<PastPaperChunkMatch>>> SearchAsync(
        string query, PastPaperTextQueryMode mode, IReadOnlyCollection<string>? paperIds, int limit,
        CancellationToken cancellationToken)
    {
        var sql = mode == PastPaperTextQueryMode.AnyTerm ? AnyTermSearchSql : AllTermsSearchSql;
        var rows = await QueryWithTimeoutAsync(sql,
            [new NpgsqlParameter("query", query), PaperIdsParameter(paperIds), new NpgsqlParameter("limit", limit)],
            reader => new PastPaperChunkMatch(
                reader.GetGuid(0), reader.GetString(1).TrimEnd(), reader.GetInt32(2), reader.GetDouble(3)),
            $"search ({mode})", cancellationToken);

        return rows is null
            ? Result<IReadOnlyList<PastPaperChunkMatch>>.Failure(
                ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable)
            : Result<IReadOnlyList<PastPaperChunkMatch>>.Success(rows);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyDictionary<Guid, string>>> GetSnippetsAsync(
        string query, PastPaperTextQueryMode mode, IReadOnlyCollection<string>? paperIds,
        IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken)
    {
        if (chunkIds.Count == 0)
        {
            return Result<IReadOnlyDictionary<Guid, string>>.Success(new Dictionary<Guid, string>());
        }

        var sql = mode == PastPaperTextQueryMode.AnyTerm ? AnyTermSnippetSql : AllTermsSnippetSql;
        var rows = await QueryWithTimeoutAsync(sql,
            [
                new NpgsqlParameter("query", query),
                new NpgsqlParameter("options", HeadlineOptions),
                PaperIdsParameter(paperIds),
                new NpgsqlParameter("ids", chunkIds.ToArray())
            ],
            reader => (Id: reader.GetGuid(0), Snippet: reader.GetString(1)),
            $"snippets ({mode})", cancellationToken);

        return rows is null
            ? Result<IReadOnlyDictionary<Guid, string>>.Failure(
                ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable)
            : Result<IReadOnlyDictionary<Guid, string>>.Success(rows.ToDictionary(r => r.Id, r => r.Snippet));
    }

    /// <summary>
    /// Runs a read-only full-text query with <see cref="StatementTimeoutMilliseconds"/> as the server-side
    /// statement timeout, so a pathological query cannot hold a connection or CPU. It runs on the context's
    /// connection through ADO.NET in its own read-only transaction (<c>SET LOCAL</c> only lasts for it), outside
    /// EF's retrying execution strategy, so a timed-out query is never retried.
    /// </summary>
    /// <returns>The rows, or <c>null</c> after logging when the query timed out or the database failed.</returns>
    private async Task<List<T>?> QueryWithTimeoutAsync<T>(
        string sql, NpgsqlParameter[] parameters, Func<NpgsqlDataReader, T> read, string description,
        CancellationToken cancellationToken)
    {
        try
        {
            await DbContext.Database.OpenConnectionAsync(cancellationToken);
            try
            {
                var connection = (NpgsqlConnection)DbContext.Database.GetDbConnection();
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                await using (var setup = new NpgsqlCommand(
                    "SET TRANSACTION READ ONLY; SELECT set_config('statement_timeout', @timeout, true)",
                    connection, transaction))
                {
                    setup.Parameters.Add(new NpgsqlParameter("timeout",
                        StatementTimeoutMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    await setup.ExecuteNonQueryAsync(cancellationToken);
                }

                var rows = new List<T>();
                await using (var command = new NpgsqlCommand(sql, connection, transaction))
                {
                    command.Parameters.AddRange(parameters);
                    await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        rows.Add(read(reader));
                    }
                }

                await transaction.CommitAsync(cancellationToken);
                return rows;
            }
            finally
            {
                await DbContext.Database.CloseConnectionAsync();
            }
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.QueryCanceled)
        {
            logger.LogWarning("Past paper {Query} exceeded the {Timeout} ms statement timeout", description,
                StatementTimeoutMilliseconds);
            return null;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            logger.LogError(ex, "Past paper {Query} failed", description);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyDictionary<Guid, string>>> GetContentsAsync(
        IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken)
    {
        try
        {
            var rows = await DbContext.PastPaperChunks.AsNoTracking()
                .Where(c => chunkIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Content })
                .ToListAsync(cancellationToken);

            return Result<IReadOnlyDictionary<Guid, string>>.Success(rows.ToDictionary(r => r.Id, r => r.Content));
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            logger.LogError(ex, "Reading past paper chunk content failed");
            return Result<IReadOnlyDictionary<Guid, string>>.Failure(
                ErrorMessages.PastPapers.SearchUnavailable, ErrorType.ServiceUnavailable);
        }
    }

    /// <summary>
    /// Builds the optional <c>@paperIds</c> text array parameter; <c>null</c> (no restriction) is sent as a
    /// typed SQL NULL.
    /// </summary>
    private static NpgsqlParameter PaperIdsParameter(IReadOnlyCollection<string>? paperIds) =>
        new("paperIds", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text)
        {
            Value = paperIds is null ? DBNull.Value : paperIds.ToArray()
        };

    /// <summary>
    /// Loads the paper's state for update, or adds a new one.
    /// </summary>
    private async Task<PastPaperIndexState> TrackStateAsync(
        string paperId, string storageKey, CancellationToken cancellationToken)
    {
        var state = await DbContext.PastPaperIndexStates.AsTracking()
            .FirstOrDefaultAsync(s => s.PaperId == paperId, cancellationToken);
        if (state is null)
        {
            state = new PastPaperIndexState(paperId, storageKey);
            DbContext.PastPaperIndexStates.Add(state);
        }

        return state;
    }

    /// <summary>
    /// Marks every stored chunk of the given papers for removal.
    /// </summary>
    private async Task RemoveChunksAsync(IReadOnlyCollection<string> paperIds, CancellationToken cancellationToken)
    {
        var chunks = await DbContext.PastPaperChunks.AsTracking()
            .Where(c => paperIds.Contains(c.PaperId))
            .ToListAsync(cancellationToken);
        DbContext.PastPaperChunks.RemoveRange(chunks);
    }

    /// <summary>
    /// Saves pending changes in one transaction. A database failure is logged, the pending changes are
    /// discarded, and a transient failure is returned.
    /// </summary>
    private async Task<Result> SaveAsync(string subject, CancellationToken cancellationToken)
    {
        try
        {
            await DbContext.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException ex)
        {
            logger.LogError(ex, "Saving the past paper text index failed for {Subject}", subject);
            DbContext.ChangeTracker.Clear();
            return Result.Failure(ErrorMessages.PastPapers.IndexStorageFailed, ErrorType.ServiceUnavailable);
        }
    }
}
