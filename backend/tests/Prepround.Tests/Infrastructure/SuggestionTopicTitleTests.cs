using Npgsql;
using Prepround.Infrastructure.Repositories;

namespace Prepround.Tests.Infrastructure;

/// <summary>PRP-076: the topic title for the published letter, in the suggestion's language with a fallback.</summary>
[Collection(PostgresCollection.Name)]
public class SuggestionTopicTitleTests(PostgresFixture postgres)
{
    private const string CatalogSql = """
        INSERT INTO "Fields" ("Id", "Title", "IsActive") VALUES ('f-a', 'A', true), ('f-b', 'B', true);
        INSERT INTO "Topics" ("FieldId", "Id", "Title", "Description", "IsActive", "TitleTranslations") VALUES
          ('f-a', 't-sql', 'Старі бази', 'd', false, '{"en": "Old databases"}'),
          ('f-b', 't-sql', 'Бази даних', 'd', true, '{"en": "Databases"}'),
          ('f-a', 't-plain', 'Без перекладу', 'd', true, '{}');
        """;

    [Fact]
    public async Task Title_prefers_active_topic_then_translation_then_base_title()
    {
        // One database for every case: the shared container is close to max_connections with a pool per database.
        var db = await postgres.CreateDatabaseAsync();
        var ct = TestContext.Current.CancellationToken;
        await PostgresFixture.ExecuteAsync(db, CatalogSql);
        try
        {
            await using var context = PostgresFixture.CreateContext(db);
            var repository = new SuggestionRepository(context);

            Assert.Equal("Databases", await repository.GetTopicTitleAsync("t-sql", "en", ct));
            Assert.Equal("Бази даних", await repository.GetTopicTitleAsync("t-sql", "uk", ct));
            Assert.Equal("Без перекладу", await repository.GetTopicTitleAsync("t-plain", "en", ct));
            Assert.Null(await repository.GetTopicTitleAsync("t-missing", "uk", ct));
        }
        finally
        {
            NpgsqlConnection.ClearPool(new NpgsqlConnection(db));
        }
    }
}
