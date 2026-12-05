# Mod packs

Use a pack manifest to restore an exact group of mods, boot that same group in tests or a smoke
run, and inspect conflicts from the loaders that actually ran. A manifest is JSON with schema
version `1`. Entries stay in load order and use either a local folder/archive path or an exact
Vintage Story ModDB ID and version:

```json
{
  "schemaVersion": 1,
  "mods": [
    { "path": "../MyMod/bin/Release/MyMod.zip" },
    { "modDbId": "carrycapacity", "version": "1.2.3" }
  ]
}
```

Paths are relative to the manifest. A ModDB entry must name an exact version; version ranges and
unlocked ModDB entries are rejected. The manifest accepts at most 1,024 entries and is limited to
1 MB. Keep a restored `.lock.json` sidecar with the manifest when you share or check in a pack that
uses ModDB releases.

## Restore once, run offline

Restore the remote entries before running tests or smoke:

```bash
pharos pack restore --pack packs/survival-plus.json
```

Restore uses the Vintage Story ModDB install-information API, follows HTTPS downloads only on the
official ModDB or ModDB CDN hosts, checks that the downloaded archive's `modinfo.json` matches the
requested ID and version, and records the SHA-256 hash in
`packs/survival-plus.json.lock.json`. Artifacts are stored below
`$PHAROS_CACHE/pharos/mods/<sha256>/` when `PHAROS_CACHE` is set, or in the per-user Pharos cache
otherwise. Pass `--cache <dir>` to `pharos pack restore`, `pharos pack bisect`, or `pharos smoke`
to use another cache root for that command. For a direct `dotnet test` run with `[ModPack]`, set
`PHAROS_CACHE` to the same root so the test process can resolve the restored artifacts.

Pack resolution, tests and smoke runs never download mods. They require the lock to match the exact
manifest bytes and verify each cached artifact's hash before staging it. If a manifest changes,
restore it again. Local-only packs need no lock and `restore` simply checks their paths.

## Use a pack in scenarios

Add `[ModPack]` to a scenario class or test assembly. Relative manifest paths are resolved from the
test assembly directory. The resolved mods are staged on both server and client; a pack therefore
also counts as an explicit client mod set.

```cs
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;

[ModPack("packs/survival-plus.json")]
public class PackTests : ClientServerScenarioBase
{
    [ClientServerScenario]
    public void My_mod_does_not_fight_the_pack()
    {
        ModConflictReport report = ModConflicts.Analyze(Server, Client);
        PharosAssert.NoPatchOverlap(report, "mymod");
        PharosAssert.NoConflicts(report, allow: ["game:recipes/grid/bread*"]);
    }
}
```

The `PHAROS_PACK_OVERRIDE` variable is intended for the pack bisect runner. It replaces the
scenario's declared packs for that test process.

## Conflict report

`ModConflicts.Analyze(host)` and `ModConflicts.Analyze(client)` inspect one loader snapshot;
`ModConflicts.Analyze(server, client)` inspects both after the client has joined. The report
includes:

- Harmony patches grouped by target method and owner, with patch type, priority, before/after
  constraints, and whether a prefix returns `bool` and can skip the original method;
- successful JSON patches grouped by asset target and JSON path, with their observed apply order,
  plus failed and not-found patches;
- duplicate block, item and entity registrations, duplicate channel names within the same TCP or UDP
  transport, and repeated recipe output codes; registering the same name once per transport is valid;
- missing dependencies, and mods that the loader disabled or failed to load.

Harmony's patch registry is process-wide, so its owner values are Harmony IDs and do not always map
back to a mod ID. `bool` prefixes can skip the original method; the report does not claim that a
prefix returned `false` during a particular call. Registry registration records are captured from
the game API while a mod system runs. If a supported hook is missing or cannot be installed, the
report contains a coverage note. `NoConflicts` treats a coverage note as a failure, so an empty
report is not mistaken for proof when an inspection surface was unavailable.

Some conflicts are warnings because they can be intentional: two JSON patches can deliberately
compose, Harmony patches can cooperate, and recipes can share an output. Duplicate codes/channels,
loader failures, dependency failures and failed JSON patches are errors. `NoConflicts` fails on any
finding or coverage note unless a finding's key matches one of its case-insensitive glob patterns.
`NoPatchOverlap(report, modId)` only checks applied JSON patch overlaps involving that mod.

## Smoke a pack

```bash
export VINTAGE_STORY=/path/to/vintagestory
xvfb-run -a pharos smoke --pack packs/survival-plus.json --strict
```

Smoke resolves the pack locally, boots the server and client, joins and plays the smoke routine,
prints the conflict report, and fails when the report has an unallowed finding or incomplete
coverage. `--mod` can be repeated alongside `--pack` to add local mods to this smoke run.

## Bisect a failing test

```bash
pharos pack bisect --pack packs/survival-plus.json \
  --test PackTests.Hunger_bar_updates --project tests/MyMod.Tests.csproj
```

The command builds the test project once, then reruns exactly one selected test against subsets of
the resolved pack. It keeps dependencies listed in each mod's `modinfo.json`, confirms the final
failure and tests every one-mod reduction. The result is a **1-minimal** failing subset under that
dependency closure: removing any one remaining mod (and dependencies that are no longer needed)
passes the test. Non-monotonic tests can have a smaller failing subset elsewhere, so this procedure
does not claim a global minimum. Each subset, TRX result, build log and test log is written under
`pharos-artifacts/pack-bisect-*` in the working directory. The command requires a test filter that
selects exactly one test and fails if any pack entry lacks readable `modinfo.json` metadata needed
to preserve dependencies.
