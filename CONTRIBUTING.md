# Contributing to Pharos

This document describes how to contribute to the Pharos test harness for Vintage Story mods.

## Getting Started

1. Fork the repository and clone your fork.
2. Install the .NET 10 SDK.
3. Install the Vintage Story version listed as primary in [the compatibility matrix](docs/compatibility.md).
4. Set `VINTAGE_STORY` to that game installation directory.
5. Install the Pharos CLI with `dotnet tool install -g Zaldaryon.Pharos.Cli`.
6. Build with `dotnet build Pharos.sln -c Release`.

## Development Workflow

### Branches

All contributions target `main`. Create a feature branch from `main` with a descriptive name:

```
feat/short-description
fix/issue-number-description
```

### Pull Request Process

1. Create a topic branch from `main`, such as `feat/short-description` or `fix/issue-123-short-description`.
2. Make a focused change and add a regression test for each confirmed defect.
3. Run the applicable gates below and include their results in the pull request.
4. Open a pull request targeting `main`. Link related issues and state whether the change affects a public API or documented behavior.
5. Address review feedback and keep the branch current with `main`.
6. A pull request merges after required checks and review pass.

## Coding Standards

### C# Style

Follow the existing code style in the repository:

- Use file-scoped namespaces.
- Prefer `var` when the type is obvious from the right side.
- Use `readonly` for fields that do not change after construction.
- Prefer expression-bodied members for single-line implementations.
- Use `sealed` on classes unless inheritance is explicitly needed.
- Prefix private fields with underscore (`_fieldName`).
- Prefix static fields with `s_` (`s_staticField`).
- Use `nameof()` instead of string literals for member names.

### Documentation

- Add XML documentation comments to public APIs.
- Keep comments concise and focused on why, not what.
- Put long-form product guidance in `docs/` and release notes in `docs/releases/v<version>.md`.
- Keep code examples compilable. Run `dotnet test tests/Zaldaryon.Pharos.Docs.Tests -c Release` after changing documentation snippets.

### Adding a driver

Put inspection drivers under `src/Zaldaryon.Pharos/Inspection/` and expose them through the appropriate client or server facade. Read the matching vanilla game contract before adding reflection or Harmony hooks. Add tests for the driver, document its public API, and update the relevant scenario guide. When the surface coverage API from #301 is available, declare the covered game surface with its `[Covers]` attribute. Until then, name the game hook or surface in the test and documentation so reviewers can trace what the driver exercises.

### Public API changes

Every packable library tracks its public API in `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`. Build the solution to run the API analyzers, review every new public member and its compatibility impact, and add unshipped entries for intentional additions. Do not accept an API removal without a migration path and release note. See [package versioning](docs/versioning.md).

## Test Requirements

All code changes require tests:

- New features must include tests demonstrating the feature.
- Bug fixes must include a test that would have caught the bug.
- Tests use xUnit. Follow the assertion style already used in the surrounding test project.
- Test class names follow `{ClassName}Tests`.
- Test method names follow `{Method}_{Scenario}_{ExpectedResult}`.

### Running Tests

Build and run the quick lane locally:

```bash
dotnet build Pharos.sln -c Release
pharos run tests/Zaldaryon.Pharos.Tests --filter "Category!=Live&Category!=Benchmark&Category!=Soak&FullyQualifiedName!~TheSmokeCommand_FailsWhenAModCatchesBlockedNetworkAccess&Category!=PerformanceGate&Category!=PerformanceGateSample"
dotnet test tests/Zaldaryon.Pharos.XUnit.V3.Tests -c Release
```

