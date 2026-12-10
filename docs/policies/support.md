# Support policy

This policy describes the configurations Pharos tests and the support periods users can rely on. The compatibility matrix records game-version results. An untested configuration is not a support promise.

## Current release line

The latest release is Pharos 0.8.0. Its packages target .NET 10. The CI suite runs on 64-bit Linux and Windows with Vintage Story 1.22.7. Linux client tests use Xvfb and Mesa llvmpipe. The Windows lane installs Mesa software OpenGL. The dedicated-server lane runs on Linux.

| Feature | Operating system and architecture | Runtime and game | Evidence and limits |
| --- | --- | --- | --- |
| CLI, fixture scenarios, and embedded server scenarios | Linux x64 and Windows x64 | .NET 10, Vintage Story 1.22.7 | CI quick and full lanes |
| Engine-mode client scenarios | Linux x64 and Windows x64 | .NET 10, Vintage Story 1.22.7, OpenGL 4.3 or later | CI uses Mesa software rendering; vendor GPU drivers are not covered by the hosted lanes |
| Dedicated-server scenarios | Linux x64 | .NET 10, Vintage Story 1.22.7 | Dedicated-server CI lane |
| xUnit integration | Linux x64 and Windows x64 | xUnit v2 package is stable; xUnit v3 package is preview | The v3 package version remains `0.8.0-preview`; see the [deprecation policy](../deprecation.md) for the planned 1.0 transition |
| NUnit, MSTest and TUnit integration | Linux x64 and Windows x64 | Preview packages: NUnit 4.3 or later, MSTest 4.0 or later, TUnit 1.91.0 | Versioned `0.8.0-preview`; a conformance suite checks them against xUnit in CI. See [NUnit, MSTest and TUnit](../test-frameworks.md) |

The latest compatibility run, [46458681357](https://github.com/Zaldaryon/Pharos/actions/runs/46458681357), completed on 2026-11-30. Vintage Story 1.22.7 built successfully and ran 635 tests with no failures and 7 skips. The 1.22.0 build failed. The current version matrix in [compatibility.md](../compatibility.md) records that result. Versions 1.22.1 through 1.22.6 were not tested by that run. Pharos 0.8.x targets .NET 10, so the old 1.21.x/.NET 8 row is not a support promise for this release line.

The current automated lanes do not cover macOS, ARM64, or NVIDIA and AMD GPU drivers. The project does not claim support for those configurations. Mesa llvmpipe is the only graphics driver exercised by the hosted Linux test lane.

## Vintage Story versions in 1.x

Each 1.x release records its tested game versions in the compatibility matrix. A Pharos minor supports the current stable Vintage Story minor and the previous game minor when both pass the compatibility workflow. Pre-release game builds are best effort. A version is removed from the support matrix when the current source no longer builds or passes the required compatibility suite on it.

The support matrix reports actual results. `scripts/compatibility-supported-versions.json` lists the versions that the compatibility workflow must test and pass; CI fails if one is missing or fails. Additional versions can be requested as diagnostic runs. A failed diagnostic result does not fail the support gate and does not add that version to the support matrix. The word "supported" does not imply coverage on a platform or driver that the matrix does not list.

## Long-term support

Pharos 0.x releases do not receive long-term support. In 1.x, even-numbered minor releases are LTS releases. Each LTS branch receives fixes for Vintage Story compatibility and critical defects for 12 months from its release date. The first LTS branch is `release/1.0`; the next is `release/1.2`.

Other 1.x minor releases receive fixes until the next minor release. To backport a merged `main` change, maintainers apply a `backport/1.0`, `backport/1.2`, or other even-minor LTS label to its pull request before merging (or trigger the workflow manually with the pull request number after merging). The [Backport workflow](../../.github/workflows/backport.yml) runs on `main` pushes and workflow dispatch, cherry-picks the merge commit, and opens a separate reviewed pull request against the matching `release/1.x` branch. A cherry-pick conflict fails the workflow and requires a manual backport. The release branch and its labels are created with the first 1.x LTS release; no release branch exists yet.

## Performance commitments

Pharos 0.8.x does not publish numeric performance guarantees. `pharos-baselines.json` contains candidate caps for server boot, client boot and join, 3 by 3 rollback, client working set after join, and working-set growth across 200 rollbacks. Full CI records these measurements but does not enforce the candidate caps while `calibration.status` is `pending`. No Pharos 0.9 candidate run exists in the repository yet, so the current values are not a performance promise for 0.8.x. The 2 to 4 GB memory estimate in the compatibility notes remains an observation, not a limit.

Performance limits are published with the 1.0 release. Full CI measures embedded server boot in a superflat world with no mods, engine-client boot and join, restoration of exactly nine chunks and their map chunks in a 3 by 3 area, client-testhost working set after join, and testhost working-set growth while the embedded server handles 200 rollbacks from a post-warm-up baseline on `ubuntu-latest` with Xvfb and Mesa llvmpipe. Each timing metric has 20 measured samples after 2 warm-ups. Client samples run in fresh testhost processes and connect to the same local server; this keeps each engine boot isolated while avoiding a server restart per sample. The rollback timer covers restoration of a chunk-only snapshot containing the nine target chunks and their map chunks; it excludes snapshot creation and the block changes that trigger restoration. The rollback and memory measurement includes the test harness running the embedded server. The report includes raw samples, runner image, source commit, game and .NET versions, renderer, and percentile calculation. Once calibration is verified, full CI enforces the configured p95 and memory caps. Before 1.0 ships, the release workflow also downloads the cited artifact from the exact successful 0.9 CI run on `main` and validates its source commit, version, runner, sample counts, measurements, and limits. Until that evidence is recorded, 1.x releases remain blocked. A cap change requires new measurements and a reviewed baseline update.
