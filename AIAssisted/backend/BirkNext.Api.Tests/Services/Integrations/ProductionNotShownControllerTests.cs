using System.Reflection;
using System.Text.Json;
using BirkNext.Api.Controllers;
using BirkNext.Api.Filters;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.SourceAnalysis.GeneratedDocumentation;
using BirkNext.Integrations;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace BirkNext.Api.Tests.Services.Integrations;

/// <summary>
/// 2026-12-14 «Don't show production infrastructure», third round: the remaining controllers that send snapshot content to the browser.
/// One test per changed controller: the read endpoint carries [ProductionNotShown] and, run through it, sends nothing from production
/// (synthetic «shop» project with appsettings.Production.json, a prod pipeline stage, a README and prod tfvars).
/// Left alone on purpose (ids or content go back to the API): SourceContext (repository keys → history/baseline), SourceIntegrations
/// (candidates become catalog integrations), evidence-bindings List (integration ids → Set), generated-documentation Structure (client text).
/// </summary>
public sealed class ProductionNotShownControllerTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static object? Filtered(MethodInfo action, IActionResult result)
    {
        action.GetCustomAttribute<ProductionNotShownAttribute>().Should().NotBeNull($"{action.Name} sends snapshot content to the browser");
        var context = new ResultExecutingContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()), [], result, controller: new object());
        new ProductionNotShownAttribute().OnResultExecuting(context);
        return ((ObjectResult)context.Result).Value;
    }

    [Fact]
    public async Task Evidence_binding_configuration_values_offer_no_production_value()
    {
        using var db = SnapshotProductionScrubTests.NewDb();
        var store = new IqrSourceStore(db);
        // The production server has no «prod» in its host: only its declared role keeps it out.
        var snapshot = await SnapshotProductionScrubTests.StoreAsync(store, ("api/shop.json", """
            { "openapi": "3.0.1", "info": { "title": "Shop API", "version": "1.0.0" },
              "servers": [ { "url": "https://orders.example.invalid", "description": "Production" }, { "url": "https://shop-qa.example.test", "description": "QA test environment" } ],
              "paths": { "/shop/orders": { "get": { "responses": { "200": { "description": "ok" } } } } } }
            """));
        var bindings = new Mock<IIntegrationEvidenceBindingStore>();
        bindings.Setup(b => b.ListAsync("env-qa", It.IsAny<CancellationToken>()))
            .ReturnsAsync([IntegrationEvidenceBinding.For("env-qa", "shop-api", snapshot, DateTimeOffset.UtcNow)]);
        var controller = new IntegrationEvidenceBindingsController(bindings.Object);

        var response = await controller.ConfigurationValues("shop-api", "env-qa", store, CancellationToken.None);
        var value = Filtered(typeof(IntegrationEvidenceBindingsController).GetMethod(nameof(IntegrationEvidenceBindingsController.ConfigurationValues))!, response.Result!);
        var json = JsonSerializer.Serialize(value, Web);
        SnapshotProductionScrubTests.LeaksIn(json).Should().BeEmpty();
        json.Should().NotContain("orders.example.invalid", "a value declared for production is never offered");
        json.Should().Contain("shop-qa.example.test", "QA values are still offered");
        typeof(IntegrationEvidenceBindingsController).GetMethod(nameof(IntegrationEvidenceBindingsController.List))!.GetCustomAttribute<ProductionNotShownAttribute>()
            .Should().BeNull("its integration ids go back to Set unchanged");
    }

    [Fact]
    public async Task Generated_documentation_run_sends_no_production_detail()
    {
        using var db = SnapshotProductionScrubTests.NewDb();
        var store = new IqrSourceStore(db);
        var snapshot = await SnapshotProductionScrubTests.StoreAsync(store);
        var controller = new GeneratedDocumentationController(new GeneratedDocumentationDiagnosticService(store, new MemoryCache(new MemoryCacheOptions())));

        var response = await controller.Run(new BirkNext.GeneratedDocumentation.GeneratedDocumentationDiagnosticRequest { SnapshotId = snapshot.Id }, CancellationToken.None);
        var value = Filtered(typeof(GeneratedDocumentationController).GetMethod(nameof(GeneratedDocumentationController.Run))!, response.Result!);
        SnapshotProductionScrubTests.LeaksIn(JsonSerializer.Serialize(value, Web)).Should().BeEmpty();
        value!.GetType().Should().Be(response.Result is ObjectResult o ? o.Value!.GetType() : typeof(object), "the same type goes out");
        typeof(GeneratedDocumentationController).GetMethod(nameof(GeneratedDocumentationController.Structure))!.GetCustomAttribute<ProductionNotShownAttribute>()
            .Should().BeNull("it parses the client's own text, not a snapshot");
    }
}
