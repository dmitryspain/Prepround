using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Prepround.Domain.Accounts;

namespace Prepround.Infrastructure.Configurations;

internal sealed class UserSeenQuestionConfiguration : IEntityTypeConfiguration<UserSeenQuestion>
{
    public void Configure(EntityTypeBuilder<UserSeenQuestion> builder)
    {
        builder.HasKey(seen => new { seen.UserId, seen.QuestionId });

        // No foreign key to Questions: a deactivated question stays seen.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(seen => seen.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
