# OpenSpec and Spec Kit: format comparison

This note compares the repository formats and workflows relevant to BirkNext's specification import. Both projects support spec-driven development with Markdown artifacts, but their document layouts and change models differ.

## At a glance

| Topic | GitHub Spec Kit | Fission-AI OpenSpec |
| --- | --- | --- |
| Primary purpose | A toolkit with ready-made and customizable development processes. Its SDD process takes a feature from specification through planning, tasks, implementation, and convergence. | A lightweight agreement and change-management workflow for AI-assisted development, with particular attention to evolving existing systems. |
| Current behavior | Commonly represented by feature specifications and project context such as a constitution; project artifacts often live under `specs/` and `.specify/`. | The current system behavior is the source of truth in `openspec/specs/`, organized by capability or domain. |
| Proposed work | The SDD process turns a specification into a plan and task list, then implementation and convergence. Spec Kit also supports other processes and customization. | Each proposal is isolated in `openspec/changes/<change>/`, with artifacts such as `proposal.md`, delta specs, `design.md`, and `tasks.md` as appropriate. |
| Change representation | A feature specification describes the intended feature; plan and task artifacts guide its implementation. | Delta specs state only what changes, using `ADDED`, `MODIFIED`, or `REMOVED` sections. |
| Completion and history | The documented SDD flow repeats implementation and convergence until the result is reported as converged. | Archiving merges the change's deltas into current specs and moves the change folder to `openspec/changes/archive/` with a date. |
| Workflow flexibility | The current toolkit includes processes, extensions, presets, workflows, and support for bringing a custom process. | Artifacts can be created iteratively without mandatory phase gates; the built-in schema and custom schemas shape the workflow. |

## Why the fixture layouts must differ

Spec Kit and OpenSpec are not interchangeable folder conventions. A Spec Kit sample from a real repository should retain its own specification and project-context paths. An OpenSpec sample should retain the `openspec/specs/` and `openspec/changes/` hierarchy, including active and archived changes. Recasting OpenSpec deltas as Spec Kit feature specs would erase the distinction between current behavior and proposed edits, which is one of the behaviors an OpenSpec import needs to preserve.

The test-data *method* can still be shared: use source documents from a real project, keep the fixture small enough to review, and pin important parsed output in a regression baseline. BirkNext's existing Spec Kit regression test uses real M2LB specification files and a committed golden JSON projection. The OpenSpec sample should follow that principle while retaining OpenSpec's own structure and provenance.

## Sources

- [Spec Kit README](https://github.com/github/spec-kit/blob/main/README.md) — current toolkit scope, SDD process, and customization model.
- [OpenSpec concepts](https://github.com/Fission-AI/OpenSpec/blob/main/docs/concepts.md) — philosophy, current specs, change folders, and delta specs.
- [OpenSpec overview](https://github.com/Fission-AI/OpenSpec/blob/main/docs/overview.md) — concise explanation of artifacts and archive lifecycle.

These links point to the projects' current documentation. Workflow details may evolve; the fixture's upstream commit is recorded separately in its [README](../AIAssisted/testdata/openspec/README.md).
