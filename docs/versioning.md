# Package versioning and API compatibility

Pharos publishes its runtime libraries, bridge, xUnit integrations, Verify integration, Atlas
compatibility layer, CLI, and templates in lockstep. A release uses one SemVer 2.0 version across
those packages. `Zaldaryon.Pharos.XUnit.V3` keeps a `-preview` prerelease label until that package
is ready to make a stable API promise. The analyzer development package is not part of the release
set. The release schedule for obsolete APIs and packages is in the
[deprecation policy](deprecation.md).

## Compatibility rules

For stable releases, patch versions contain compatible fixes, minor versions add compatible
features, and major versions may break compatibility. A change is breaking when an existing user
must edit or rebuild code that used a supported contract, including:

- public C# types, members, generic constraints, nullability annotations, or implemented
  interfaces;
- attribute meaning or test-discovery behavior;
- default isolation, lifecycle, or execution behavior;
- `run.json`, `.pharosrec`, or other documented output formats;
- CLI commands, options, or exit codes.

New APIs that are still changing must be marked with `[Experimental]` before they ship. Once an API
appears in a released package, it is part of that package's compatibility baseline; an experimental
label added later does not erase that promise. Before 1.0, a breaking change requires a new 0.x
minor release and a migration note. From 1.0 onward, breaking changes require a major release.

## API inventories and package validation

Each packable code project has `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`. The shipped
inventory records the API from the latest published package; additions for a future release belong
in the unshipped inventory. The 0.8.0 inventories were generated from the `v0.8.0` source tag with
`Microsoft.CodeAnalysis.PublicApiAnalyzers` 5.6.0. The content-only templates package has no managed
API and is excluded. The analyzer development package has no published 0.8.0 baseline, so its
current API remains unshipped.

Builds treat missing API entries and removals as errors. The CI package step also packs each
released library package with package validation enabled against its latest published baseline.
The CLI is a .NET tool rather than a library package, so its command, output, and exit-code contract
is covered by CLI tests and documentation. API compatibility checks compare user-facing attributes
and parameter names. The exclusion file omits compiler-generated nullable and state-machine
attributes, while nullable signatures remain recorded in the API inventories. It also excludes
`ClientServerScenarioAttribute` from value-by-value attribute comparison because its
compiler-supplied `CallerFilePath` changes with the SDK and build root. A focused xUnit v3 test locks
the smoke test's source filename, positive source line, and `SmokeTimeoutMs`. The exclusion file also
omits `System.ObsoleteAttribute` from argument matching because the deprecation policy updates its
diagnostic ID, message, and URL without changing the public API shape. `scripts/check_deprecations.py`
validates those warning attributes against the deprecation catalog, and package validation continues
comparing all other attribute types. When a release ships, move the approved unshipped entries into the shipped file and update
`PackageValidationBaselineVersion` in `src/Directory.Build.targets` to the version that was just
published. Do not suppress a compatibility failure to make a release pass; document an approved
exception and migration path first.

## Vintage Story support

Each Pharos minor release records its supported Vintage Story versions in the
[compatibility matrix](compatibility.md). That matrix is the source of truth for the primary
CI-tested version, best-effort versions, and versions that have dropped out of support. A release
must update the matrix when its supported game range changes.

The [support policy](policies/support.md) describes supported platforms, runtimes, test frameworks,
LTS periods, and the status of performance guarantees.

## Bridge protocol

The bridge is loaded into the Pharos test process and communicates through shared in-process
assemblies; it has no network transport. Its protocol version is an explicit compatibility marker
for the bridge events and their meanings. Increment it for an incompatible bridge contract change.
Pharos checks the marker after the game loads the bridge and before it starts the client session, so
a missing or incompatible bridge fails with a direct error instead of silently publishing events
that Pharos cannot interpret.
