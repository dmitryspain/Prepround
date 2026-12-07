using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Prepround.Application;
using Prepround.Application.Abstractions.Messaging;
using Prepround.Application.Content.Import;
using Prepround.Domain.Catalog;
using Prepround.Infrastructure;
using Prepround.Tests.Infrastructure;
using static Prepround.Tests.Api.AccountTestApi;
using static Prepround.Tests.ContentTool.ContentToolProcess;

namespace Prepround.Tests.Api;

/// <summary>
/// PRP-052, ADR 007 sections 3, 5, 6: the account history through the real API on a Testcontainers Postgres filled by
/// the real import. Grading is checked against the options in the database, never against what the client claims.
/// </summary>
[Collection(PostgresCollection.Name)]
public class HistoryEndpointsTests(PostgresFixture postgres)
{
    private const string Results = "/api/me/results";
    private const string Seen = "/api/me/seen";

    [Fact]
    public async Task Server_grades_the_upload_itself_and_ignores_the_score_the_client_claims()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var picked = TwoTopics(questions, 3, 3);
        // 3 right, 1 without an answer, 2 wrong (a subset for multiple, a wrong option for single).
        var answers = picked.Select((question, index) => (question, index switch
        {
            < 3 => Right(question),
            3 => [],
            _ => Wrong(question),
        })).ToList();
        var allWrong = picked.Take(2).Select(question => (question, Wrong(question))).ToList();
        var claimed = new JsonObject { ["correct"] = 20, ["total"] = 20, ["percent"] = 100, ["topics"] = new JsonArray() };

        var saved = await api.OkAsync(HttpMethod.Post, $"{Results}?lang=en", token,
            Batch(Entry(1001, Start.AddMinutes(-10), answers, claimed), Entry(1002, Start.AddMinutes(-5), allWrong, claimed)));

        Assert.Equal(["saved", "skipped"], Names(saved));
        Assert.Equal((2, 0), (saved["saved"]!.GetValue<int>(), saved["skipped"]!.GetValue<int>()));

        var list = await api.OkAsync(HttpMethod.Get, Results, token);
        Assert.Equal(["results"], Names(list));
        var summaries = list["results"]!.AsArray().Select(node => node!.AsObject()).ToList();
        Assert.Equal([1002L, 1001L], summaries.Select(summary => summary["id"]!.GetValue<long>()));
        Assert.All(summaries, summary =>
            Assert.Equal(["id", "finishedAt", "setup", "correct", "total", "percent", "elapsedMs", "topics"], Names(summary)));
        Assert.Equal((0, 2, 0), Score(summaries[0]));
        Assert.Equal((3, 6, 50), Score(summaries[1]));

        var entry = await api.OkAsync(HttpMethod.Get, $"{Results}/1001", token);
        Assert.Equal(["id", "finishedAt", "setup", "correct", "total", "percent", "elapsedMs", "topics", "answers"], Names(entry));
        Assert.Equal(1001L, entry["id"]!.GetValue<long>());
        Assert.Equal(Start.AddMinutes(-10), entry["finishedAt"]!.GetValue<DateTimeOffset>());
        Assert.Equal(61_000L, entry["elapsedMs"]!.GetValue<long>());
        // PRP-069: an upload without setup.stackId reads back with "stackId": null.
        Assert.Equal(Setup(answers).With("stackId", (JsonNode?)null).ToJsonString(), entry["setup"]!.ToJsonString());
        Assert.Equal(AnswersJson(answers).ToJsonString(), entry["answers"]!.ToJsonString());
        // Topics of the questions in the database: the first topic 3 of 3, the second 0 of 3 — weakest first.
        var topics = entry["topics"]!.AsArray().Select(node => node!.AsObject()).ToList();
        Assert.Equal(
            [(picked[3].TopicId, 0, 3), (picked[0].TopicId, 3, 3)],
            topics.Select(topic => (topic["topicId"]!.GetValue<string>(), topic["correct"]!.GetValue<int>(), topic["total"]!.GetValue<int>())));

