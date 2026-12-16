using BirkNext.Web.Pages;
using BirkNext.Integrations;
using BirkNext.Web.Services;
using BirkNext.Web.Services.SchemaStudio;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;
using System.Text;
using Moq;

namespace BirkNext.Web.Tests.Pages;

public sealed class SchemaStudioPageTests : BunitContext
{
    /// <summary>Opens a view through the two-level navigation: its area first, then the view.</summary>
    private static void OpenView(IRenderedComponent<SchemaStudio> page, string view)
    {
        var area = BirkNext.Web.Services.SchemaStudio.SchemaStudioNavigation.GroupOf(view).Name;
        page.FindAll("[data-testid=ss-group]").Single(b => b.TextContent == area).Click();
        page.FindAll("[data-testid=ss-view]").Single(b => b.GetAttribute("data-view") == view).Click();
    }

    [Fact]
    public void EmptyStateOffersGenericXsdAndPackageImport()
    {
        Services.AddSingleton(new SchemaStudioService());
        var page = Render<SchemaStudio>();

        Assert.Contains("Schema Studio", page.Markup);
        Assert.Contains("ss-readiness-pill", page.Markup);
        Assert.Contains("ss-readiness-card", page.Markup);
        Assert.Contains("Choose or import an XSD package", page.Markup);
        Assert.Contains("Choose one or more .xsd files", page.Markup);
        Assert.Contains("Choose an XSD ZIP package", page.Markup);
        Assert.Contains("Start with schema evidence", page.Markup);
        Assert.Contains("Create new XSD", page.Markup);
        Assert.DoesNotContain("Skolenærvær", page.Markup);
    }

    [Fact]
    public void ExistingSessionPackageShowsOverviewAndDistinctSchemaViews()
    {
        var service = new SchemaStudioService();
        service.Import(new Dictionary<string, string> { ["generic.xsd"] = "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"root\" type=\"xs:string\"/></xs:schema>" }, "generic.xsd");
        Services.AddSingleton(service);

        var page = Render<SchemaStudio>();

        Assert.Contains("generic", page.Markup);
        // Five areas at the first level; only the selected area's views at the second (default: Understand → Schema tree).
        Assert.Equal(["Understand", "Schema", "Inspect", "Design & Compare", "Validate & Test"], page.FindAll("[data-testid=ss-group]").Select(b => b.TextContent).ToArray());
        Assert.Equal(["Schema tree", "Overview", "Business structure", "Effective structure"], page.FindAll("[data-testid=ss-view]").Select(b => b.TextContent).ToArray());
        Assert.Equal("page", page.FindAll("[data-testid=ss-view]").Single(b => b.GetAttribute("data-view") == "Schema Tree").GetAttribute("aria-current"));
        // Every former view stays reachable through its area.
        foreach (var view in new[] { "Forretning", "Schema dependencies", "Effective Schema", "Generated Tests" })
        {
            OpenView(page, view);
            Assert.Equal("page", page.FindAll("[data-testid=ss-view]").Single(b => b.GetAttribute("data-view") == view).GetAttribute("aria-current"));
        }
    }

    [Fact]
    public void BuiltInProfileCanBeOpenedAndExportedWithoutRenderFailure()
    {
        var schemas = new SchemaStudioService();
        schemas.Import(new Dictionary<string, string> { ["generic.xsd"] = "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"root\" type=\"xs:string\"/></xs:schema>" }, "generic.xsd");
        Services.AddSingleton(schemas);
        Services.AddSingleton(new SchemaGenerationProfilesService());
        var page = Render<SchemaStudio>();

        OpenView(page, "Generation Profile");

        Assert.Contains("Generic valid (built-in)", page.Markup);
        Assert.Contains("Export selected profile", page.Markup);
        Assert.DoesNotContain("Seed for the new profile", page.Markup);
        page.Find("[data-testid=ss-profile-customize]").Click();
        Assert.Contains("Seed for the new profile", page.Markup);
    }

