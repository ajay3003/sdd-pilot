# Pipeline Review on M2LB.zip — audit against the real YAML (2026-12-13)

Question (user): «Are the Pipeline Review testplan results on M2LB.zip correct? I thought Trivy was already scanning.»

Source audited: `AIAssisted/testdata/M2LB.zip` (SHA-256 `94416e7d…`), all 46 pipeline YAML files read by hand.
Review produced by BirkNext's own code (Source Analysis → Pipeline Review), before and after the fixes below.

## 1. Why the user saw «Fails» for SEC-01 and «Nothing to judge» for SEC-11

The results the user saw were **correct for the snapshot they were judged on, but that snapshot is not the current M2LB.zip**.

| | Snapshot in the user's database | Current `testdata/M2LB.zip` |
|---|---|---|
| Snapshot id | `146926da-761b-4d95-b4e8-f60a8e77f0c6` | (new import) |
| Archive SHA-256 | `98c4c23c88a0…` | `94416e7ddc53…` |
| Analyzed | 2026-12-10 07:08 UTC | — (`M2LB.zip` file written 2026-12-10 08:22) |
| `build-image.yml` | one step «Docker build + push image to ACR» (build **and** push), then `image-scan-gate.yml` | «Docker build image» → `image-scan-gate.yml` (Trivy) → «Push image to ACR» → `image-scan-evidence.yml` |

Re-running today's Pipeline Review on the stored snapshot reproduces exactly what the user saw:
SEC-01 «The image is scanned only after «docker build + push image to ACR» (job BuildPushImage): a vulnerable image reaches the
registry first» (e.g. `AutorisasjonService/.pipeline/autorisasjon-dev.yml:125` in that older source), SEC-11 «No image scan before a push
to judge». On the current archive the same code already said SEC-01 Pass and SEC-11 Pass.

The product gap: the Testplans *Why* said only «in M2LB.zip», so an older import of the same archive name looked like the current one.
Fixed: the Why now names the snapshot — «M2LB.zip (snapshot analyzed 2026-12-10 07:08 UTC, 98c4c23c88a0)»
(`PipelineReviewCaseChecks.SourceLabel`). In addition the CI/CD evidence version is raised to v4 (see §3), so Pipeline Review asks for a
new analysis of any snapshot analyzed before this change — the user's stale snapshot included. **Re-import / re-analyze M2LB.zip.**

## 2. Seeded plan «M2LB – Sikkerhetsskanning i pipelines» — case by case

| Case | Check(s) | Shown before (user) | Real YAML evidence (current M2LB.zip) | Correct? | After fix |
|---|---|---|---|---|---|
| SEC-01 Trivy skanner imaget etter bygg og før push i QA | Image scan before push | Fails (24 pipelines) | `.pipeline/templates/stages/build-image.yml:50` docker build → `:60` `image-scan-gate.yml` → `:68-81` `docker push` → `:86` evidence; `image-scan-gate.yml:97-156` `docker run … aquasec/trivy:0.58.2 image …` «Image vulnerability gate (Trivy)». All 24 service pipelines use `build-image.yml` | Fails was right for the **old** snapshot, wrong for the current archive (stale snapshot) | **Configured** — «In all 24 pipelines that push an image, the image is scanned before the push» |
| SEC-11 Trivy blokkerer i QA, bare rapporterer i Dev | Image scan blocks (QA/prod) | Nothing to judge | `build-image.yml:63` `enforce: ${{ eq(parameters.environment, 'qa') }}`; `image-scan-gate.yml:148-151` exit 1 «Push and deploy blocked» when ENFORCE=true, `:154-155` SucceededWithIssues otherwise; qa pipelines pass `environment: qa` | Same as SEC-01 (followed from it) | **Configured** — qa «Blocks: enforce: true», dev «Reports only (enforce: false …) — allowed in dev» |
| SEC-06 MSDO/SAST kjører i backend-pipelinene | Code scan; No placeholder scans | Fails, «26 pipelines …» | `.pipeline/templates/security-devops-scan.yml:1-16` disabled placeholder (echo only), used by `build-image.yml:28` (24 backend) and `Frontend/.pipeline/templates/build.yml:49` (2 frontend) | Verdict right, **Why misleading** (counted frontend) | **Fails** on the **24 backend pipelines** only (case scope `backend`); the Why lists what does run instead (vulnerable packages, Trivy, Dockerfile scan) |
| SEC-07 Frontend sikkerhetsskannes | Code scan; No placeholder scans | Fails, «26 pipelines …» | `Frontend/.pipeline/templates/build.yml:49` placeholder; `frontend-dev.yml:30` / `frontend-qa.yml:23` → `stages/unit-test.yml:32-36` → `steps/vulnerable-packages.yml:35` «Check for vulnerable packages» (NuGet advisories; report-only in dev) | Verdict right, **Why misleading** (26, no mention of what runs) | **Fails** on **frontend-dev, frontend-qa** only (scope `frontend`): «No code scan … Runs instead (not a code scan): «Check for vulnerable packages»» |
| SEC-08 Nattlig rescan dekker QA og Dev | Nightly rescan | Configured | `.pipeline/security-rescan.yml:29` cron `30 3 * * *`, `:36` always: true, jobs `qa` (`:50`, enforce true `:60`) and `dev` (`:65`, enforce false `:75`) via `deployed-image-rescan.yml`; prod commented out (`:79-89`) | Correct | **Configured**, and the summary now says «Configured in the YAML; whether the pipeline is registered in Azure DevOps and its schedule runs is not visible in the source.» |

