using BirkNext.E2E.Runtime;

namespace BirkNext.E2E.Generator;

/// <summary>
/// The flows BirkNext ships (design section 11). Phase 1 has one, «Barneprofil», hand-approved and read-only: the child profile page
/// (<c>BarnProfilePage</c>) of M2LB, from M2LB's own frontend GraphQL documents (Frontend/src/M2LB.Frontend.Web/GraphQL/*/Queries.graphql).
/// Its inputs are Test Data references, never ids in the flow: B022-0059 lives in Test Data «qa-testbarn».
/// </summary>
public static partial class HeadlessE2eSeedFlows
{
    public const string BarneprofilId = "hl-e2e:barneprofil";
    private const string Source = "Source:M2LB Frontend/src/M2LB.Frontend.Web/GraphQL";

    /// <summary>Every shipped flow: the read flows «Barneprofil» and «Skolenærvær lesing», «Kode 6 og 7 synlighet» (Utkast) and the integration flow «Skolenærvær rapport».</summary>
    public static IReadOnlyList<E2eFlow> All { get; } = [Barneprofil(), SkolenaervaerLesing(), Kode67Synlighet(), Skolenaervaer()];

    /// <summary>The shipped read flows BirkNext approves on delivery (the others start as Utkast).</summary>
    public static IReadOnlyList<E2eFlow> ReadFlows { get; } = [Barneprofil(), SkolenaervaerLesing()];

    public static E2eFlow Barneprofil() => new(
        FlowId: BarneprofilId,
        Name: "Barneprofil",
        Description: "Beviser at barneprofilen kan leses ende til ende i QA som testkontoen: barnet finnes på BirkId gjennom Proxy og PersonService, profilen er "
            + "det samme barnet, og TjenesteService og HendelseService svarer for det barnet. Utviklernes tester dekker hver tjeneste for seg med mock; "
            + "denne flyten beviser bare samspillet med ekte innlogging, rolle og QA-data.",
        RequiredRole: "Hovedsaksbehandler",
        Classification: E2eClassification.ReadOnly,
        Inputs:
        [
            new("child.birkId", "Testbarnets BirkId", "{testdata:qa-testbarn/anand-ordinaert/birkId}"),
            new("child.barnRegistreringId", "Testbarnets barnRegistreringId", "{testdata:qa-testbarn/anand-ordinaert/barnRegistreringId}"),
        ],
        Steps:
        [
            new(1, "Finn barnet på BirkId", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "SearchBarn",
                """
                query SearchBarn($criteria: BarnSearchCriteriaInput!) {
                    searchBarn(criteria: $criteria) {
                        results {
                            barnRegistreringId
                            birkId
                        }
                        totalCount
                    }
                }
                """,
                """{"criteria":{"birkId":"{input:child.birkId}"}}""",
                [new("barnId", "data.searchBarn.results[0].barnRegistreringId")],
                [
                    new(E2eCheckKind.Status),
                    new(E2eCheckKind.NoGraphQlErrors),
                    new(E2eCheckKind.CountEquals, "data.searchBarn.results", "1", "nøyaktig ett treff"),
                    new(E2eCheckKind.EqualsValue, "data.searchBarn.results[0].birkId", "{input:child.birkId}", "treffet har testbarnets BirkId"),
                    new(E2eCheckKind.EqualsValue, "data.searchBarn.results[0].barnRegistreringId", "{input:child.barnRegistreringId}", "treffet er testbarnet i Test Data"),
                ],
                Source + "/Person/Queries.graphql#SearchBarn"),
            new(2, "Hent barneprofilen", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "GetBarn",
                """
                query GetBarn($barnId: UUID!) {
                    barn: getBarn(barnRegistreringId: $barnId) {
                        barnRegistreringId
                        birkId
                        name
                        barnStatusTypeId
                        barnTypeId
                    }
                }
                """,
                """{"barnId":"{var:barnId}"}""",
                [],
                [
                    new(E2eCheckKind.Status),
                    new(E2eCheckKind.NoGraphQlErrors),
                    new(E2eCheckKind.EqualsValue, "data.barn.barnRegistreringId", "{var:barnId}", "samme barn som i steg 1"),
                    new(E2eCheckKind.EqualsValue, "data.barn.birkId", "{input:child.birkId}", "profilen har testbarnets BirkId"),
                    new(E2eCheckKind.NotEmpty, "data.barn.name", Label: "navnet er fylt ut"),
                    new(E2eCheckKind.Present, "data.barn.barnStatusTypeId", Label: "status finnes"),
                ],
                Source + "/Person/Queries.graphql#GetBarn"),
            new(3, "Barnets tjenester", "/api/tjeneste", E2eStepKind.GraphQl, "POST", "/api/tjeneste/graphql", "GetTjenesterForBarn",
                """
                query GetTjenesterForBarn($barnId: UUID!) {
                    tjenesterForBarn: tjenesterForBarn(barnId: $barnId) {
                        id
                        tjenesteName
                    }
                }
                """,
                """{"barnId":"{var:barnId}"}""",
                [],
                [
                    new(E2eCheckKind.Status),
                    new(E2eCheckKind.NoGraphQlErrors),
                    new(E2eCheckKind.IsArray, "data.tjenesterForBarn", Label: "svaret er en liste for barnet fra steg 1"),
                ],
                Source + "/Tjeneste/Queries.graphql#GetTjenesterForBarn"),
            new(4, "Barnets hendelser", "/api/hendelse", E2eStepKind.GraphQl, "POST", "/api/hendelse/graphql", "GetHendelserForBarn",
                """
                query GetHendelserForBarn($barnId: UUID!, $page: Int! = 1, $pageSize: Int! = 25) {
                    hendelserForBarn: getHendelserForBarn(barnId: $barnId, page: $page, pageSize: $pageSize) {
                        hendelser {
                            id
                        }
                        totalCount
                    }
                }
                """,
                """{"barnId":"{var:barnId}"}""",
                [],
                [
                    new(E2eCheckKind.Status),
                    new(E2eCheckKind.NoGraphQlErrors),
                    new(E2eCheckKind.IsArray, "data.hendelserForBarn.hendelser", Label: "hendelsene er en liste for barnet fra steg 1"),
                    new(E2eCheckKind.Present, "data.hendelserForBarn.totalCount", Label: "totalCount finnes"),
                ],
                Source + "/Hendelse/Queries.graphql#GetHendelserForBarn"),
        ],
        NotCovered:
        [
            new(5, "Henvisning og handlingsplan",
                "M2LB-frontenden bruker fortsatt en stub (StubHenvisningService, StubHandlingsplanService); det finnes ikke noe API å kalle. Steget genereres når API-et finnes."),
        ]);
}
