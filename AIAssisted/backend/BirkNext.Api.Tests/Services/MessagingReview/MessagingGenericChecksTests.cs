using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.MessagingReview;
using BirkNext.Integrations;
using BirkNext.MessagingReview;
using FluentAssertions;
using Xunit;
using F = BirkNext.Api.Tests.Services.MessagingReview.MessagingReviewFixture;

namespace BirkNext.Api.Tests.Services.MessagingReview;

/// <summary>
/// 2026-12-15 (user-approved checks from the SCIM adapter findings): M-PBC «Publish before commit» (High) and M-NOC «Topic or subscription with no
/// consumer in the code» (Medium; limit wording when the source set is partial). Generic: they run whatever framework sends. Small synthetic
/// sources only (never M2LB-derived).
/// </summary>
public sealed class MessagingGenericChecksTests
{
    private const string Dir = "UserService/src/Acme.UserService.Api/";

    private static IqrSourceSnapshot Snapshot(MessagingSourceEvidence evidence) => new()
    {
        Archive = new SourceArchive("acme.zip", new string('b', 64), 10, "acme.zip"), AnalyzedAt = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero), MessagingEvidence = evidence,
    };

    private static List<SourceFile> Service(string code, params SourceFile[] more) =>
    [
        new(Dir + "Acme.UserService.Api.csproj", F.Csproj("Azure.Messaging.ServiceBus", "Microsoft.EntityFrameworkCore")),
        new(Dir + "Program.cs", "var builder = WebApplication.CreateBuilder(args);\nbuilder.Build().Run();"),
        new(Dir + "Users.cs", code),
        .. more,
    ];

    private const string Publisher = """
        namespace Acme.UserService;
        public interface IEventPublisher { Task PublishAsync(string topic, object message, CancellationToken ct); }
        public static class Topics { public const string Users = "acme.users"; }
        """;

    private static string UserService(bool publishFirst) => $$"""
        namespace Acme.UserService;
        public class UserService
        {
            private readonly UserDb _db;
            private readonly IEventPublisher _publisher;
            public UserService(UserDb db, IEventPublisher publisher) { _db = db; _publisher = publisher; }

            public async Task DeactivateAsync(Guid id, CancellationToken ct)
            {
                await using var tx = await _db.Database.BeginTransactionAsync(ct);
                var user = await _db.Users.FindAsync(id);
                user.Active = false;
                {{(publishFirst ? "await _publisher.PublishAsync(Topics.Users, new UserDeactivated(id), ct);\n        await _db.SaveChangesAsync(ct);\n        await tx.CommitAsync(ct);" : "await _db.SaveChangesAsync(ct);\n        await tx.CommitAsync(ct);\n        await _publisher.PublishAsync(Topics.Users, new UserDeactivated(id), ct);")}}
            }
        }
        """;

    // ── M-PBC ────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void M_PBC_a_publish_before_the_save_is_a_high_finding_with_the_publish_and_save_lines()
    {
        var evidence = MessagingSourceAnalyzer.Analyze(Service(UserService(publishFirst: true), new SourceFile(Dir + "Publisher.cs", Publisher)));

        var site = evidence.PublishBeforeCommit.Should().ContainSingle().Subject;
        site.Name.Should().Be("UserService.DeactivateAsync");
        site.Publisher.Should().Be("IEventPublisher");
        site.Destination.Should().Be("acme.users", "the constant is resolved");
        site.InTransaction.Should().BeTrue();
        site.Publishes.Should().ContainSingle().Which.Line.Should().Be(13);
        site.Save.Line.Should().Be(14);
        site.Save.File.Should().Be(Dir + "Users.cs");

        var finding = MessagingReviewBuilder.Build(Snapshot(evidence)).Findings.Single(f => f.Kind == MessagingFindingKind.PublishBeforeCommit);
        finding.Severity.Should().Be(MessagingFindingSeverity.High);
        finding.Detail.Should().Contain(MessagingReviewText.PublishBeforeCommitText).And.Contain("publish after commit or use an outbox");
        finding.Evidence.Select(e => e.Line).Should().Equal(13, 14);
    }

    [Fact]
    public void M_PBC_a_save_before_the_publish_is_not_flagged()
    {
        var evidence = MessagingSourceAnalyzer.Analyze(Service(UserService(publishFirst: false), new SourceFile(Dir + "Publisher.cs", Publisher)));

        evidence.PublishBeforeCommit.Should().BeEmpty();
        MessagingReviewBuilder.Build(Snapshot(evidence)).Findings.Should().NotContain(f => f.Kind == MessagingFindingKind.PublishBeforeCommit);
    }

    [Fact]
    public void M_PBC_a_publish_after_the_save_but_before_the_transaction_commits_is_flagged()
    {
        // The message leaves before the transaction is committed: a rollback after it still loses the data the message announces.
        var code = UserService(publishFirst: false).Replace(
            "await tx.CommitAsync(ct);\n        await _publisher.PublishAsync(Topics.Users, new UserDeactivated(id), ct);",
            "await _publisher.PublishAsync(Topics.Users, new UserDeactivated(id), ct);\n        await tx.CommitAsync(ct);");
        code.Should().Contain("ct);\n        await tx.CommitAsync(ct);\n    ", "the fixture was rearranged");

        var evidence = MessagingSourceAnalyzer.Analyze(Service(code, new SourceFile(Dir + "Publisher.cs", Publisher)));

        evidence.PublishBeforeCommit.Should().ContainSingle().Which.InTransaction.Should().BeTrue();
    }

    [Fact]
    public void M_PBC_a_Wolverine_bus_with_a_durable_outbox_is_not_flagged()
    {
        const string program = """
            using Wolverine;
            var builder = WebApplication.CreateBuilder(args);
            builder.Host.UseWolverine(opts =>
            {
                opts.PersistMessagesWithSqlServer("db");
                opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
            });
            builder.Build().Run();
            """;
        const string code = """
            using Wolverine;
            namespace Acme.UserService;
            public record UserDeactivated(Guid Id);
            public class UserController(IMessageBus bus, UserDb db)
            {
                public async Task Delete(Guid id)
                {
                    await bus.PublishAsync(new UserDeactivated(id));
                    await db.SaveChangesAsync();
                }
            }
            """;
        var evidence = MessagingSourceAnalyzer.Analyze(
        [
            new(Dir + "Acme.UserService.Api.csproj", F.Csproj("WolverineFx.SqlServer")),
            new(Dir + "Program.cs", program),
            new(Dir + "Users.cs", code),
        ]);

        evidence.PublishBeforeCommit.Should().BeEmpty("the durable outbox holds the message until the data commits");
    }

    // ── M-NOC ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static SourceFile EmulatorConfig => new("AppHost/ConfigFiles/servicebus-config.json", """
        {
          "UserConfig": {
            "Namespaces": [
              {
                "Name": "local",
                "Topics": [
                  {
                    "Name": "acme.users",
                    "Subscriptions": [
                      { "Name": "audit" }
                    ]
                  }
                ]
              }
            ]
          }
        }
        """);

    private static string Consumer(string subscription) => $$"""
        using Azure.Messaging.ServiceBus;
        namespace Acme.AuditService;
        public class AuditWorker(ServiceBusClient client)
        {
            public ServiceBusProcessor Start() => client.CreateProcessor("acme.users", {{subscription}});
        }
        """;

    [Fact]
    public void M_NOC_a_declared_subscription_with_a_consumer_gives_nothing()
    {
        var evidence = MessagingSourceAnalyzer.Analyze(Service(Consumer("\"audit\""), EmulatorConfig));

        evidence.DeclaredEntities.Should().ContainSingle().Which.ConsumedBy.Should().NotBeNull();
        MessagingReviewBuilder.Build(Snapshot(evidence)).Findings.Should().NotContain(f => f.Kind == MessagingFindingKind.NoConsumer);
    }

    [Fact]
    public void M_NOC_a_declared_subscription_without_a_consumer_is_a_medium_finding_with_where_it_is_declared()
    {
        var evidence = MessagingSourceAnalyzer.Analyze(Service(Consumer("\"other\""), EmulatorConfig));

        var declared = evidence.DeclaredEntities.Should().ContainSingle().Subject;
        declared.Display.Should().Be("acme.users/audit");
        declared.Evidence.Line.Should().Be(10);
        declared.ConsumedBy.Should().BeNull();

        var finding = MessagingReviewBuilder.Build(Snapshot(evidence)).Findings.Single(f => f.Kind == MessagingFindingKind.NoConsumer);
        finding.Severity.Should().Be(MessagingFindingSeverity.Medium);
        finding.Detail.Should().StartWith("No consumer found in the analysed code (AppHost/ConfigFiles/servicebus-config.json:10)")
            .And.Contain(MessagingReviewText.NoConsumerLimit).And.NotContainEquivalentOf("does not exist").And.NotContain("source set is partial");
    }

    [Fact]
    public void M_NOC_a_partial_source_set_says_so_as_a_limit()
    {
        var evidence = MessagingSourceAnalyzer.Analyze(Service(Consumer("Environment.GetEnvironmentVariable(\"SUB\")"), EmulatorConfig));

        evidence.ComputedConsumers.Should().NotBeEmpty("the subscription name is decided at run time");
        var finding = MessagingReviewBuilder.Build(Snapshot(evidence)).Findings.Single(f => f.Kind == MessagingFindingKind.NoConsumer);
        finding.Detail.Should().Contain("Limit: the source set is partial").And.Contain("may be this one");
    }

    [Fact]
    public void A_snapshot_analysed_before_the_generic_checks_reports_them_as_not_checked()
    {
        var evidence = MessagingSourceAnalyzer.Analyze(F.Shop()) with { AnalyzerVersion = 1 };

        MessagingReviewBuilder.Build(Snapshot(evidence)).NotChecked.Select(g => g.Rule)
            .Should().Contain([MessagingReviewText.RulePublishBeforeCommit, MessagingReviewText.RuleConsumer]);
    }
}
