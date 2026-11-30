using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Prepround.Domain.Accounts;

namespace Prepround.Infrastructure.Configurations;

internal sealed class TestResultConfiguration : IEntityTypeConfiguration<TestResult>
{
    public void Configure(EntityTypeBuilder<TestResult> builder)
    {
        builder.HasKey(result => result.Id);

        builder.Property(result => result.Id).UseIdentityByDefaultColumn();

        // Makes uploading the device history idempotent: a retried batch adds no duplicates (ADR 007, section 5).
        builder.HasIndex(result => new { result.UserId, result.ClientId }).IsUnique();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(result => result.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(result => result.Setup).HasColumnType("jsonb");
        builder.Property(result => result.Topics).HasColumnType("jsonb");
        builder.Property(result => result.Answers).HasColumnType("jsonb");
    }
}
