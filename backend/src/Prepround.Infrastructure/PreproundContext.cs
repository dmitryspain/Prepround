using Microsoft.EntityFrameworkCore;
using Prepround.Domain.Accounts;
using Prepround.Domain.Catalog;
using Prepround.Domain.Suggestions;

namespace Prepround.Infrastructure;

public class PreproundContext : DbContext
{
    public PreproundContext(DbContextOptions<PreproundContext> options)
        : base(options)
    {
    }

    public DbSet<Field> Fields => Set<Field>();

    public DbSet<Level> Levels => Set<Level>();

    public DbSet<Direction> Directions => Set<Direction>();

    public DbSet<Stack> Stacks => Set<Stack>();

    public DbSet<StackTopic> StackTopics => Set<StackTopic>();

    public DbSet<Topic> Topics => Set<Topic>();

    public DbSet<Question> Questions => Set<Question>();

    public DbSet<QuestionTranslation> QuestionTranslations => Set<QuestionTranslation>();

    public DbSet<TheoryArticle> TheoryArticles => Set<TheoryArticle>();

    public DbSet<TheoryArticleContent> TheoryArticleContents => Set<TheoryArticleContent>();

    public DbSet<User> Users => Set<User>();

    public DbSet<UserIdentity> UserIdentities => Set<UserIdentity>();

    public DbSet<UserSession> UserSessions => Set<UserSession>();

    public DbSet<TestResult> TestResults => Set<TestResult>();

    public DbSet<UserSeenQuestion> UserSeenQuestions => Set<UserSeenQuestion>();

    public DbSet<QuestionSuggestion> QuestionSuggestions => Set<QuestionSuggestion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PreproundContext).Assembly);
}