A change to the scenario engine, `pharos run` or a framework package should also pass the adapter
conformance suite, which CI runs on every pull request; see
[NUnit, MSTest and TUnit](docs/test-frameworks.md#conformance).

On Linux without a display, use the headless script:

```bash
./scripts/run-headless-linux.sh -c Release --filter "Category!=Live&Category!=Benchmark&Category!=Soak&FullyQualifiedName!~TheSmokeCommand_FailsWhenAModCatchesBlockedNetworkAccess&Category!=PerformanceGate&Category!=PerformanceGateSample"
```

This script configures Mesa software rendering with llvmpipe and runs tests inside Xvfb.

## CI Pipeline

CI runs a quick lane for pull requests and a full lane for release and platform coverage.

- **Quick lane:** every pull request runs it. It builds the solution and runs, on Linux, tests that do not boot a real client or server, measure throughput, or soak. The filter also excludes performance gates and the network-blocking smoke test: `Category!=Live&Category!=Benchmark&Category!=Soak&FullyQualifiedName!~TheSmokeCommand_FailsWhenAModCatchesBlockedNetworkAccess&Category!=PerformanceGate&Category!=PerformanceGateSample`.
- **Full lane:** it runs the non-soak suite on Linux with Mesa under Xvfb, on Windows, and against a dedicated server in Docker. It runs:
  - on every push to `main`;
  - every night;
  - by hand, from the Actions tab;
  - for a pull request labeled `full-ci`;
  - before every release.

The soak tests (`Category=Soak`) are excluded from the full lane. They run in their own job every night and by hand with the `soak` input set.

Pull requests that only change documentation skip the build. A new push to a pull request cancels the run in progress.

Keep `full-ci` for pull requests that need the full platform checks before merging. Ordinary pull requests use the quick lane; pushes to `main` still run the full lane. The full suite runs in four shards on each platform, partitioned deterministically using class timing baselines in `scripts/ci-timings.json`. Package and mod smoke checks run once on Linux.

Tests marked with a scenario attribute are `Category=Live` on their own. A test class that boots a client or a server without one says so with `[Trait(PharosTraits.Category, PharosTraits.Live)]`. Run the quick lane locally with:

```bash
dotnet test Pharos.sln -c Release --filter "Category!=Live&Category!=Benchmark&Category!=Soak&FullyQualifiedName!~TheSmokeCommand_FailsWhenAModCatchesBlockedNetworkAccess&Category!=PerformanceGate&Category!=PerformanceGateSample"
```

On Windows, build once against your Vintage Story installation and reuse that build for local tests:

```powershell
$env:VINTAGE_STORY = 'C:\Games\VintageStory'
$env:VSLANG = '1033'
$env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
dotnet build Pharos.sln -c Release
dotnet test Pharos.sln -c Release --no-build --filter 'Category!=Live&Category!=Benchmark&Category!=Soak&FullyQualifiedName!~TheSmokeCommand_FailsWhenAModCatchesBlockedNetworkAccess&Category!=PerformanceGate&Category!=PerformanceGateSample'

# Full local scenario suite, including live tests:
pharos run tests/Zaldaryon.Pharos.Tests --parallel 3
dotnet test tests/Zaldaryon.Pharos.XUnit.V3.Tests -c Release
dotnet test tests/Zaldaryon.Pharos.Docs.Tests -c Release
```

Local Windows tests provide feedback before pushing. The full CI also checks Linux native dependencies, Mesa rendering and the dedicated server.

Live tests need OpenGL 4.3. To match Windows CI, stage the Mesa `opengl32.dll`, `libglapi.dll` and `libgallium_wgl.dll` next to the test host in `tests/Zaldaryon.Pharos.Tests/bin/Release/net10.0`, and set `GALLIUM_DRIVER=llvmpipe`. The workflow uses `f3d-app/install-mesa-windows-action` for this setup.

The language settings match CI. The parallel runner currently identifies aborted VSTest workers from English diagnostics, so localized output can make its crash and hang tests fail.

The test jobs need a cached Vintage Story installation. The cache is keyed by version.

## Releasing

1. Create a release checklist issue from `.github/ISSUE_TEMPLATE/release_checklist.md` and select the target milestone.
2. Merge a pull request that bumps `<Version>` in every package's `.csproj` and `Version` in `src/Zaldaryon.Pharos.Bridge/ModInfo.cs`.
3. Add the release notes as `docs/releases/v<version>.md` and update `CHANGELOG.md` with a summary and link.
4. Update [the compatibility matrix](docs/compatibility.md) when the supported game range changes.
5. Run the **Release** workflow from the Actions tab on `main`, with the version.

The workflow checks that the packages carry the version and that the tag is new, then runs the full CI. Only when all of it passes does it publish the packages to NuGet and create the GitHub release, with its tag on the commit it tested. The workflow accepts a version only; create and complete a separate checklist issue from the template before dispatching it.

## Issue triage

Choose an issue type label and the applicable `phase:*` area labels. Add the current GitHub milestone when the work is part of a release plan. Use the game update break and coverage gap templates for compatibility regressions and missing test surfaces.

## Questions

Open an issue if you have questions about contributing.
