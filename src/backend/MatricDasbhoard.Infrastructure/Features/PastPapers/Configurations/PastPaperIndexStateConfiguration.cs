using MatricDasbhoard.Domain.Entities;
using MatricDasbhoard.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatricDasbhoard.Infrastructure.Features.PastPapers.Configurations;

/// <summary>
/// EF Core configuration for <see cref="PastPaperIndexState"/> in the default <c>public</c> schema.
/// </summary>
internal sealed class PastPaperIndexStateConfiguration : BaseEntityConfiguration<PastPaperIndexState>
{
    /// <inheritdoc />
    protected override void ConfigureEntity(EntityTypeBuilder<PastPaperIndexState> builder)
    {
        builder.ToTable("PastPaperIndexStates");

        builder.Property(s => s.PaperId)
            .IsRequired()
            .HasMaxLength(PastPaperChunk.PaperIdLength)
            .IsFixedLength();

        builder.Property(s => s.StorageKey)
            .IsRequired()
            .HasMaxLength(PastPaperChunk.MaxStorageKeyLength);

        builder.Property(s => s.SourceLastModified)
            .IsRequired(false);

        builder.Property(s => s.Status)
            .IsRequired()
            .HasComment("Indexing outcome: 0 = Indexed (chunks searchable), 1 = Failed (permanent, retried only when the stored object changes), 2 = Pending (never indexed, last attempt failed transiently, retried)");

        builder.Property(s => s.IndexedAt)
            .IsRequired();

        builder.Property(s => s.PageCount)
            .IsRequired();

        builder.Property(s => s.ChunkCount)
            .IsRequired();

        builder.HasIndex(s => s.PaperId)
            .IsUnique()
            .HasDatabaseName("IX_PastPaperIndexStates_PaperId");
    }
}
