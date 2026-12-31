# Changelog

This changelog summarizes releases. The linked notes contain the full changes, compatibility details, and migration guidance. Entries follow [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and Pharos uses [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Native structure and settlement placement, generated structure and story registries,
  tiled dungeon planning, seeded loot roll inspection and structure metrics. See
  [Structures, settlements, story locations and loot](docs/writing-server-scenarios.md#structures-settlements-story-locations-and-loot).

- Native teleporter linking, translocator repair and activation, bot pad traversal,
  player dimension switches, and movable mini dimensions, with client synchronization
  checks and rollback support. See [Travel and movable dimensions](docs/writing-server-scenarios.md#travel-and-movable-dimensions).

- `Server.Chisel`, which converts, reads, carves, adds voxels and materials to and rotates chiseled
  blocks, with `VoxelShape` and `PharosAssert.SameVoxels`. See
  [Chiseling and microblocks](docs/chisel.md).
- `Zaldaryon.Pharos.NUnit`, `Zaldaryon.Pharos.MSTest` and `Zaldaryon.Pharos.TUnit` previews, which
  run scenarios through the same engine as xUnit; `pharos run` lists and runs their tests, and
  `dotnet new pharos-mod-tests --framework nunit|mstest|tunit` creates a project for each.
- Metric history: `pharos history add` and `export`, `pharos dashboard`, `PerfBudget` checks over a
  history window, `[CollectMetrics(Version = ...)]` and `[FrameBudget(Version = ...)]` series,
  `GlRendererInfo.DriverFamily`, `pharos compare --comment`, and the `compare-comment` action. Each
  theory row keeps its own series, and `history add` keeps the store within 48 MiB. See
  [Metric history](docs/metric-history.md).

### Changed

- New project logo. Every published NuGet package now carries it as its package icon, and the README shows it as a Markdown image from an absolute URL, which nuget.org also renders.

### Fixed

- The failure details a scenario saves, under xUnit v3 too, name the test's own exception instead of
  `TargetInvocationException`.
- Under xUnit v3, `pharos-run.json` keeps a scenario's metrics and configuration.
- Under xUnit v3, an inherited scenario such as `ModSmokeTest`'s runs and is reported as the class
  that inherits it, so its class attributes apply and a retry can create it.

## [0.8.0] - 2026-10-26

### Added

- UI and HUD inspection, rendering and audio inspection, and xUnit v3 execution support.
- Platform-loop, GL command, and chunk-render-pool diagnostics.

### Fixed

- Weather, ambient blend, and sound lifecycle inspection now read live game state.

[Full release notes](docs/releases/v0.8.0.md).

## [0.7.0] - 2026-10-18

### Added

- Seeded simulation, game event recording, world and gameplay drivers, and expanded multiplayer scenarios.
- CLI comparison and reporting, golden image assertions, and additional server profiling.

[Full release notes](docs/releases/v0.7.0.md).

## [0.6.0] - 2026-10-10

### Added

- Failure artifacts, scenario watchdogs, boot diagnostics, parallel runs, Verify support, and more world and player drivers.

[Full release notes](docs/releases/v0.6.0.md).

## [0.5.0] - 2026-10-08

### Added

- Real client joins and player input, client-server scenarios, world rollback, packet recording, and tiered CI.

[Full release notes](docs/releases/v0.5.0.md).

## [0.4.0] - 2026-09-19

### Added

- Native Pharos server and client-server scenario support, replacing the Atlas server dependency.

[GitHub release](https://github.com/Zaldaryon/Pharos/releases/tag/v0.4.0).

[Unreleased]: https://github.com/Zaldaryon/Pharos/compare/v0.8.0...main
[0.8.0]: https://github.com/Zaldaryon/Pharos/releases/tag/v0.8.0
[0.7.0]: https://github.com/Zaldaryon/Pharos/releases/tag/v0.7.0
[0.6.0]: https://github.com/Zaldaryon/Pharos/releases/tag/v0.6.0
[0.5.0]: https://github.com/Zaldaryon/Pharos/releases/tag/v0.5.0
[0.4.0]: https://github.com/Zaldaryon/Pharos/releases/tag/v0.4.0