    [Fact]
    public void ProfilePickerHidesProfilesScopedToOtherProjects()
    {
        var schemas = new SchemaStudioService();
        var package = schemas.Import(new Dictionary<string, string>
        {
            ["generic.xsd"] = "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"root\" type=\"xs:string\"/></xs:schema>"
        }, "generic.xsd");
        var profiles = new SchemaGenerationProfilesService();
        profiles.Create("Other project profile", package.Fingerprint, "import:other", SchemaGenerationProfileKind.GenericValid, 1);
        profiles.Create("Same project profile", package.Fingerprint, null, SchemaGenerationProfileKind.GenericValid, 2);
        Services.AddSingleton(schemas);
        Services.AddSingleton(profiles);

        var page = Render<SchemaStudio>();
        OpenView(page, "Generation Profile");

        Assert.Contains("Same project profile", page.Markup);
        Assert.DoesNotContain("Other project profile", page.Markup);
    }

    [Fact]
    public void SavedProfileCanBeOpenedAndEditedWithoutChangingItsRules()
    {
        var schemas = new SchemaStudioService();
        var package = schemas.Import(new Dictionary<string, string>
        {
            ["generic.xsd"] = "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"root\" type=\"xs:string\"/></xs:schema>"
        }, "generic.xsd");
        var profiles = new SchemaGenerationProfilesService();
        var profile = profiles.Create("Original profile", package.Fingerprint, null, SchemaGenerationProfileKind.GenericValid, 17);
        var rule = new SchemaGenerationRule("/root", SchemaGenerationValueMode.Synthetic, MinimumLength: 3);
        profile = profiles.Edit(profile.Id, profile.Name, profile.Kind, profile.Seed, [rule]);
        Services.AddSingleton(schemas);
        Services.AddSingleton(profiles);

        var page = Render<SchemaStudio>();
        OpenView(page, "Generation Profile");
        page.Find("select[aria-label='Generation Profile']").Change(profile.Id.ToString("D"));
        page.FindAll("button").Single(button => button.TextContent.Contains("Load selected profile for editing", StringComparison.Ordinal)).Click();
        page.FindAll("label").Single(label => label.TextContent.Contains("Profile name", StringComparison.Ordinal)).QuerySelector("input")!.Change("Edited profile");
        page.FindAll("label").Single(label => label.TextContent.Contains("Seed of the selected profile", StringComparison.Ordinal)).QuerySelector("input")!.Change("29");
        page.FindAll("button").Single(button => button.TextContent.Contains("Update selected profile", StringComparison.Ordinal)).Click();

        var edited = Assert.Single(profiles.Profiles);
        Assert.Equal("Edited profile", edited.Name);
        Assert.Equal(29, edited.Seed);
        Assert.Equal([rule], edited.Rules);
        Assert.Contains("Profile updated", page.Markup);
    }

