# gateway-review/

Used by `GatewayReviewWorkflowTests` (Verktøy › Gateway Review: routes, checks against a stand-in gateway, «Record in testplans» on «Proxy røyktest»).

**Synthetic, not M2LB.** The project is a small shop with a YARP proxy written by hand: no M2LB file, no real host (hosts end in `.example.test`;
the Local overlay points at `localhost`). The test builds the files in memory (`GatewayJourneyData.Files` in
`AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Fixtures/GatewayStandIn.cs`) and never writes into `AIAssisted/testdata`.

| File | What it is | How it was made |
|------|------------|-----------------|
| `build-gateway-zip.ps1` (committed) | Writes `Shop-gateway.zip` here with the same files as `GatewayJourneyData.Files`, for a manual run. `-Source` is accepted and ignored, so `scripts/run-workflow-tests.ps1` can run it like the other builders. | Written by hand. |
| `Shop-gateway.zip` (built, git-ignored) | Shop.Proxy (Program.cs, csproj, appsettings.json + Local/Qa/Production overlays; Production adds a `prod-only` route that must never be shown), Shop.Orders, one specification. | `build-gateway-zip.ps1` |

**The stand-in** (`GatewayStandIn`, `http://localhost:<free port>`): 401 without the API key, 200 with `X-Api-Key` on `/api/orders/…`, 502 on
`/api/people/…` (its backend is down), 200 on `/health` (anonymous), 404 on anything else; it echoes `X-Correlation-ID` and counts any
method other than GET/HEAD/OPTIONS (Gateway Review must send none).

**Manual run.** Build the ZIP, import it in Prosjektkilder, add a Target Environment of type *Local* whose «Expected API gateway» is the
stand-in's address, save an environment API key (header `X-Api-Key`) under Target Environments › Authentication, then open Verktøy › Gateway Review.

Run: `scripts\run-workflow-tests.ps1 -Classes GatewayReviewWorkflowTests`