        // ?lang does not change what is stored or returned: only ids and numbers.
        Assert.Equal(entry.ToJsonString(), (await api.OkAsync(HttpMethod.Get, $"{Results}/1001?lang=en", token)).ToJsonString());
        Assert.Equal(list.ToJsonString(), (await api.OkAsync(HttpMethod.Get, $"{Results}?lang=uk", token)).ToJsonString());

        // The questions of the results are seen now, and the export carries both. 1002 repeats two questions of the
        // first topic, so that topic starts a new round with them (spec 3.5); the second topic keeps all of 1001.
        var export = await api.OkAsync(HttpMethod.Get, "/api/me/export", token);
        Assert.Equal(2, export["results"]!.AsArray().Count);
        Assert.Equal(picked.Take(2).Concat(picked.Skip(3)).Select(question => question.Id).Order(StringComparer.Ordinal),
            export["seenQuestionIds"]!.AsArray().Select(id => id!.GetValue<string>()));
    }

    public static TheoryData<string, string> InvalidResults => new()
    {
        { "key-out-of-range", "Results.InvalidSelectedKeys" },
        { "unknown-question", "Results.QuestionNotFound" },
        { "no-questions", "Results.QuestionCountOutOfRange" },
        { "101-questions", "Results.QuestionCountOutOfRange" },
        { "finished-in-10-minutes", "Results.InvalidFinishedAt" },
        { "unknown-field", "Results.FieldNotFound" },
        { "duplicate-id", "Results.DuplicateId" },
        { "duplicate-question", "Results.DuplicateQuestion" },
        { "elapsed-over-24-hours", "Results.ElapsedOutOfRange" },
    };

    [Theory]
    [MemberData(nameof(InvalidResults))]
    public async Task One_invalid_result_fails_the_whole_batch_with_its_code_and_saves_nothing(string kind, string code)
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var picked = TwoTopics(questions, 2, 2);
        var answers = picked.Select(question => (question, Right(question))).ToList();
        var valid = Entry(1, Start.AddMinutes(-30), answers);
        var bad = kind switch
        {
            "key-out-of-range" => Entry(2, Start, [(picked[0], [picked[0].Options.Count])]),
            "unknown-question" => Entry(2, Start, [(picked[0] with { Id = "nope-001" }, [0])]),
            "no-questions" => Entry(2, Start, []),
            // A valid setup, so the count of answers is what fails.
            "101-questions" => Entry(2, Start, Enumerable.Range(0, 101).Select(index => (picked[0] with { Id = $"q-{index}" }, Array.Empty<int>())).ToList())
                .With("setup", Setup(answers)),
            "finished-in-10-minutes" => Entry(2, Start.AddMinutes(10), answers),
            "unknown-field" => Entry(2, Start, answers).With("setup", Setup(answers, fieldId: "nofield")),
            "duplicate-id" => Entry(1, Start, answers),
            "duplicate-question" => Entry(2, Start, [answers[0], answers[0]]),
            "elapsed-over-24-hours" => Entry(2, Start, answers).With("elapsedMs", 86_400_001L),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var (status, body) = await api.SendAsync(HttpMethod.Post, Results, token, Batch(valid, bad));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        var error = JsonNode.Parse(body)!.AsObject();
        Assert.Equal(["code", "message"], Names(error));
        Assert.Equal(code, error["code"]!.GetValue<string>());
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" """));
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserSeenQuestions" """));
    }

    [Fact]
    public async Task Batch_of_0_or_51_results_or_without_results_is_400_and_finished_5_minutes_ahead_is_accepted()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var answers = TwoTopics(questions, 1, 1).Select(question => (question, Right(question))).ToList();

        foreach (var json in new[]
                 {
                     """{"results":[]}""",
                     "{}",
                     Batch(Enumerable.Range(1, 51).Select(id => Entry(id, Start, answers)).ToArray()),
                 })
        {
            var (status, body) = await api.SendAsync(HttpMethod.Post, Results, token, json);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal("Results.BatchOutOfRange", JsonNode.Parse(body)!["code"]!.GetValue<string>());
        }

        var ahead = await api.OkAsync(HttpMethod.Post, Results, token, Batch(Entry(7, Start.AddMinutes(5), answers)));
        Assert.Equal(1, ahead["saved"]!.GetValue<int>());
    }

    [Fact]
    public async Task Repeating_a_batch_saves_nothing_new_and_never_changes_a_stored_result()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var picked = TwoTopics(questions, 2, 2);
        var right = picked.Select(question => (question, Right(question))).ToList();
        var wrong = picked.Select(question => (question, Wrong(question))).ToList();
        var batch = Batch(Entry(1, Start.AddMinutes(-3), right), Entry(2, Start.AddMinutes(-2), right));

        await api.OkAsync(HttpMethod.Post, Results, token, batch);
        var before = await api.OkAsync(HttpMethod.Get, $"{Results}/1", token);
        var again = await api.OkAsync(HttpMethod.Post, Results, token, batch);
        // The retry after a dropped connection may differ (another device copy): the stored one stays.
        var changed = await api.OkAsync(HttpMethod.Post, Results, token,
            Batch(Entry(1, Start.AddMinutes(-1), wrong), Entry(3, Start.AddMinutes(-1), wrong)));

        Assert.Equal((0, 2), (again["saved"]!.GetValue<int>(), again["skipped"]!.GetValue<int>()));
        Assert.Equal((1, 1), (changed["saved"]!.GetValue<int>(), changed["skipped"]!.GetValue<int>()));
        Assert.Equal(3L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" """));
        Assert.Equal(before.ToJsonString(), (await api.OkAsync(HttpMethod.Get, $"{Results}/1", token)).ToJsonString());
    }

    [Fact]
    public async Task Stack_id_of_the_setup_is_kept_and_returned_and_an_old_row_without_it_reads_as_null()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var answers = TwoTopics(questions, 1, 1).Select(question => (question, Right(question))).ToList();
        var withStack = Entry(1, Start.AddMinutes(-3), answers).With("setup", Setup(answers).With("stackId", "s1"));
        var withNull = Entry(2, Start.AddMinutes(-2), answers).With("setup", Setup(answers).With("stackId", (JsonNode?)null));
        var without = Entry(3, Start.AddMinutes(-1), answers);

        var saved = await api.OkAsync(HttpMethod.Post, Results, token, Batch(withStack, withNull, without));
        Assert.Equal(3, saved["saved"]!.GetValue<int>());

        Assert.Equal("s1", (await api.OkAsync(HttpMethod.Get, $"{Results}/1", token))["setup"]!["stackId"]!.GetValue<string>());
        var list = (await api.OkAsync(HttpMethod.Get, Results, token))["results"]!.AsArray().Select(node => node!.AsObject()).ToList();
        Assert.Equal([3L, 2L, 1L], list.Select(summary => summary["id"]!.GetValue<long>()));
        Assert.Equal("s1", list[2]["setup"]!["stackId"]!.GetValue<string>());
        foreach (var summary in list.Take(2))
        {
            var setup = summary["setup"]!.AsObject();
            Assert.True(setup.ContainsKey("stackId"));
            Assert.Null(setup["stackId"]);
        }

        // A row stored before PRP-069 has no key in jsonb at all.
        Assert.Equal(1L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" WHERE "ClientId" = 1 AND "Setup" ? 'stackId'"""));
        await PostgresFixture.ExecuteAsync(db, """UPDATE "TestResults" SET "Setup" = "Setup" - 'stackId' - 'StackId' WHERE "ClientId" = 1""");
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" WHERE "ClientId" = 1 AND ("Setup" ? 'stackId' OR "Setup" ? 'StackId')"""));
        var old = (await api.OkAsync(HttpMethod.Get, $"{Results}/1", token))["setup"]!.AsObject();
        Assert.True(old.ContainsKey("stackId"));
        Assert.Null(old["stackId"]);

        // Idempotency: the same id with another stack is skipped, the stored one stays.
        var before = await api.OkAsync(HttpMethod.Get, $"{Results}/2", token);
        var again = await api.OkAsync(HttpMethod.Post, Results, token,
            Batch(Entry(2, Start.AddMinutes(-2), answers).With("setup", Setup(answers).With("stackId", "s2"))));
        Assert.Equal((0, 1), (again["saved"]!.GetValue<int>(), again["skipped"]!.GetValue<int>()));
        Assert.Equal(before.ToJsonString(), (await api.OkAsync(HttpMethod.Get, $"{Results}/2", token)).ToJsonString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Stack_id_that_is_empty_or_over_100_characters_is_400_invalid_setup(int length)
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var answers = TwoTopics(questions, 1, 1).Select(question => (question, Right(question))).ToList();
        var bad = Entry(1, Start, answers).With("setup", Setup(answers).With("stackId", new string('s', length)));

        var (status, body) = await api.SendAsync(HttpMethod.Post, Results, token, Batch(bad));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Results.InvalidSetup", JsonNode.Parse(body)!["code"]!.GetValue<string>());
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" """));
    }

    [Fact]
    public async Task Stack_id_of_exactly_100_characters_is_accepted()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var answers = TwoTopics(questions, 1, 1).Select(question => (question, Right(question))).ToList();
        var stack = new string('s', 100);

        await api.OkAsync(HttpMethod.Post, Results, token,
            Batch(Entry(1, Start, answers).With("setup", Setup(answers).With("stackId", stack))));

        Assert.Equal(stack, (await api.OkAsync(HttpMethod.Get, $"{Results}/1", token))["setup"]!["stackId"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_201st_result_pushes_out_the_oldest_by_finished_at()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var answers = TwoTopics(questions, 1, 1).Select(question => (question, Right(question))).ToList();

        // Ids and times disagree on purpose: id 1 finished last, id 200 first, so the oldest is id 200.
        for (var batch = 0; batch < 4; batch++)
        {
            var entries = Enumerable.Range(batch * 50 + 1, 50)
                .Select(id => Entry(id, Start.AddHours(-1).AddMinutes(-id), answers))
                .ToArray();
            Assert.Equal(50, (await api.OkAsync(HttpMethod.Post, Results, token, Batch(entries)))["saved"]!.GetValue<int>());
        }

        Assert.Equal(200L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" """));
        await api.OkAsync(HttpMethod.Post, Results, token, Batch(Entry(500, Start, answers)));

        Assert.Equal(200L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" """));
        Assert.Equal(HttpStatusCode.NotFound, (await api.SendAsync(HttpMethod.Get, $"{Results}/200", token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, $"{Results}/199", token)).Status);
        var ids = (await api.OkAsync(HttpMethod.Get, Results, token))["results"]!.AsArray()
            .Select(node => node!["id"]!.GetValue<long>()).ToList();
        Assert.Equal([500L, .. Enumerable.Range(1, 199).Select(id => (long)id)], ids);
    }

    [Fact]
    public async Task Results_of_one_user_are_invisible_to_another_and_clearing_touches_only_ones_own()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var mine = await api.SignInAsync("sub-1");
        var theirs = await api.SignInAsync("sub-2");
        var answers = TwoTopics(questions, 1, 1).Select(question => (question, Right(question))).ToList();
        await api.OkAsync(HttpMethod.Post, Results, mine, Batch(Entry(1000, Start, answers)));
        await api.OkAsync(HttpMethod.Post, Seen, mine, """{"questionIds":["a-1","a-2"]}""");
        await api.OkAsync(HttpMethod.Post, Results, theirs, Batch(Entry(2000, Start, answers)));

        var (status, body) = await api.SendAsync(HttpMethod.Get, $"{Results}/1000", theirs);
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("Results.NotFound", JsonNode.Parse(body)!["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, (await api.SendAsync(HttpMethod.Get, $"{Results}/999", mine)).Status);
        Assert.Equal([2000L], (await api.OkAsync(HttpMethod.Get, Results, theirs))["results"]!.AsArray().Select(node => node!["id"]!.GetValue<long>()));

        var (cleared, clearedBody) = await api.SendAsync(HttpMethod.Delete, Results, theirs);
        Assert.Equal(HttpStatusCode.NoContent, cleared);
        Assert.Equal("", clearedBody);
        Assert.Empty((await api.OkAsync(HttpMethod.Get, Results, theirs))["results"]!.AsArray());
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, $"{Results}/1000", mine)).Status);
        var userId = await UserIdAsync(db, "sub-1");
        var otherId = await UserIdAsync(db, "sub-2");
        Assert.Equal(4L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "UserSeenQuestions" WHERE "UserId" = '{userId}'"""));
        Assert.Equal(0L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "UserSeenQuestions" WHERE "UserId" = '{otherId}'"""));

        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, Results, mine)).Status);
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "TestResults" """));
        Assert.Equal(0L, await ScalarAsync<long>(db, """SELECT count(*) FROM "UserSeenQuestions" """));
        Assert.Equal(2L, await ScalarAsync<long>(db, """SELECT count(*) FROM "Users" """));
    }

    [Fact]
    public async Task Every_history_endpoint_without_a_valid_token_is_401_with_no_body()
    {
        var (db, _) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        await api.SignInAsync("sub-1");

        foreach (var token in new[] { null, "garbage" })
        {
            foreach (var (method, path, json) in new (HttpMethod, string, string?)[]
                     {
                         (HttpMethod.Get, Results, null),
                         (HttpMethod.Get, $"{Results}/1", null),
                         (HttpMethod.Post, Results, """{"results":[]}"""),
                         (HttpMethod.Post, Seen, """{"questionIds":[]}"""),
                         (HttpMethod.Delete, Results, null),
                     })
            {
                var (status, body) = await api.SendAsync(method, path, token, json);
                Assert.Equal(HttpStatusCode.Unauthorized, status);
                Assert.Equal("", body);
            }
        }
    }

    [Fact]
    public async Task Seen_upload_skips_duplicates_and_known_ids_and_stops_at_10_000_per_account()
    {
        var (db, _) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var userId = await UserIdAsync(db, "sub-1");

        var first = await api.OkAsync(HttpMethod.Post, Seen, token, """{"questionIds":["a","b","a"]}""");
        var second = await api.OkAsync(HttpMethod.Post, Seen, token, """{"questionIds":["b","c"]}""");
        Assert.Equal((2, 1), (first["saved"]!.GetValue<int>(), first["skipped"]!.GetValue<int>()));
        Assert.Equal((1, 1), (second["saved"]!.GetValue<int>(), second["skipped"]!.GetValue<int>()));

        // 3 stored + 9 998 new = 10 001: refused as a whole.
        var (over, overBody) = await api.SendAsync(HttpMethod.Post, Seen, token, SeenJson(9_998));
        Assert.Equal(HttpStatusCode.BadRequest, over);
        Assert.Equal("Seen.TooMany", JsonNode.Parse(overBody)!["code"]!.GetValue<string>());
        Assert.Equal(3L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "UserSeenQuestions" WHERE "UserId" = '{userId}'"""));

        // 3 + 9 997 = exactly 10 000.
        Assert.Equal(9_997, (await api.OkAsync(HttpMethod.Post, Seen, token, SeenJson(9_997)))["saved"]!.GetValue<int>());
        Assert.Equal(10_000L, await ScalarAsync<long>(db, $"""SELECT count(*) FROM "UserSeenQuestions" WHERE "UserId" = '{userId}'"""));

        // Already-seen ids only: nothing to add, so the full account does not fail.
        Assert.Equal(0, (await api.OkAsync(HttpMethod.Post, Seen, token, """{"questionIds":["a"]}"""))["saved"]!.GetValue<int>());

        foreach (var (json, code) in new[]
                 {
                     (SeenJson(10_001, prefix: "n"), "Seen.TooMany"),
                     ($$"""{"questionIds":["{{new string('x', 101)}}"]}""", "Seen.InvalidId"),
                     ("""{"questionIds":[""]}""", "Seen.InvalidId"),
                     ("{}", "Seen.QuestionIdsRequired"),
                 })
        {
            var (status, body) = await api.SendAsync(HttpMethod.Post, Seen, token, json);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(code, JsonNode.Parse(body)!["code"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Signed_in_test_takes_exactly_the_questions_the_account_has_not_seen()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var (topicId, levelId) = questions.Where(question => question.IsActive)
            .GroupBy(question => (question.TopicId, question.LevelId))
            .First(group => group.Count() >= 6).Key;
        var topic = questions.Where(question => question.TopicId == topicId).Select(question => question.Id).ToList();
        var unseen = questions.Where(question => question.IsActive && question.TopicId == topicId && question.LevelId == levelId)
            .Select(question => question.Id).Take(3).ToList();
        var seenJson = new JsonObject
        {
            ["questionIds"] = new JsonArray(topic.Except(unseen).Select(id => (JsonNode)id).ToArray()),
        }.ToJsonString();
        await api.OkAsync(HttpMethod.Post, Seen, token, seenJson);
        var request = new JsonObject
        {
            ["fieldId"] = "it",
            ["levelIds"] = new JsonArray(levelId),
            ["topics"] = new JsonArray(new JsonObject { ["topicId"] = topicId, ["count"] = 3 }),
        };

        // The same seeded Random moves on between requests, so each one draws differently.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var test = await api.OkAsync(HttpMethod.Post, "/api/tests", token, request.ToJsonString());
            Assert.Equal(unseen.Order(StringComparer.Ordinal), Ids(test).Order(StringComparer.Ordinal));
        }

        // An empty body list changes nothing; a client list on top merges with the account's.
        var withBody = (JsonObject)request.DeepClone();
        withBody["excludeQuestionIds"] = new JsonArray(topic.Except(unseen).Take(2).Select(id => (JsonNode)id).ToArray());
        Assert.Equal(unseen.Order(StringComparer.Ordinal),
            Ids(await api.OkAsync(HttpMethod.Post, "/api/tests", token, withBody.ToJsonString())).Order(StringComparer.Ordinal));

        // A stale or made-up token builds the test as for an anonymous user: 200, never 401.
        foreach (var bad in new[] { "garbage", "" })
        {
            var anonymous = await api.OkAsync(HttpMethod.Post, "/api/tests", bad, request.ToJsonString());
            Assert.Equal(3, Ids(anonymous).Count);
        }

        await api.SendAsync(HttpMethod.Delete, "/api/auth/session", token);
        Assert.Equal(3, Ids(await api.OkAsync(HttpMethod.Post, "/api/tests", token, request.ToJsonString())).Count);
    }

    [Fact]
    public async Task Deactivated_question_keeps_its_old_result_readable_and_may_still_be_saved()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var picked = TwoTopics(questions, 1, 1);
        var answers = picked.Select(question => (question, Right(question))).ToList();
        await api.OkAsync(HttpMethod.Post, Results, token, Batch(Entry(1, Start.AddMinutes(-1), answers)));
        var before = await api.OkAsync(HttpMethod.Get, $"{Results}/1", token);

        await PostgresFixture.ExecuteAsync(db, $"""UPDATE "Questions" SET "IsActive" = false WHERE "Id" = '{picked[0].Id}'""");

        Assert.Equal(before.ToJsonString(), (await api.OkAsync(HttpMethod.Get, $"{Results}/1", token)).ToJsonString());
        Assert.Single((await api.OkAsync(HttpMethod.Get, Results, token))["results"]!.AsArray());
        var later = await api.OkAsync(HttpMethod.Post, Results, token, Batch(Entry(2, Start, answers)));
        Assert.Equal(1, later["saved"]!.GetValue<int>());
        Assert.Equal((2, 2, 100), Score(await api.OkAsync(HttpMethod.Get, $"{Results}/2", token)));
    }

    [Fact]
    public async Task Batch_of_50_results_of_100_questions_with_the_longest_real_ids_fits_into_1_mb()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        // The longest real ids: the worst case of a real upload, every answer with 3 keys and a full setup.
        var hundred = questions.OrderByDescending(question => question.Id.Length).Take(100)
            .Select(question => (question, (int[])[0, 1, 2])).ToList();
        var entries = Enumerable.Range(1, 50)
            .Select(id => Entry(1_764_496_800_000L + id, Start.AddMinutes(-id), hundred,
                new JsonObject { ["correct"] = 100, ["total"] = 100, ["percent"] = 100 }))
            .ToArray();
        var json = Batch(entries);
        var size = Encoding.UTF8.GetByteCount(json);

        Assert.True(size < 1024 * 1024, $"{size} bytes");
        var saved = await api.OkAsync(HttpMethod.Post, Results, token, json);
        Assert.Equal(50, saved["saved"]!.GetValue<int>());
        TestContext.Current.SendDiagnosticMessage($"50 x 100 batch: {size} bytes");
    }

    // ---- helpers ----

    internal sealed record Q(string Id, string TopicId, string LevelId, bool IsActive, IReadOnlyList<QuestionOption> Options)
    {
        public int Count => Options.Count;
    }

    [Fact]
    public async Task A_result_with_a_seen_question_starts_a_new_round_of_its_topic_only_and_a_repeat_changes_nothing()
    {
        var (db, questions) = await SeededAsync();
        await using var api = new AccountTestApi(db);
        var token = await api.SignInAsync("sub-1");
        var picked = TwoTopics(questions, 3, 2);
        var (a0, a1, a2, b0, b1) = (picked[0], picked[1], picked[2], picked[3], picked[4]);
        List<(Q, int[])> Answered(params Q[] shown) => shown.Select(question => (question, Right(question))).ToList();
        async Task<string[]> SeenAsync() =>
            (await api.OkAsync(HttpMethod.Get, "/api/me/export", token))["seenQuestionIds"]!.AsArray()
            .Select(id => id!.GetValue<string>()).ToArray();
        string[] Sorted(params Q[] seen) => seen.Select(question => question.Id).Order(StringComparer.Ordinal).ToArray();

        // Listed newest first: the older result still counts first, so a1 is seen when the newer one comes.
        await api.OkAsync(HttpMethod.Post, Results, token, Batch(
            Entry(2, Start.AddMinutes(-1), Answered(a1, a2, b1)),
            Entry(1, Start.AddMinutes(-5), Answered(a0, a1, b0))));

        // Topic A ran out of unseen questions (a1 again), so its round starts over with the newer test; B just grows.
        Assert.Equal(Sorted(a1, a2, b0, b1), await SeenAsync());

        // A retry of a saved result is skipped and does not start a round again.
        await api.OkAsync(HttpMethod.Post, Results, token, Batch(Entry(1, Start.AddMinutes(-5), Answered(a0, a1, b0))));
        Assert.Equal(Sorted(a1, a2, b0, b1), await SeenAsync());
    }

    private async Task<(string Db, IReadOnlyList<Q> Questions)> SeededAsync()
    {
        var db = await postgres.CreateDatabaseAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ApiFactory.ConnectionStringKey] = db })
            .Build();
        var services = new ServiceCollection();
        services.AddApplication().AddInfrastructure(configuration);
        await using (var provider = services.BuildServiceProvider())
        {
            await using var scope = provider.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ImportContentCommand, ImportSummary>>();
            var result = await handler.Handle(new ImportContentCommand(RealContentDirectory()), TestContext.Current.CancellationToken);
            Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        }

        await using var context = PostgresFixture.CreateContext(db);
        var questions = await context.Questions.AsNoTracking()
            .Where(question => question.FieldId == "it")
            .OrderBy(question => question.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
        return (db, questions.Select(question => new Q(question.Id, question.TopicId, question.LevelId, question.IsActive, question.Options)).ToList());
    }

    /// <summary><paramref name="first"/> active questions of one topic, then <paramref name="second"/> of another.</summary>
    private static List<Q> TwoTopics(IReadOnlyList<Q> questions, int first, int second)
    {
        var byTopic = questions.Where(question => question.IsActive).GroupBy(question => question.TopicId)
            .Where(group => group.Count() >= Math.Max(first, second)).Take(2).ToList();
        return [.. byTopic[0].Take(first), .. byTopic[1].Take(second)];
    }

    private static int[] Right(Q question) =>
        Enumerable.Range(0, question.Count).Where(key => question.Options[key].IsCorrect).ToArray();

    /// <summary>A wrong option for single, a strict subset (one correct option) for multiple.</summary>
    private static int[] Wrong(Q question)
    {
        var right = Right(question);
        return right.Length > 1 ? [right[0]] : [Enumerable.Range(0, question.Count).First(key => !question.Options[key].IsCorrect)];
    }

    private static JsonObject Setup(IReadOnlyList<(Q Question, int[] Keys)> answers, string fieldId = "it") => new()
    {
        ["fieldId"] = fieldId,
        ["levelIds"] = new JsonArray(answers.Select(answer => answer.Question.LevelId).Distinct().Select(id => (JsonNode)id).ToArray()),
        ["topics"] = new JsonArray(answers.GroupBy(answer => answer.Question.TopicId)
            .Select(group => (JsonNode)new JsonObject { ["topicId"] = group.Key, ["count"] = group.Count() }).ToArray()),
        ["timerEnabled"] = true,
    };

    private static JsonArray AnswersJson(IReadOnlyList<(Q Question, int[] Keys)> answers) =>
        new(answers.Select(answer => (JsonNode)new JsonObject
        {
            ["questionId"] = answer.Question.Id,
            ["selectedKeys"] = new JsonArray(answer.Keys.Select(key => (JsonNode)key).ToArray()),
        }).ToArray());

    private static JsonObject Entry(
        long id, DateTimeOffset finishedAt, IReadOnlyList<(Q Question, int[] Keys)> answers, JsonObject? extra = null)
    {
        var entry = new JsonObject
        {
            ["id"] = id,
            // As the frontend writes it: toISOString(), UTC with Z.
            ["finishedAt"] = finishedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            ["setup"] = Setup(answers),
            ["elapsedMs"] = 61_000,
            ["answers"] = AnswersJson(answers),
        };
        foreach (var (name, value) in extra ?? new JsonObject())
        {
            entry[name] = value?.DeepClone();
        }

        return entry;
    }

    private static string Batch(params JsonObject[] entries) =>
        new JsonObject { ["results"] = new JsonArray(entries.Select(entry => (JsonNode)entry.DeepClone()).ToArray()) }.ToJsonString();

    private static string SeenJson(int count, string prefix = "s") =>
        new JsonObject
        {
            ["questionIds"] = new JsonArray(Enumerable.Range(0, count).Select(index => (JsonNode)$"{prefix}-{index}").ToArray()),
        }.ToJsonString();

    private static (int Correct, int Total, int Percent) Score(JsonObject result) =>
        (result["correct"]!.GetValue<int>(), result["total"]!.GetValue<int>(), result["percent"]!.GetValue<int>());

    private static List<string> Ids(JsonObject test) =>
        test["questions"]!.AsArray().Select(question => question!["id"]!.GetValue<string>()).ToList();

    private static string[] Names(JsonObject node) => node.Select(pair => pair.Key).ToArray();

    private static async Task<Guid> UserIdAsync(string db, string subject) =>
        await ScalarAsync<Guid>(db, $"""SELECT "UserId" FROM "UserIdentities" WHERE "Subject" = '{subject}'""");
}

internal static class HistoryJsonEdits
{
    public static JsonObject With(this JsonObject node, string name, JsonNode? value)
    {
        node[name] = value;
        return node;
    }
}
