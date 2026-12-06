using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Prepround.Domain.Accounts;
using Prepround.Domain.Suggestions;

namespace Prepround.Infrastructure.Configurations;

internal sealed class QuestionSuggestionConfiguration : IEntityTypeConfiguration<QuestionSuggestion>
{
    // camelCase without nulls: {"text": …, "options": [{"text": …, "isCorrect": …}], "code"?: …} (ADR 009, section 2).
    private static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public void Configure(EntityTypeBuilder<QuestionSuggestion> builder)
    {
        // Values typed in SQL by hand must still be ones the API knows; the lists come from the domain.
        var statuses = string.Join(", ", SuggestionStatuses.All.Select(status => $"'{status}'"));
        var reasons = string.Join(", ", RejectReasons.All.Select(reason => $"'{reason}'"));
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_QuestionSuggestions_Status", $"\"Status\" IN ({statuses})");
            table.HasCheckConstraint(
                "CK_QuestionSuggestions_MailPending", $"\"MailPending\" IS NULL OR \"MailPending\" IN ({statuses})");
            table.HasCheckConstraint(
                "CK_QuestionSuggestions_RejectReason", $"\"RejectReason\" IS NULL OR \"RejectReason\" IN ({reasons})");
        });

        builder.HasKey(suggestion => suggestion.Id);

        // Suggestions outlive the account (ADR 009, section 4): the delete clears the email first, the key clears the link.
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(suggestion => suggestion.UserId)
            .OnDelete(DeleteBehavior.SetNull);

        // The moderation queue by status and age; the per-person pending limit (ADR 009, section 2).
        builder.HasIndex(suggestion => new { suggestion.Status, suggestion.CreatedAt });
        builder.HasIndex(suggestion => new { suggestion.UserId, suggestion.Status });

        // The payload is never changed after creation; comparing the JSON keeps the comparer trivially correct.
        builder.Property(suggestion => suggestion.Payload)
            .HasColumnType("jsonb")
            .HasConversion(
                payload => JsonSerializer.Serialize(payload, PayloadJson),
                json => JsonSerializer.Deserialize<SuggestionPayload>(json, PayloadJson)!,
                new ValueComparer<SuggestionPayload>(
                    (left, right) =>
                        JsonSerializer.Serialize(left, PayloadJson) == JsonSerializer.Serialize(right, PayloadJson),
                    payload => JsonSerializer.Serialize(payload, PayloadJson).GetHashCode(),
                    payload => payload));
    }
}
