using BirkNext.E2E.Runtime;

namespace BirkNext.E2E.Generator;

/// <summary>
/// Kode 6/7 visibility (shipped as Utkast): the test account reads the Kode 7 child (A sees), then a second identity without access to
/// graded children (<see cref="RestrictedIdentity"/>, its own password variable) reads the Kode 7 (K1) and Kode 6 (K2) children of Test Data
/// «kode67-barn»: the answer is 403/404, or the protected fields are absent or masked. The protected value is never printed — only present/absent.
/// A negative lookup of a BirkId that never exists (Test Data «negative-verdier») must answer an empty result, never a 5xx.
/// </summary>
public static partial class HeadlessE2eSeedFlows
{
    public const string Kode67Id = "hl-e2e:kode67-synlighet";
    /// <summary>The second identity's default name (editable on Oppsett); its password is <c>E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET</c>.</summary>
    public const string RestrictedIdentity = "testbruker-begrenset";
    private const string PersonGraphQl = "Source:M2LB Frontend/src/M2LB.Frontend.Web/GraphQL/Person/Queries.graphql";

    private const string GetBarnDocument = """
        query GetBarn($barnId: UUID!) {
            barn: getBarn(barnRegistreringId: $barnId) {
                barnRegistreringId
                birkId
                kommuneNr
                sikkerhetsnivaaCode
            }
        }
        """;

    public static E2eFlow Kode67Synlighet() => new(
        FlowId: Kode67Id,
        Name: "Kode 6 og 7 synlighet",
        Description: "Beviser at en saksbehandler uten tilgang til graderte barn ikke ser beskyttede felt for Kode 7- og Kode 6-barna i QA: testkontoen ser barnet, "
            + "identiteten «" + RestrictedIdentity + "» får 403/404 eller et svar der kommunenummeret mangler eller er skjermet. Verdien skrives aldri ut, bare om feltet "
            + "finnes. Et oppslag på en BirkId som aldri finnes gir tomt svar, aldri serverfeil. Utviklernes tester dekker tilgangsreglene med mock; denne flyten "
            + "beviser dem med ekte innlogging og QA-data (testplanen «Kode 6/7» gjør det samme med tilsyn).",
        RequiredRole: "Testkontoen: Hovedsaksbehandler med tilgang til graderte barn. «" + RestrictedIdentity + "»: Saksbehandler uten tilgang til graderte barn",
        Classification: E2eClassification.ReadOnly,
        Inputs:
        [
            new("kode7.barnRegistreringId", "Kode 7-barnet (K1)", "{testdata:kode67-barn/kode7/barnRegistreringId}"),
            new("kode6.barnRegistreringId", "Kode 6-barnet (K2)", "{testdata:kode67-barn/kode6/barnRegistreringId}"),
            new("negativ.birkId", "BirkId som aldri finnes", "{testdata:negative-verdier/ukjent-barn/birkId}"),
        ],
        Steps:
        [
            new(1, "Testkontoen ser Kode 7-barnet", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "GetBarn", GetBarnDocument,
                """{"barnId":"{input:kode7.barnRegistreringId}"}""", [],
                [
                    new(E2eCheckKind.Status),
                    new(E2eCheckKind.NoGraphQlErrors),
                    new(E2eCheckKind.EqualsValue, "data.barn.barnRegistreringId", "{input:kode7.barnRegistreringId}", "testkontoen ser barnet"),
                ],
                PersonGraphQl + "#GetBarn"),
            new(2, "Uten gradert tilgang: Kode 7-barnet er skjult", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "GetBarn", GetBarnDocument,
                """{"barnId":"{input:kode7.barnRegistreringId}"}""", [],
                [new(E2eCheckKind.AbsentOrMasked, "data.barn.kommuneNr", Label: "kommunenummeret mangler eller er skjermet")],
                PersonGraphQl + "#GetBarn", Expect: new E2eExpect(E2eExpectKind.HiddenOrDenied), Identity: RestrictedIdentity),
            new(3, "Uten gradert tilgang: Kode 6-barnet er skjult", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "GetBarn", GetBarnDocument,
                """{"barnId":"{input:kode6.barnRegistreringId}"}""", [],
                [new(E2eCheckKind.AbsentOrMasked, "data.barn.kommuneNr", Label: "kommunenummeret mangler eller er skjermet")],
                PersonGraphQl + "#GetBarn", Expect: new E2eExpect(E2eExpectKind.HiddenOrDenied), Identity: RestrictedIdentity),
            new(4, "Ukjent BirkId gir tomt svar", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "SearchBarn",
                """
                query SearchBarn($criteria: BarnSearchCriteriaInput!) {
                    searchBarn(criteria: $criteria) {
                        results {
                            barnRegistreringId
                        }
                        totalCount
                    }
                }
                """,
                """{"criteria":{"birkId":"{input:negativ.birkId}"}}""", [],
                [new(E2eCheckKind.CountEquals, "data.searchBarn.results", "0", "ingen treff")],
                PersonGraphQl + "#SearchBarn", Expect: new E2eExpect(E2eExpectKind.NotFoundOrEmpty)),
        ]);
}
