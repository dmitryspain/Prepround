-- Privileges of the API role prepround_app (ADR 007, section 4).
--
-- The owner runs this as preprounddb_owner, connected to the app database, after every migration:
--   psql "<owner connection string>" -v ON_ERROR_STOP=1 -f backend/deploy/neon-app-role.sql
-- The role itself (CREATE ROLE ... LOGIN PASSWORD ...) is created separately, once, as in ADR 005; no password here.
--
-- Idempotent: GRANT of a privilege the role already has is a no-op, so the script can be run any number of times.
-- Every table is listed explicitly, with no ALTER DEFAULT PRIVILEGES: a new table gets no access until a card adds it
-- here, and the grants test fails for a table of the EF model that is missing.

BEGIN;

-- The database name differs between Neon and local or test databases.
DO $$
BEGIN
    EXECUTE format('GRANT CONNECT ON DATABASE %I TO prepround_app', current_database());
END
$$;

GRANT USAGE ON SCHEMA public TO prepround_app;

-- Catalog: read only, so even a broken API cannot change content.
GRANT SELECT ON TABLE
    "Fields",
    "Levels",
    "Directions",
    "Stacks",
    "StackTopics",
    "Topics",
    "Questions",
    "QuestionTranslations",
    "TheoryArticles",
    "TheoryArticleContents",
    "__EFMigrationsHistory"
TO prepround_app;

-- Accounts and question suggestions (ADR 009): the API reads and writes them.
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE
    "Users",
    "UserIdentities",
    "UserSessions",
    "TestResults",
    "UserSeenQuestions",
    "QuestionSuggestions"
TO prepround_app;

-- The identity sequence of TestResults.Id.
GRANT USAGE ON SEQUENCE "TestResults_Id_seq" TO prepround_app;

COMMIT;