New case field **«Pipelines i Pipeline Review»** (`pipeline-review-scope`): `frontend`, `backend` or part of a pipeline name. The seed sets
`backend` on SEC-06 and `frontend` on SEC-07. Seeds are add-missing only: an existing copy of the plan in a database does not get the field —
add it by hand on SEC-06/SEC-07 (or start from a fresh import) to get the scoped Why.

## 3. Security tab (six checks) on the current archive

| Check | Before | After | Correct? |
|---|---|---|---|
| No placeholder scans | Fail, 26 pipelines (security-devops-scan.yml) | same; each line now carries its area (backend/frontend) | Correct |
| Code scan (SAST/MSDO) runs | Fail, 26 of 26 | same; each line says what runs instead | Correct |
| Every delivery pipeline scans | Pass (26) | Pass | Correct — frontend counts via «Check for vulnerable packages» (a script the analyzer does not open; named as a scan) |
| Image scan before push | Pass (24) | Pass (24) | Correct |
| Image scan blocks (QA/prod) | Pass (12 qa block, 12 dev report-only) | same | Correct |
| Nightly rescan of deployed images | Pass (dev, qa; prod not required) | same + ADO-registration note | Correct |

Analyzer defect found while auditing this tab (it did not change these six results only because of a name filter):
**script comments were read as commands.** `image-scan-evidence.yml:65` «# RepoDigests is populated by `docker push`» made the provenance
step a *container push*; `image-scan-gate.yml:119` «# … same reason the docker build steps use it» made the Trivy gate a *container build*.
In the older snapshot the same defect produced pushes inside the gate template. Fix: whole-line comments are not commands (analyzer v4).

## 4. Findings view (85 open → 4)

