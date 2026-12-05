# Doctor and Init

`pharos doctor` checks the machine before a suite does, so a missing game, runtime, display or
native library is one line with a fix hint instead of a stack trace from inside the game.
`pharos init` writes the first test project for a mod.

## Doctor

```bash
pharos doctor
pharos doctor --json
pharos doctor --game /opt/vintagestory --contracts-only --json
pharos doctor --contracts-reference /opt/vs-1.22.7 --game /opt/vs-1.23.0 --contracts-only --json
pharos doctor --project tests/MyMod.Tests --fix
```

Each check prints one line:

```text
ok   Vintage Story: 1.22.7 at /home/me/.local/share/vintagestory (vanilla)
ok   .NET: .NET 10.0.13, which matches the game 1.22.7
ok   OpenGL: display :1; Mesa supplies the GL context
ok   Natives: OpenAL, Cairo, GLFW, SkiaSharp, Harmony and protobuf-net
ok   Project: MyMod.Tests.csproj
ok   Ports: four loopback ports could be bound
```

The checks are:

- **Vintage Story**: the install named by `--game`, `VINTAGE_STORY` or a default folder, the version
  the game reports, whether the folder is vanilla or carries Optimum, and the two game DLLs.
- **.NET**: the runtime Pharos runs on, against the major the game needs (10 for 1.22.x, 8 for
  1.21.x).
- **OpenGL**: a display on Linux, or `xvfb-run` when there is none. A client scenario is still the
  only check that creates a context.
- **Natives**: the OpenAL, Cairo, GLFW, SkiaSharp, Harmony and protobuf-net files in the game's
  `Lib` folder.
- **Project**: the test project's Pharos package and its `VintagestoryAPI` reference, when there is
  a project in the folder.
- **Ports**: four loopback ports can be bound for a server and its clients.

`--json` writes schema version 2 with `allGood`, `exitCode` and a `checks` array. A check has
`name`, `status` (`ok`, `warn` or `fail`), `message` and sometimes `hint`. When an install is
available, `gameContracts` includes the reference game version, checked game version, member
signatures, all Pharos drivers that use each contract, a per-driver `coverageMatrix`, and the elapsed
time. Matrix entries are `available`, `unavailable`, or `unverified` for the checked game version;
runtime failures recorded in the process are merged into the same matrix. The public
`GameContractAvailability.GetStatus` API returns `Unknown` when that process has no verification
record for the requested driver and version.
The compatibility workflow pins the reference version and attaches this JSON for each checked
install. `--contracts-only` skips machine checks so the same contract report can run in compatibility CI.

The CLI embeds a versioned 1.22.7 contract manifest covering reflected members, Harmony targets, and
`UnsafeAccessor` targets. Doctor checks its signatures against the selected install in under a second.
`--contracts-reference` is optional; when supplied, its game version must match the embedded manifest
baseline. Compatibility CI preserves the pinned baseline install and passes it while checking each
matrix version. Runtime-dependent lookups are listed in `dynamicLookups` and classified in exactly one
of `requiredDynamicLookups`, `optionalDynamicLookups` or `coveredDynamicLookups`. Optional entries
include a reason and remain visible without blocking the contract gate; required unresolved lookups
mark their driver surface `unverified`. Missing or ambiguous members resolved through `GameMembers` throw
`GameContractException` with the target, member, driver and loaded game version. Runtime failures
also mark that driver unavailable in `GameContractAvailability.CoverageMatrix` until the process ends.

`--fix` writes only files that are safe to write:

- `pharos-headless.sh` when there is no display: it sets `LIBGL_ALWAYS_SOFTWARE=1` and runs the
  command under `xvfb-run`;
- `pharos.runsettings` when there is a project: it sets `VINTAGE_STORY` and `LIBGL_ALWAYS_SOFTWARE`
  for a runner that reads run settings.

The exit code is 0 when no check failed, 1 when a check failed and 2 when doctor could not run.
Warnings do not fail the command.

## Init

```bash
pharos init
pharos init --dir tests/MyMod.Tests --mod-project src/MyMod/MyMod.csproj --name MyMod.Tests
```

`init` writes:

- `MyMod.Tests.csproj`, which references `Zaldaryon.Pharos.XUnit` and the mod project, and takes
  `VintageStoryPath` from `VINTAGE_STORY`;
- `SmokeTests.cs`, one server scenario that boots the server;
- `xunit.runner.json`, which keeps test collections serial because the game keeps its state in
  statics.

It then runs the doctor on the new project. It does not build the project; the next command is a
`dotnet test` on the new file.

`init` refuses a nonempty folder unless `--force` is passed. An existing file in a forced folder is
overwritten only when it has the names above.

## Limits

- The graphics check reads the display and `xvfb-run`; it does not create a GL context. A client
  scenario reports the context it could not create.
- `--fix` does not install packages, start a display server or write the game. It writes the two
  files named above.
- `init` writes a minimal project. The `pharos-mod-tests` template writes a fuller one, with an
  xUnit v3 variant, and `pharos-ci` a workflow that runs it; see [Templates](templates.md).
