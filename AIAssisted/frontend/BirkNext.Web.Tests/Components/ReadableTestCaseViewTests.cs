using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;

namespace BirkNext.Web.Tests.Components;

/// <summary>The readable view (2026-12-06) shows where / do / check with explained words, and switches to the text as the testplan stores it.</summary>
public sealed class ReadableTestCaseViewTests : BunitContext
{
    private static ReadableTestCase Case => ReadableTestWriter.Write("Renovate kjører", "Verifisere at pipelinen kjører", "• Lesetilgang til pipelines", null,
    [
        ("Åpne pipelinen for renovate-pipeline.yml.", "Pipelinen er planlagt kl. 03:00 UTC («always: true»). Kjøringen fullførte uten feil."),
        ("Bevis i BirkNext: Endpoint Discovery → «API calls» → åpne kallet.", "Svaret er 403."),
    ]);

    [Fact]
    public void The_readable_view_shows_goal_steps_checks_and_terms_and_switches_to_the_original()
    {
        RenderFragment original = b => { b.OpenElement(0, "ol"); b.AddAttribute(1, "data-testid", "orig"); b.CloseElement(); };
        var cut = Render<ReadableTestCaseView>(p => p.Add(x => x.Case, Case).Add(x => x.Original, original));

        cut.Find("[data-testid=rt-goal]").TextContent.Should().Be("Testen viser at pipelinen kjører");
        cut.FindAll("[data-testid=rt-step]").Should().HaveCount(2);
        cut.FindAll("[data-testid=rt-checks]")[0].QuerySelectorAll("li").Should().HaveCount(2);
        cut.Find("[data-testid=rt-details]").TextContent.Should().Contain("always: true");
        cut.Find("[data-testid=rt-evidence]");
        cut.Find("[data-testid=rt-where]").TextContent.Should().Contain("Endpoint Discovery").And.Contain("API calls");
        cut.FindAll("[data-testid=rt-checks]")[1].TextContent.Should().Contain("403 (ingen tilgang)");
        cut.Find("[data-testid=rt-terms]").TextContent.Should().Contain("Pipeline").And.Contain("UTC");
        cut.Find("[data-testid=rt-prepare]").TextContent.Should().Contain("Lesetilgang");

        cut.Find("[data-testid=rt-show-original]").Click();
        cut.Find("[data-testid=rt-case]").GetAttribute("data-mode").Should().Be("original");
        cut.Find("[data-testid=orig]");
        cut.FindAll("[data-testid=rt-step]").Should().BeEmpty();
        cut.Find("[data-testid=rt-show-readable]").Click();
        cut.FindAll("[data-testid=rt-step]").Should().HaveCount(2);
    }
}
