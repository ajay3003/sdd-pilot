# Journey data

Data that the Playwright journey tests build and import: **one subfolder per journey**, each with the script that builds its files and the
files it builds. The scripts are committed; the files they build are not when they contain real project source (`/journey-data/**/*.zip` is
git-ignored, because they are cut from the real `M2LB.zip`, which the repository deliberately does not commit: `AIAssisted/testdata/*` is
ignored too). Small, synthetic, hand-written files that the journeys only read stay in `AIAssisted/testdata/journeys/`.

**Never a project source.** This folder holds the marker file `.birknext-ignore`: Prosjektkilder (Importer fra prosjektmappen) leaves a folder
with that marker, and everything under it, out of its «Forslag» and never opens a file there — even when the project's folder is the repository
or one of its parents. Put the marker in any other folder with test-only ZIPs. (2026-12-13: the story-status ZIPs used to be written to
`AIAssisted/testdata/story-status/`, inside the folder Prosjektkilder searches, and showed up as «M2LB-storystatus-v1.zip» next to M2LB.zip.)

**Building.** `scripts\run-workflow-tests.ps1 -M2lbArchive <path>\M2LB.zip …` runs every `journey-data/<journey>/build-*.ps1` with
`-Source <that M2LB.zip>` before the tests when the journey's ZIPs are missing or older than `M2LB.zip`, so a fresh checkout just works. To
build by hand, run the script (`-Source` defaults to `AIAssisted\testdata\M2LB.zip`, the output goes next to the script).

## story-status/

Used by `StoryStatusRealM2lbTests` (Testoversikt «Brukerhistorier» after a new import, on both boards). The test finds the ZIPs next to
`-M2lbArchive` or in `journey-data/story-status/` of the repository (`BIRKNEXT_REPOSITORY_ROOT`, or found by walking up from the test's folder),
and fails naming the build script when either is missing.

| File | What it is | How it was made |
|------|------------|-----------------|
| `build-storystatus-zips.ps1` (committed) | Rerunnable PowerShell script that builds both ZIPs from `AIAssisted/testdata/M2LB.zip` (`-Source`, `-OutDir` to override; the output defaults to this folder). | Written by hand. Each file keeps its line endings; the output files are replaced on every run. |
| `M2LB-storystatus-v1.zip` (built, git-ignored, ~110 KB) | A small cut of M2LB.zip with the same root layout and application identity (imported as `M2LB.zip`, no root .sln): the root README/CLAUDE/.gitignore/.order/nuget.config, `Frontend/specs/002-child-search-profile`, `008-school-child-reports-page` and `009-school-overview-page`, `Proxy/specs/001-proxy-initial-setup` and the source `Proxy/src/M2LB.Proxy.Api`. The stories keep their real, mixed task status. | `build-storystatus-zips.ps1` |
| `M2LB-storystatus-v2.zip` (built, git-ignored, ~110 KB) | The next version of the same cut: in 009 every open task tagged `[US1]` or `[US4]` is ticked (US1 and US4 become «US-oppgaver fullført») and a new «User Story 6 - Print the overview» with one scenario and one open task is added; in Proxy 001 the open `[US1]` task T012 and the Phase 2 task it depends on (T006) are ticked (US1 becomes «US-oppgaver fullført», not «venter på avhengighet») and a new «User Story 4 - Operator reloads the routes» is added. | `build-storystatus-zips.ps1` |

Run: `scripts\run-workflow-tests.ps1 -M2lbArchive AIAssisted\testdata\M2LB.zip -M2lbComponentArchives AIAssisted\testdata\M2LB.Common.zip -Classes StoryStatusRealM2lbTests`
(the runner builds the ZIPs first when they are missing or out of date).
