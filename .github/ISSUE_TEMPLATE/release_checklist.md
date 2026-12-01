---
name: Release checklist
about: Track the verification and publication steps for a Pharos release.
title: "Release v"
labels: "type: infra"
assignees: ""
---

## Release

- Version:
- Target milestone:
- Release notes: `docs/releases/v<version>.md`

## Checklist

- [ ] Every package project and the bridge mod use the release version.
- [ ] `CHANGELOG.md` summarizes the release and links to the full notes.
- [ ] Public API inventories and package validation pass.
- [ ] `docs/compatibility.md` reflects the supported game and platform versions.
- [ ] The full CI workflow passed on the commit to be released.
- [ ] The release workflow was run from `main` with the intended version.
- [ ] NuGet packages, symbols, SBOM, provenance, and GitHub release were verified.
- [ ] The release tag points to the tested commit.
