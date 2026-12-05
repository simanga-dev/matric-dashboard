using MatricDasbhoard.Domain.Entities;
using MatricDasbhoard.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Configurations;

/// <summary>
/// EF Core configuration for <see cref="PastPaperChunk"/> in the default <c>public</c> schema.
/// <para>
/// The table also has a stored generated column <c>SearchVector</c>
/// (<c>to_tsvector('english', "Content")</c>) with a GIN index, created in the
/// <c>AddPastPaperTextIndex</c> migration with SQL. It is deliberately not mapped: the Domain stays free of
/// Npgsql types, the in-memory test provider keeps working, and only <c>PastPaperIndexRepository</c>'s
/// parameterised full-text SQL reads it.
/// </para>
/// </summary>
internal sealed class PastPaperChunkConfiguration : BaseEntityConfiguration<PastPaperChunk>
{
    /// <summary>The table name, shared with the raw full-text SQL.</summary>
    internal const string TableName = "PastPaperChunks";

    /// <inheritdoc />
    protected override void ConfigureEntity(EntityTypeBuilder<PastPaperChunk> builder)
    {
        builder.ToTable(TableName);

        builder.Property(c => c.PaperId)
            .IsRequired()
            .HasMaxLength(PastPaperChunk.PaperIdLength)
            .IsFixedLength();

        builder.Property(c => c.StorageKey)
            .IsRequired()
            .HasMaxLength(PastPaperChunk.MaxStorageKeyLength);

        builder.Property(c => c.PageNumber)
            .IsRequired();

        builder.Property(c => c.ChunkIndex)
            .IsRequired();

        builder.Property(c => c.Content)
            .IsRequired()
            .HasColumnType("text");

        builder.HasIndex(c => new { c.PaperId, c.ChunkIndex })
            .IsUnique()
            .HasDatabaseName("IX_PastPaperChunks_PaperId_ChunkIndex");
    }
}
