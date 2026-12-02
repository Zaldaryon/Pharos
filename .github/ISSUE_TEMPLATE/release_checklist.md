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
- [ ] `python3 scripts/check_deprecations.py --version <version>` passes.
- [ ] For 1.0, the xUnit package IDs are switched, AtlasCompat still depends on xUnit v2, and the 0.x migration guide and command are ready.
- [ ] For 1.0, release notes include the stable release date and the v2/AtlasCompat support end date (12 calendar months later).
- [ ] `docs/compatibility.md` reflects the supported game and platform versions.
- [ ] The full CI workflow passed on the commit to be released.
- [ ] The release workflow was run from `main` with the intended version.
- [ ] NuGet packages, symbols, SBOM, provenance, and GitHub release were verified.
- [ ] The release tag points to the tested commit.

## End of xUnit v2 and AtlasCompat support

- [ ] After the recorded support end date, deprecate all versions of `Zaldaryon.Pharos.XUnit.V2` and `Zaldaryon.Pharos.AtlasCompat` on NuGet with the v3 package and migration guide as alternatives.
- [ ] Unlist the retired package versions after adding NuGet deprecation metadata.
- [ ] Verify the deprecation data with `dotnet list package --deprecated`.
