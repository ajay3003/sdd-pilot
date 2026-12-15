# Curated OpenSpec source fixture

This is real OpenSpec project data from the upstream [Fission-AI/OpenSpec repository](https://github.com/Fission-AI/OpenSpec), pinned to commit [`3a369962f6b0345c59a553a38c7d1fe4ffe85aa`](https://github.com/Fission-AI/OpenSpec/tree/3a369962f6b0345c59a553a38c7d1fe4ffe85aa/openspec) (2026-12-15, 06:14:44 UTC). It is source data, not a synthetic fixture.

To keep the checked-in fixture small and reviewable, it retains:

- all 48 current capability specs;
- all six active changes;
- five representative archived changes, including examples of delta specs and archived artifacts;
- the built-in `spec-driven` configuration.

The `openspec/` directory preserves OpenSpec's expected root and path structure. This curated copy contains 121 upstream files; the upstream tree used for the full audit was larger. The audit report records the full-tree results separately.

Refresh deliberately from the upstream repository and update the pinned commit above. Keep the project structure intact and review the fixture size before adding more archived changes. Do not run upstream code from this data directory.
