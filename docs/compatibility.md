# Compatibility Matrix

Pharos runs inside a real Vintage Story client, so it depends on the game's runtime, rendering API, and internal structures. This document lists tested configurations and known limitations. The [support policy](policies/support.md) defines the supported feature, platform, runtime, and release combinations.

## Vintage Story Versions

<!-- compatibility-results:start -->

| Vintage Story | Build | Support | Compile | Contracts | API diff | Passed | Failed | Skipped | Status |
|---|---|---|---|---|---|---|---|---|---|
| 1.22.0 | vanilla | Best effort | success | pass | changes | 846 | 0 | 26 | pass |
| 1.22.7 | vanilla | Primary | success | pass | changes | 864 | 0 | 8 | pass |
| 1.22.8 | vanilla | Best effort | success | pass | changes | 864 | 0 | 8 | pass |

[Latest compatibility run](https://github.com/Zaldaryon/Pharos/actions/runs/52306944956). Versions outside the required list remain diagnostic.

<!-- compatibility-results:end -->

Primary support means the required CI suite passes on that version. Best effort means the compatibility workflow has passed, but the version is not in the required CI lane. Unverified means there is no recent compatibility result. Unsupported means the latest compatibility result failed a required build or test. The generated table links to the run behind its results. The initial table comes from [run 46458681357](https://github.com/Zaldaryon/Pharos/actions/runs/46458681357).

### Checked every week

`.github/workflows/compat.yml` builds a contract checker against the pinned reference version in `scripts/compatibility-supported-versions.json`, preserves that version's game assemblies, then runs `pharos doctor --contracts-reference <baseline> --game <matrix-version> --contracts-only --json` against each requested install. It also builds Pharos and runs its live suite against each requested version, every Monday and on demand from the Actions tab. The doctor report records its reference version and checked version, reflected member signatures, affected Pharos drivers, and unresolved runtime lookups. Each report is attached to the per-version compatibility artifact. The run summary and `compatibility-table` artifact show the reference version, contract status, build, passed, failed and skipped tests, and the first failing tests of each version. The workflow fails if a requested result is missing or a required supported version does not pass its contract and live-suite checks. `scripts/compatibility-supported-versions.json` defines the contract baseline and versions that must be covered and pass. Other requested versions are diagnostic; a failure there appears in the table but does not fail the support gate. The scheduled matrix keeps every required version, the contract baseline and the configured `diagnosticVersions`. It also discovers stable client releases newer than the latest required version and the latest build on each active unstable release line from the official stable and unstable JSON release listings, cross-checked against the latest stable and unstable update endpoints. A pre-release such as `1.23.0-rc.3` is downloaded from the unstable channel. Older pre-releases are not added automatically once their final release has shipped.

Discovery adds diagnostic coverage only; it does not change the support policy or the required-version list. Run Compatibility manually with `versions: auto` (the default), or supply a JSON array of exact versions including the required versions and the contract baseline. An explicit array does not depend on the update feed. A feed connection or format error fails the planning job rather than silently reporting a partial matrix. The same planner accepts local feed files for offline tests.

### API changes and reporting

The compatibility run compares each installed version with the previous available release using Microsoft.DotNet.ApiCompat.Tool in strict mode. It checks VintagestoryAPI, VintagestoryLib, VSEssentials and VSSurvivalMod. The API report highlights changes that match the reflection and Harmony contracts in the embedded game-contract manifest, also exposed through `Platform.ReflectedMembers.All`. The existing doctor continues to check non-public members, which APICompat does not cover. The complete per-build API output is retained as an artifact. Explicit matrices compare against the preceding selected version; the earliest selected version has no predecessor.

After a complete scheduled run on the default branch, a separate publishing job opens or refreshes one issue per failing diagnostic version/build and opens or updates a documentation PR. It does not merge the PR or alter the required-version list. The repository must allow GitHub Actions to create pull requests. Incomplete matrices never overwrite the documentation.

### Testing game builds

`[RequireBuild(GameBuild.Vanilla | GameBuild.Optimum)]` and `[RequireBuild("custom")]` work on scenario methods and classes. Combine known and custom identifiers with `[RequireBuild(GameBuild.Vanilla | GameBuild.Optimum, "custom")]`. Requirements on the class and method must all hold. Pharos detects vanilla and Optimum; set `PHAROS_GAME_BUILD` to a lowercase custom identifier for another distribution. Existing Optimum-specific attributes still work.

Set the Compatibility workflow's `builds` input (or the repository variable `PHAROS_COMPAT_BUILDS` for scheduled runs) to a JSON array such as `["vanilla","optimum"]`. Vanilla is required for the support gate. Other builds are diagnostic. Define `PHAROS_BUILD_SOURCES` as a JSON mapping of build, game version and runner OS to the ZIP overlay's HTTPS URL and SHA-256. Every requested non-vanilla combination needs an entry; no download location is assumed for Optimum or other forks. The overlay must contain paths relative to the game install. Fork installations and world preset caches are isolated from vanilla.

### Tests that need a version

`[RequireGameVersion(">=1.22.0")]` on a scenario or its class skips it on other installs, saying which range it needs and which version is installed. `[GameVersionFact]` and `[GameVersionTheory]` do the same for plain xUnit tests. See "Game versions" in `writing-scenarios.md`.

Every scenario's output starts with the game and Pharos versions it ran with, `pharos run` prints the install it uses, and a failure's `run.json` names the version and the install.

For the support promise on future 1.x releases, including the current and previous Vintage Story minor, see the [support policy](policies/support.md). A version is listed as supported only after its compatibility result passes and the required-version gate includes it.

Optimum builds are supported too; see [optimum.md](optimum.md).

## OpenGL Requirements

| Feature | Minimum | Recommended | Notes |
|---------|---------|-------------|-------|
| Core profile | 3.3 | 4.5 | Basic headless rendering |
| Indirect draw | 4.3 | 4.5 | `GlCommandProxy` indirect call counting |
| Compute shaders | 4.3 | 4.5 | Future inspection features |

Most discrete GPUs from 2012 or later support OpenGL 4.5. Software rendering via Mesa llvmpipe reports OpenGL 4.5 and passes all Pharos tests.

## Platform Support

| Platform | Rendering | Status | Notes |
|----------|-----------|--------|-------|
| Windows | Hidden GLFW window with FBO | Supported with Mesa software rendering | CI uses Mesa software OpenGL; vendor GPU drivers are not covered |
| Linux | Xvfb with Mesa llvmpipe | Supported | No GPU needed, works in CI |
| macOS | N/A | Not supported | GLFW cannot create headless contexts |

### Windows

Pharos creates a hidden GLFW window with an offscreen FBO. The window never becomes visible but must exist for OpenGL context creation. Windows support covers the Mesa software OpenGL setup used by CI. NVIDIA and AMD vendor drivers are not covered by the current compatibility runs.

### Linux

Pharos uses Xvfb (X Virtual Framebuffer) with Mesa's llvmpipe software rasterizer. This allows running tests on headless CI runners without a GPU. Install the required packages:

```bash
# Debian/Ubuntu
sudo apt install xvfb mesa-utils libosmesa6

# Run tests under Xvfb with software rendering
./scripts/run-headless-linux.sh
```

The script sets `LIBGL_ALWAYS_SOFTWARE=1` and runs tests inside `xvfb-run`.

### macOS

Pharos does not support macOS. Apple deprecated OpenGL on macOS in 2018, and GLFW cannot create offscreen OpenGL contexts on macOS without workarounds that break with each OS update. If you need macOS support, open an issue describing your use case.

## Known Limitations

Pharos captures the client's rendering state through reflection and Harmony patches. Some client internals change between Vintage Story versions, so tests that rely on specific field names or method signatures may break on version updates.

The test process runs a real VS client. Memory usage is similar to playing the game. Expect 2 to 4 GB of RAM consumption during test execution, more with multiple scenarios or large world fixtures.

Framebuffer readback uses `glReadPixels`, which stalls the GPU pipeline. Visual regression tests that capture every frame will be slower than tests that only check draw call counts.