    [Fact]
    public void SourceAnalysisSnapshotOpensNestedIncludedSchemaWithImmutableProvenance()
    {
        const string xs = "http://www.w3.org/2001/XMLSchema";
        const string main = $"<xs:schema xmlns:xs=\"{xs}\" targetNamespace=\"urn:source\" xmlns=\"urn:source\" elementFormDefault=\"qualified\"><xs:include schemaLocation=\"types/common.xsd\"/><xs:element name=\"Root\" type=\"RootType\"/><xs:complexType name=\"RootType\"><xs:sequence><xs:element name=\"Code\" type=\"CommonCode\"/></xs:sequence></xs:complexType></xs:schema>";
        const string common = $"<xs:schema xmlns:xs=\"{xs}\" targetNamespace=\"urn:source\" xmlns=\"urn:source\"><xs:simpleType name=\"CommonCode\"><xs:restriction base=\"xs:string\"><xs:minLength value=\"2\"/></xs:restriction></xs:simpleType></xs:schema>";
        const string unrelated = $"<xs:schema xmlns:xs=\"{xs}\" targetNamespace=\"urn:source\" xmlns=\"urn:source\"><xs:simpleType name=\"CommonCode\"><xs:restriction base=\"xs:string\"><xs:minLength value=\"7\"/></xs:restriction></xs:simpleType></xs:schema>";
        var snapshotId = Guid.NewGuid();
        const string snapshotFingerprint = "snapshot-fingerprint-immutable";
        var snapshot = new IqrSourceSnapshot
        {
            Id = snapshotId,
            IntegrationId = "source-analysis",
            Archive = new SourceArchive("contracts.zip", snapshotFingerprint, 3),
            AnalyzedAt = DateTimeOffset.UtcNow,
        };
        var files = new[]
        {
            new SourceSchemaFile("schemas/main.xsd", main, Fingerprint(main)),
            new SourceSchemaFile("schemas/other/common.xsd", unrelated, Fingerprint(unrelated)),
            new SourceSchemaFile("schemas/types/common.xsd", common, Fingerprint(common)),
        };
        var api = new Mock<ISourceSchemaApiService>();
        api.Setup(client => client.ListSchemaSnapshotIndexAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SourceSchemaSnapshotIndex([new(snapshotId, "contracts.zip", snapshotFingerprint, snapshot.AnalyzedAt, true, true, 0)], false));
        api.Setup(client => client.SourceSchemasAsync(snapshotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SourceSchemaPackage(snapshotId, snapshotFingerprint, "contracts.zip", snapshot.AnalyzedAt, true, 0, files));
        var schemas = new SchemaStudioService();
        Services.AddSingleton(schemas);
        Services.AddSingleton(api.Object);

        var page = Render<SchemaStudio>();
        page.Find("select[aria-label='Source Analysis snapshot']").Change(snapshotId.ToString("D"));
        page.FindAll("button").Single(button => button.TextContent.Contains("Load XSDs from snapshot", StringComparison.Ordinal)).Click();
        // Nothing in this snapshot's source names any of the schemas, so none is pre-selected (2026-11-18: never the first file by path).
        Assert.Contains("none is pre-selected", page.Find("[data-testid=ss-source-contract-recommendation]").TextContent);
        page.Find("[data-testid=ss-source-contract-select]").Change("schemas/main.xsd");
        page.FindAll("button").Single(button => button.TextContent.Contains("Open contract in Schema Studio", StringComparison.Ordinal)).Click();

        var package = Assert.Single(schemas.Packages);
        Assert.True(package.Validation == "Valid", string.Join("\n", package.Diagnostics));
        Assert.Equal(snapshotId, package.Provenance!.SourceSnapshotId);
        Assert.Equal(snapshotFingerprint, package.Provenance.SourceSnapshotFingerprint);
        Assert.Equal("schemas/main.xsd", package.Provenance.SelectedContractPath);
        Assert.DoesNotContain(package.Files, file => file.Name == "schemas/other/common.xsd");
        Assert.Equal("schemas/types/common.xsd", package.Files.Single(file => file.Name == "schemas/main.xsd").Links.Single().ResolvedFile);
        var code = Assert.Single(Assert.Single(package.EffectiveSchema).Children);
        Assert.Equal("CommonCode", code.Type);
        Assert.Equal("schemas/types/common.xsd", code.TypeDeclaredIn);
        Assert.Contains("schemas/main.xsd", page.Markup);

        // Imported analysis is usable as it is: Save is a narrow, secondary workspace action, and the origin says so.
        Assert.Equal("Imported analysis", page.Find("[data-testid=ss-evidence-origin-label]").TextContent);
        Assert.Contains("no Save needed", page.Find("[data-testid=ss-evidence-origin]").TextContent);
        var save = page.Find("[data-testid=ss-save]");
        Assert.Equal("Save to workspace", save.TextContent);
        Assert.Contains("btn-secondary", save.ClassList);
        Assert.Contains("already available without saving", page.Find("[data-testid=ss-save-help]").TextContent);
        // Snapshot history: the immutable snapshot this package came from is listed and marked current.
        var row = page.Find("[data-testid=ss-snapshot-row]");
        Assert.Equal("true", row.GetAttribute("data-current"));
        Assert.Contains("Current", row.TextContent);
        Assert.Contains(snapshotId.ToString("N")[..8], row.TextContent);
        Assert.Empty(page.FindAll("[data-testid=ss-snapshot-use]"));
    }

    [Fact]
    public void SourceAnalysisArtifactsFromAnotherSnapshotAreRejected()
    {
        var snapshotId = Guid.NewGuid();
        var snapshot = new IqrSourceSnapshot
        {
            Id = snapshotId,
            IntegrationId = "source-analysis",
            Archive = new SourceArchive("contracts.zip", "snapshot-A", 3),
            AnalyzedAt = DateTimeOffset.UtcNow,
        };
        var api = new Mock<ISourceSchemaApiService>();
        api.Setup(client => client.ListSchemaSnapshotIndexAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SourceSchemaSnapshotIndex([new(snapshotId, "contracts.zip", "snapshot-A", snapshot.AnalyzedAt, true, true, 0)], false));
        api.Setup(client => client.SourceSchemasAsync(snapshotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SourceSchemaPackage(snapshotId, "snapshot-B", "contracts.zip", snapshot.AnalyzedAt, true, 0, []));
        var schemas = new SchemaStudioService();
        Services.AddSingleton(schemas);
        Services.AddSingleton(api.Object);

        var page = Render<SchemaStudio>();
        page.Find("select[aria-label='Source Analysis snapshot']").Change(snapshotId.ToString("D"));
        page.FindAll("button").Single(button => button.TextContent.Contains("Load XSDs from snapshot", StringComparison.Ordinal)).Click();

        Assert.Contains("do not match the selected immutable Source Analysis snapshot", page.Markup);
        Assert.Empty(schemas.Packages);
    }

    /// <summary>
    /// Source-aware default (2026-11-18): the schema the source's validation code uses is pre-selected — not the first file by path — with the
    /// reason, and the three answers (declared · referenced by validation code · verified in a runtime test) are shown separately. A schema the
    /// tester chooses stays chosen.
    /// </summary>
    [Fact]
    public void SourceAnalysisSnapshotPreSelectsTheSchemaItsValidationCodeUsesAndExplainsWhy()
    {
        const string xs = "http://www.w3.org/2001/XMLSchema";
        static string Xsd(string ns) => $"<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" targetNamespace=\"{ns}\" xmlns=\"{ns}\"><xs:element name=\"Report\" type=\"xs:string\"/></xs:schema>";
        _ = xs;
        var referral = Xsd("urn:example:a.referral.v2");
        var report = Xsd("urn:example:report.v2.0.0.flat");
        var snapshotId = Guid.NewGuid();
        const string snapshotFingerprint = "snapshot-fingerprint-usage";
        var notRuntime = "Not verified at runtime: no test run in BirkNext records which schema was applied to a message.";
        var files = new[]
        {
            new SourceSchemaFile("xsds/a.referral.v2.0.0.xsd", referral, Fingerprint(referral),
                new SourceSchemaUsage("urn:example:a.referral.v2", "2.0.0", "Declared", "Present in the source archive; nothing in the source names it", [], false, notRuntime)),
            new SourceSchemaFile("xsds/example.report.v2.0.0.flat.xsd", report, Fingerprint(report),
                new SourceSchemaUsage("urn:example:report.v2.0.0.flat", "2.0.0", "ReferencedByValidationCode", "Named by validation code: Hub/ReportValidator.cs:12",
                    [new("Hub/ReportValidator.cs", 12, "Validator", "Hub"), new("Hub.Tests/ReportTests.cs", 4, "Test code reference")], false, notRuntime)),
        };
        var api = new Mock<ISourceSchemaApiService>();
        api.Setup(client => client.ListSchemaSnapshotIndexAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SourceSchemaSnapshotIndex([new(snapshotId, "hub.zip", snapshotFingerprint, DateTimeOffset.UtcNow, true, true, 0)], false));
        api.Setup(client => client.SourceSchemasAsync(snapshotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SourceSchemaPackage(snapshotId, snapshotFingerprint, "hub.zip", DateTimeOffset.UtcNow, true, 0, files));
        Services.AddSingleton(new SchemaStudioService());
        Services.AddSingleton(api.Object);

        var page = Render<SchemaStudio>();
        page.Find("select[aria-label='Source Analysis snapshot']").Change(snapshotId.ToString("D"));
        page.FindAll("button").Single(button => button.TextContent.Contains("Load XSDs from snapshot", StringComparison.Ordinal)).Click();

        Assert.Equal("xsds/example.report.v2.0.0.flat.xsd", page.Find("[data-testid=ss-source-contract-select] option[selected]").GetAttribute("value"));
        Assert.StartsWith("Pre-selected example.report.v2.0.0.flat.xsd (version 2.0.0): referenced by validation code — Named by validation code: Hub/ReportValidator.cs:12",
            page.Find("[data-testid=ss-source-contract-recommendation]").TextContent);
        Assert.Equal(["Referenced by validation code", "Declared in source only"], page.FindAll("[data-testid=ss-source-contract-select] optgroup").Select(g => g.GetAttribute("label")));
        Assert.StartsWith("Yes — Named by validation code", page.Find("[data-testid=ss-usage-validation]").TextContent);
        Assert.Equal(notRuntime, page.Find("[data-testid=ss-usage-runtime]").TextContent);
        Assert.Contains("Hub.Tests/ReportTests.cs:4", page.Find("[data-testid=ss-usage-references]").TextContent);

        // The tester's choice wins over the recommendation and is explained the same way.
        page.Find("[data-testid=ss-source-contract-select]").Change("xsds/a.referral.v2.0.0.xsd");
        Assert.Contains("a.referral.v2.0.0.xsd", page.Find("[data-testid=ss-source-contract-selected]").TextContent);
        Assert.StartsWith("No — Present in the source archive", page.Find("[data-testid=ss-usage-validation]").TextContent);
    }

    private static string Fingerprint(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    [Fact]
    public void CreateWizardAndStructuredDesignerSaveASeparateVersion()
    {
        var service = new SchemaStudioService();
        Services.AddSingleton(service);
        var page = Render<SchemaStudio>();

        page.FindAll("button").Single(b => b.TextContent == "Create new XSD").Click();
        page.FindAll("button").Single(b => b.TextContent.Contains("Create schema and open Designer", StringComparison.Ordinal)).Click();
        Assert.Contains("Schema Designer", page.Markup);
        page.Find("[data-testid=ss-designer-steps]").TextContent.Should().Contain("Edit a working draft").And.Contain("Preview and validate it").And.Contain("Save a new immutable version");
        page.Find("[data-testid=ss-designer-name]").Change("RecordId");
        page.Find("[data-testid=ss-designer-add]").Click();
        page.FindAll("[data-testid=ss-designer-save]").Should().BeEmpty("a new version is offered only after the draft previews as valid");
        page.Find("[data-testid=ss-draft-state]").TextContent.Should().StartWith("Draft differs from imported schema");
        Assert.Single(service.Packages);
        page.Find("[data-testid=ss-designer-preview]").Click();
        page.Find("[data-testid=ss-draft-state]").TextContent.Should().StartWith("Draft valid");
        page.Find("[data-testid=ss-designer-save]").ClassList.Should().Contain("btn-primary", "once valid, saving is the one primary action");
        page.Find("[data-testid=ss-designer-preview]").ClassList.Should().Contain("btn-secondary");
        page.Find("[data-testid=ss-designer-save]").Click();

        Assert.Equal(2, service.Packages.Count);
        Assert.Contains(service.Packages[0].Files[0].Declarations.SelectMany(d => d.Children), e => e.Name == "RecordId");
        Assert.All(service.Packages, p => Assert.Equal("Valid", p.Validation));
    }

    [Fact]
    public void EffectiveSchemaViewShowsInheritedAndCrossFileProvenance()
    {
        const string xs = "http://www.w3.org/2001/XMLSchema";
        var service = new SchemaStudioService();
        service.Import(new Dictionary<string, string>
        {
            ["main.xsd"] = $"<xs:schema xmlns:xs=\"{xs}\" xmlns:m=\"urn:msg\" targetNamespace=\"urn:main\" xmlns=\"urn:main\"><xs:import namespace=\"urn:msg\" schemaLocation=\"message.xsd\"/><xs:element name=\"Report\" type=\"ReportType\"/><xs:complexType name=\"ReportType\"><xs:complexContent><xs:extension base=\"m:MessageType\"><xs:sequence><xs:element name=\"Period\" type=\"xs:string\"/></xs:sequence></xs:extension></xs:complexContent></xs:complexType></xs:schema>",
            ["message.xsd"] = $"<xs:schema xmlns:xs=\"{xs}\" targetNamespace=\"urn:msg\" xmlns=\"urn:msg\"><xs:complexType name=\"MessageType\"><xs:sequence><xs:element name=\"Id\" type=\"xs:string\"/></xs:sequence></xs:complexType></xs:schema>"
        }, "generic linked contract");
        Services.AddSingleton(service);
        var page = Render<SchemaStudio>();

        OpenView(page, "Effective Schema");

        Assert.Contains("Id", page.Markup);
        Assert.DoesNotContain("Inherited from MessageType", page.Markup);
        page.Find("[data-testid=ss-effective-show-origin]").Change(true);
        Assert.Contains("Inherited from MessageType", page.Markup);
        Assert.Contains("message.xsd", page.Markup);
        Assert.Contains("Period", page.Markup);
    }

    [Fact]
    public void DesignerAddsChildInsideImportedBaseExtensionAndSavesValidVersion()
    {
        const string xs = "http://www.w3.org/2001/XMLSchema";
        var service = new SchemaStudioService();
        service.Import(new Dictionary<string, string>
        {
            ["main.xsd"] = $"<xs:schema xmlns:xs=\"{xs}\" xmlns:c=\"urn:common\" xmlns=\"urn:main\" targetNamespace=\"urn:main\"><xs:import namespace=\"urn:common\" schemaLocation=\"common.xsd\"/><xs:element name=\"Root\" type=\"LocalType\"/><xs:complexType name=\"LocalType\"><xs:complexContent><xs:extension base=\"c:BaseType\"><xs:sequence><xs:element name=\"Local\" type=\"xs:string\"/></xs:sequence></xs:extension></xs:complexContent></xs:complexType></xs:schema>",
            ["common.xsd"] = $"<xs:schema xmlns:xs=\"{xs}\" xmlns=\"urn:common\" targetNamespace=\"urn:common\"><xs:complexType name=\"BaseType\"><xs:sequence><xs:element name=\"Base\" type=\"xs:string\"/></xs:sequence></xs:complexType></xs:schema>"
        }, "linked");
        Services.AddSingleton(service);
        var page = Render<SchemaStudio>();

        OpenView(page, "Designer");
        page.Find("[data-testid=ss-designer-add]").Click();
        page.Find("[data-testid=ss-designer-preview]").Click();
        page.Find("[data-testid=ss-designer-save]").Click();

        Assert.Equal(2, service.Packages.Count);
        Assert.Equal("Valid", service.Packages[0].Validation);
        Assert.Contains(Assert.Single(service.Packages[0].EffectiveSchema).Children, member => member.Name == "NewElement");
    }

    [Fact]
    public void DesignerAddsBoundedRepeatedEnumElementAndPreservesExistingXsdPrefix()
    {
        const string xs = "http://www.w3.org/2001/XMLSchema";
        var service = new SchemaStudioService();
        service.Import(new Dictionary<string, string>
        {
            ["prefixed.xsd"] = $"<xsd:schema xmlns:xsd=\"{xs}\" targetNamespace=\"urn:designer\" xmlns=\"urn:designer\" elementFormDefault=\"qualified\"><xsd:element name=\"Record\"><xsd:complexType><xsd:sequence /></xsd:complexType></xsd:element></xsd:schema>"
        }, "prefixed");
        Services.AddSingleton(service);
        var page = Render<SchemaStudio>();

        OpenView(page, "Designer");
        page.Find("[data-testid=ss-designer-name]").Change("Status");
        page.Find("[data-testid=ss-designer-min]").Change("1");
        page.Find("[data-testid=ss-designer-max]").Change("2");
        page.Find("[data-testid=ss-designer-enumeration]").Change("Ready, Done");
        page.Find("[data-testid=ss-designer-add]").Click();
        page.Find("[data-testid=ss-designer-preview]").Click();

        Assert.Contains("Draft compilation: Valid", page.Markup);
        page.Find("[data-testid=ss-designer-save]").Click();
        var saved = service.Packages.OrderByDescending(package => package.ImportedAt).First();
        var member = Assert.Single(Assert.Single(saved.EffectiveSchema).Children);
        Assert.Equal("1", member.MinOccurs);
        Assert.Equal("2", member.MaxOccurs);
        Assert.Equal(new[] { "Ready", "Done" }, member.Facets.Where(facet => facet.Kind == "enumeration").Select(facet => facet.Value));
        Assert.Equal("Valid", saved.Validation);
    }

    [Fact]
    public void DesignerWorkingDraftCanBeSavedAndReopenedFromWorkspaceArtifact()
    {
        var schemas = new SchemaStudioService();
        var package = schemas.Import(new Dictionary<string, string>
        {
            ["draft.xsd"] = "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"Root\" type=\"xs:string\"/></xs:schema>"
        }, "draft");
        var repository = new WorkspaceArtifactRepository();
        var autoSave = Mock.Of<IWorkspaceAutoSaveService>(service => service.SaveNowAsync() == Task.FromResult(true));
        var drafts = new SchemaStudioDraftStore();
        Services.AddSingleton(schemas);
        Services.AddSingleton(repository);
        Services.AddSingleton<IWorkspaceArtifactRepository>(repository);
        Services.AddSingleton(autoSave);
        Services.AddSingleton(drafts);

        var firstPage = Render<SchemaStudio>();
        OpenView(firstPage, "Designer");
        var input = (AngleSharp.Html.Dom.IHtmlTextAreaElement)firstPage.Find("textarea[aria-label='Edit XSD source']");
        const string edited = "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"ChangedRoot\" type=\"xs:string\"/></xs:schema>";
        input.Change(edited);
        firstPage.Find("[data-testid=ss-designer-more-toggle]").Click();
        firstPage.Find("[data-testid=ss-designer-more-keep]").Click();
        Assert.Contains("Saved draft for draft.xsd", firstPage.Markup);
        Assert.Equal(edited, drafts.Find(package, "draft.xsd")?.Text);

        drafts.RestoreJson(null);
        var reopenedPage = Render<SchemaStudio>();
        OpenView(reopenedPage, "Designer");

        Assert.Equal(edited, drafts.Find(package, "draft.xsd")?.Text);
        Assert.Contains("draft", repository.Get(WorkspaceArtifactType.SchemaStudioDrafts)!.Text);
    }

    [Fact]
    public async Task GeneratedXmlRequiresExplicitSaveAndReopensFromWorkspaceArtifact()
    {
        var schemas = new SchemaStudioService();
        schemas.Import(new Dictionary<string, string>
        {
            ["saved.xsd"] = "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\"><xs:element name=\"Root\" type=\"xs:string\"/></xs:schema>"
        }, "saved");
        var repository = new WorkspaceArtifactRepository();
        var store = new SchemaGeneratedXmlStore();
        var autoSave = Mock.Of<IWorkspaceAutoSaveService>(service => service.SaveNowAsync() == Task.FromResult(true));
        Services.AddSingleton(schemas);
        Services.AddSingleton(store);
        Services.AddSingleton(repository);
        Services.AddSingleton<IWorkspaceArtifactRepository>(repository);
        Services.AddSingleton(autoSave);

        var firstPage = Render<SchemaStudio>();
        OpenView(firstPage, "Generated Tests");
        firstPage.FindAll("[data-testid=ss-xml-editor]").Should().BeEmpty("the XML editor opens on request, not by default");
        firstPage.FindAll("[data-testid=ss-xml-save-note]").Should().BeEmpty("the save boundary note appears only once XML exists");
        firstPage.Find("[data-testid=ss-xml-paste]").Click();
        var xmlInput = firstPage.Find("textarea[aria-label='XML instance to validate']");
        xmlInput.Change("<Root>synthetic value</Root>");
        await firstPage.Find("[data-testid=ss-xml-save]").ClickAsync();
        Assert.Equal("Save to workspace", firstPage.Find("[data-testid=ss-xml-save]").TextContent);
        Assert.Contains("Saved to workspace with its schema", firstPage.Markup);
        Assert.Contains("It is not registered as Test Data", firstPage.Markup);
        Assert.Null(Assert.Single(store.Documents).TestData);
        Assert.Equal(1, store.Documents.Count);
        Assert.Equal("<Root>synthetic value</Root>", Assert.Single(store.Documents).Xml);
        Assert.Contains("synthetic value", repository.Get(WorkspaceArtifactType.SchemaStudioGeneratedXml)!.Text);

        store.RestoreJson(null);
        var reopenedPage = Render<SchemaStudio>();
        Assert.Equal("<Root>synthetic value</Root>", Assert.Single(store.Documents).Xml);
        OpenView(reopenedPage, "Generated Tests");
        await reopenedPage.FindAll("button").Single(button => button.TextContent == "Reopen XML").ClickAsync();

        Assert.Contains("Reopened XML artifact", reopenedPage.Markup);
        await reopenedPage.FindAll("button").Single(button => button.TextContent == "Validate XML").ClickAsync();
        Assert.Contains("Valid against", reopenedPage.Markup);
        Assert.Contains("Validate it again against the active schema", reopenedPage.Markup);
    }
}