| Finding (count) | Shown | Real YAML | Verdict | Root cause → fix |
|---|---|---|---|---|
| Tests exist but do not gate the QA/DEV deployment (40: 20 High, 20 Medium) | «`Migrate` does not depend on them … after stage `${{ parameters.dependsOn }}`» | `build-image.yml:14-18,23` Build dependsOn default `[UnitTest, IntegrationTest]`; `migrate-sql.yml:33-37,108` Migrate dependsOn `[Build, MigrationScript]`; `person-qa.yml:83` Deploy `dependsOn: [Migrate]`; Frontend `build.yml:18-22` default `[UnitTest]` | **Wrong** — tests gate every deployment | List-valued template parameters were dropped, so `dependsOn: ${{ parameters.dependsOn }}` stayed an unresolved name. Analyzer v4 keeps lists of names (defaults and passed values); `EffectivePipeline` expands them. → 0 findings |
| No post-deployment validation after the QA/DEV deployment (40) | «No test or health check runs after `Migrate`/`Deploy`» in 13+13 pipelines | `deploy-container-app.yml:98-121` «Wait for new revision to reach Running» polls `properties.runningState`, fails on Failed/Degraded; Migrate is followed by Deploy | **Wrong** for the 24 Container App pipelines; **correct** for frontend-dev/qa (Static Web App deploy, `Frontend/.pipeline/templates/deploy.yml:60`, nothing after) | Revision state poll not recognised → now a health check («Container App revision state check»; the platform's verdict, not a functional test). → 2 findings left (frontend-qa Medium, frontend-dev Low) — correct |
| Several pipelines deploy to dev/qa differently (2, Low) | «Azure CLI deploy / Azure Static Web App» | Frontend is a Static Web App, services are Container Apps — different things | **Misleading** | The Migrate job's steps sit inside `${{ if … }}` / `${{ each … }}` insertions (`migrate-sql.yml:125,146`) and were not read, so every deployment looked like it deployed the same (nothing). With insertions read, Migrate deploys Database and Deploy deploys Application → not raised |
| Security scans do not appear to gate normal delivery (1, Low) | lists Trivy gate «only when `${{ parameters.runCondition }}`» | `image-scan-gate.yml:43-45` `runCondition` default `succeeded()`; `:157` `condition: ${{ parameters.runCondition }}`; gate in Build, every deployment depends on Build | **Wrong** | A status-function default (`succeeded()`) was not kept as a parameter literal, so the condition looked custom. Analyzer v4 keeps it → not raised. (Dev runs the gate report-only — that is judged by SEC-11, not here.) |
| Unreferenced pipeline template `tag-workitems-with-version.yml` (1, Info) | «No template use resolves to this file» | used at `deploy-container-app.yml:157-158` and `Frontend/.pipeline/templates/deploy.yml:70-71` inside `- ${{ if … }}:` | **Wrong** | Steps under template-time `${{ if }}` / `${{ else }}` / `${{ each }}` insertions were skipped. Now read (they may run) → not raised |
| A change to contract schema may not start validation of consumer M2LB.Frontend.Web (1, Medium, Inferred) | `frontend-dev` path filter lacks `AutorisasjonService/autodoc/schema.graphql` | `frontend-dev.yml:5-9` paths `Frontend/**, nuget.config, .pipeline/templates/**` | Correct (inferred, worded «may not») | — |

Side effect of reading `${{ each }}`: the `dotnet test` step of `steps/dotnet-test.yml:33-36` is now seen in the UnitTest/IntegrationTest
stages (one step stands for every test project). Its category stays «Test» (unclassified), because the project comes from the loop variable.

Remaining known limitation (not changed): the Tests matrix shows the Trivy gate as gating DEV too, although in dev it reports only
(`enforce: false`); the Security tab's «Image scan blocks» is where blocking per environment is judged.

## 5. Other views

| View | Observation on current M2LB | Verdict |
|---|---|---|
| Overview | 30+ pipelines, DEV/QA cards, triggers incl. `security-rescan` schedule and `runtests` PR | Correct |
| Flow | stage display names from the stage templates («Unit tests», «Build and push image», «Apply database migrations», «Deploy to …») | Correct; stage order now follows the resolved dependsOn lists |
| Tests | runtests.yml per-service test steps; Trivy gate listed; vulnerable-packages check listed | Correct (see limitation above) |
| Environments | 13 Deploy (Application) + 7 Migrate (Database) per environment | Correct |

## 6. Finding decisions (c40f42e1)

A decision is stored per finding Id (category + key hash) with a fingerprint of title, severity, evidence state, explanation, environment
and pipelines. After this change 81 of the 85 findings are no longer produced on M2LB, so a decision taken on one of them has nothing to
apply to (it is not shown as reopened — the finding is gone). The 4 remaining findings keep their key and text, so their decisions still
apply. A future text change to a finding changes its fingerprint and reopens it, as designed.

## 7. Versions

- CI/CD analyzer `PipelineAnalyzer.Version` 3 → **4**; `PipelineReviewText.RequiredCiCdVersion` 2 → **4** (v3 evidence has the comment/
  dependsOn/insertion defects above, so Pipeline Review asks for a new analysis instead of judging it).
- `PipelineReviewText.RulesVersion` 1 → **2** (scoped checks, new Why texts). «Record in testplans» records once per case, snapshot and rules
  version, so results recorded with rules v1 can be recorded again.
