using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Prepround.Domain.Accounts;

namespace Prepround.Infrastructure.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        // A role typed in SQL by hand (ADR 007: the owner sets admin) must still be one the API knows.
        var roles = string.Join(", ", UserRoles.All.Select(role => $"'{role}'"));
        builder.ToTable(table => table.HasCheckConstraint("CK_Users_Role", $"\"Role\" IN ({roles})"));

        builder.HasKey(user => user.Id);

        builder.Property(user => user.Role).HasDefaultValue(UserRoles.User);
    }
}
