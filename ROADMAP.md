# Pharos Roadmap

Pharos is a test harness for Vintage Story mods. The roadmap tracks release scope, not a promise that every proposed issue will ship in a particular release. GitHub milestones and the linked tracking issues contain the current work list.

## Delivered

Pharos 0.4.0 through 0.8.0 are released. They expanded the framework from Atlas independence into server and multiplayer scenarios, real player actions, diagnostics, seeded simulation, metrics, world and gameplay drivers, UI inspection, rendering inspection, and xUnit v3 support. Read the [release notes](CHANGELOG.md) for each version.

The latest release is [v0.8.0](https://github.com/Zaldaryon/Pharos/releases/tag/v0.8.0).

## Current release: v0.9.0

The v0.9.0 milestone is tracked by [#259](https://github.com/Zaldaryon/Pharos/issues/259). Its proposed work covers deterministic background systems, larger crowds, advanced gameplay systems, world generation, balance comparisons, client breadth, mod combinations, platforms, and test-framework adapters. The issue orders the work and links each sub-issue. Items that do not fit remain open for a later milestone.

## Planned release: v1.0.0

The v1.0.0 milestone is tracked by [#260](https://github.com/Zaldaryon/Pharos/issues/260). Its goals are:

- Track every supported game surface with a driver and a proving test.
- Prove rollback, determinism, multiplayer parity, reflection contracts, and a tested scale envelope.
- Exercise a complete survival progression to show that the drivers work together.
- Lock the public API, document support and deprecation policies, and provide migration guidance.
- Verify release quality across platforms, soak runs, packaging, diagnostics, and supply-chain evidence.

The issue contains the proposed work order. A release scope changes only when the milestone and its tracking issue are updated.

## Deferred work

No post-1.0 release date or scope is set. The roadmap keeps these areas deferred until their prerequisite drivers and release capacity are clear:

- Broad out-of-game screen coverage and another rendering client.
- Additional architectures, GPUs, operating systems, and game-version coverage beyond the current compatibility matrix.
- Full-framework adapters beyond the supported xUnit integrations.
- Property-based input exploration, very large crowds, and long-running soak coverage beyond the current test lanes.
- Game systems and content that need several prerequisite drivers, such as metallurgy, dimensions, structures, and complete survival progression.

Some deferred work is tracked under [#259](https://github.com/Zaldaryon/Pharos/issues/259) and [#260](https://github.com/Zaldaryon/Pharos/issues/260). Those issues are planning records, not commitments to include every item in the named release.

## Release and support policies

The current game and platform matrix is in [docs/compatibility.md](docs/compatibility.md). API compatibility rules are in [docs/versioning.md](docs/versioning.md). Support duration, long-term support branches, and performance guarantees remain undecided in [#289](https://github.com/Zaldaryon/Pharos/issues/289); this roadmap does not make those commitments.
