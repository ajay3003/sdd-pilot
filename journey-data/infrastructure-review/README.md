# infrastructure-review/

Used by `InfrastructureReviewWorkflowTests` (Verktøy › Infrastructure Review: QA and TT02 only, an address that differs from the Target
Environment, a secret named by its key only, «Infrastruktur røyktest i QA» seeded, the Feature Visibility switch hiding the menu entry).

**Synthetic, not M2LB.** Nothing here comes from a real project: «shop», `example.test` hosts and a fake secret value
(`SYNTHETIC_TFVARS_SECRET_never_shown`), so the files are committed. The base Terraform is reused from
[`../infrastructure-workspace/terraform`](../infrastructure-workspace/) (qa, tt02 and prod); this folder only adds what Infrastructure Review
checks. The test builds the ZIP itself in memory (the shop around it is `GatewayJourneyData.Files`) and never writes into `AIAssisted/testdata`.

| File | What it is | How it was made |
|------|------------|-----------------|
| `terraform/infra/review.tf` (committed) | An API app (`app-shop-api-${var.environment}`) with `https_only = true`, TLS minimum 1.0 (an attention row) and a health probe `/health`; a «Key Vault Secrets User» assignment for the web app on the Key Vault; the variables `sku` and `db_admin_password` (sensitive). | Written by hand. |
| `terraform/infra/qa.tfvars`, `terraform/infra/tt02.tfvars` (committed) | Replace the workspace's: QA and TT02 get different `sku` values (drift), and QA writes `db_admin_password` as a plain value (the secret row shows only the key). | Written by hand. |
| `build-infrastructure-review-zip.ps1` (committed) | Builds `Shop-infrastructure-review.zip` (the workspace Terraform with this overlay, under `Shop/`) for a manual run; `-OutDir` to override; accepts and ignores `-Source`. | Written by hand. |
| `Shop-infrastructure-review.zip` (built, git-ignored) | The same Terraform as one ZIP. | `build-infrastructure-review-zip.ps1` |

**Manual run.** Build the ZIP, import it in Prosjektkilder, add a Target Environment of type *QA* with Frontend URL
`https://shop-qa.example.test/` and REST base address `https://wrong-api.example.test/`, then open Verktøy › Infrastructure Review: the frontend
address matches, the API address differs, `db_admin_password` is listed without its value, and nothing from production (`prod.tfvars`,
`infra/prod/`, `kv-shop-edge`, `*-prod`) is on the page.

Run: `scripts\run-workflow-tests.ps1 -Classes InfrastructureReviewWorkflowTests` (no M2LB archive needed).
