using Anela.Heblo.Domain.Features.ProductRecommendations;
using Anela.Heblo.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anela.Heblo.Persistence.ProductRecommendations;

public class ProductRecommendationConfiguration : IEntityTypeConfiguration<ProductRecommendation>
{
    public void Configure(EntityTypeBuilder<ProductRecommendation> builder)
    {
        builder.ToTable("ProductRecommendations", "public");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.KeyType).HasConversion<int>().IsRequired();
        builder.Property(x => x.ProductKey).HasMaxLength(ProductRecommendation.MaxProductKeyLength).IsRequired();
        builder.Property(x => x.Text).HasMaxLength(ProductRecommendation.MaxTextLength).IsRequired();
        builder.Property(x => x.Keywords).HasColumnType("text[]").IsRequired().HasDefaultValueSql("'{}'::text[]");

        builder.Property(x => x.CreatedAt).IsRequired().AsUtcTimestamp();
        builder.Property(x => x.CreatedByUserId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.CreatedByUsername).HasMaxLength(100).IsRequired(false);

        builder.Property(x => x.ModifiedAt).IsRequired(false).AsUtcTimestamp();
        builder.Property(x => x.ModifiedByUserId).HasMaxLength(100).IsRequired(false);
        builder.Property(x => x.ModifiedByUsername).HasMaxLength(100).IsRequired(false);

        builder.Property(x => x.DeletedAt).IsRequired(false).AsUtcTimestamp();
        builder.Property(x => x.DeletedByUserId).HasMaxLength(100).IsRequired(false);
        builder.Property(x => x.DeletedByUsername).HasMaxLength(100).IsRequired(false);

        builder.HasIndex(x => new { x.KeyType, x.ProductKey })
            .HasDatabaseName("IX_ProductRecommendations_KeyType_ProductKey");
        builder.HasIndex(x => x.Keywords).HasMethod("gin");
    }
}
