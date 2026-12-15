using BirkNext.Reviews;

namespace BirkNext.Ui;

/// <summary>2026-12-15: the sample data of the ReviewPage and Diagram cards in UiGallery (kept here, so the gallery's ReviewPage block stays one block).</summary>
internal static class ReviewGallerySample
{
    public static readonly IReadOnlyList<Diagram.DiagramNode> Nodes =
    [
        new("gateway", "Gateway", "entry"), new("orders", "Orders API", "service"), new("billing", "Billing API", "service"), new("queue", "orders-queue", "queue"),
    ];

    public static readonly IReadOnlyList<Diagram.DiagramEdge> Edges =
    [
        new("gateway", "orders", "route /orders"), new("gateway", "billing", "route /billing"), new("orders", "queue", "sends"),
    ];

    public static readonly IReadOnlyList<ReviewFinding> Findings =
    [
        new("timeout-qa", "Route has no timeout", ReviewSeverity.High, "Routes") { Environments = ["qa"], Fix = "Set a timeout on the route", Nodes = ["orders"], Evidence = [new("Route /orders", "gateway/appsettings.QA.json", 12)] },
        new("timeout-test", "Route has no timeout", ReviewSeverity.High, "Routes") { Environments = ["test"], Fix = "Set a timeout on the route", Nodes = ["orders"], Evidence = [new("Route /orders", "gateway/appsettings.TEST.json", 12)] },
        new("retry", "Retries without back-off", ReviewSeverity.Medium, "Resilience") { Environments = ["qa"], Fix = "Add exponential back-off", Nodes = ["billing"] },
    ];

    public static readonly ReviewCoverage Coverage = new(3, 4) { Unit = "routes", NotChecked = [new("Route /legacy", "its configuration could not be read")] };

    public static readonly IReadOnlyList<ReviewFinding> NoFindings = [];

    public static readonly ReviewCoverage PartialNoFindingsCoverage = new(2, 4) { Unit = "routes" };
}
