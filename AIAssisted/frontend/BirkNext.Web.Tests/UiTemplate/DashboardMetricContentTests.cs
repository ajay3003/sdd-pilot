using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

[Trait("Category", "UiTemplate")]
public sealed class DashboardMetricContentTests : BunitContext
{
    public DashboardMetricContentTests() => Services.AddBirkNextUi();

    [Fact]
    public void Rich_dashboard_metric_content_stays_inside_one_kit_tile()
    {
        RenderFragment content = builder =>
        {
            builder.OpenComponent<Metric>(0);
            builder.AddAttribute(1, nameof(Metric.Label), "Test cases");
            builder.AddAttribute(2, nameof(Metric.Class), "ui-dashboard-tile");
            builder.AddAttribute(3, nameof(Metric.ChildContent), (RenderFragment)(metric =>
            {
                metric.OpenComponent<DashboardMetricContent>(0);
                metric.AddAttribute(1, nameof(DashboardMetricContent.ChildContent), (RenderFragment)(body => body.AddContent(0, "8 ready")));
                metric.CloseComponent();
            }));
            builder.CloseComponent();
        };

        var cut = Render<DashboardPage>(p => p.Add(x => x.Title, "Test overview")
            .Add(x => x.Kpis, content)
            .Add(x => x.Tiles, (IReadOnlyList<DashboardTile>?)null));

        var tile = cut.Find("[data-ui-slot=kpis] .ui-metric");
        tile.QuerySelectorAll(".ui-metric").Should().BeEmpty("rich content belongs inside the single kit tile, not another tile");
        tile.QuerySelector(".ui-metric-label")!.TextContent.Should().Be("Test cases");
        tile.QuerySelector("[data-ui-dashboard-metric-content]")!.TextContent.Should().Be("8 ready");
    }
}
