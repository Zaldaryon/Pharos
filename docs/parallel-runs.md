# Parallel runs

The game keeps its state in statics, so one process holds one engine-mode client at a time and
`dotnet test` runs live scenarios one after another. `pharos run` runs them in several worker
processes at once:

```bash
pharos run tests/MyMod.Tests --filter "Category=Live" --parallel 4 --trx results.trx
pharos run tests/MyMod.Tests --list
```

It lists the tests without running them, splits them into groups, and runs each group in an
isolated worker process (`dotnet vstest` for xUnit v2 or Microsoft.Testing.Platform for xUnit v3),
`--parallel` at a time. The test framework runs each group exactly as `dotnet test` would:
fixtures, collections, Pharos's scenario runner, timeouts and skips all behave the same. The runner
then merges every worker's results into one TRX and one summary.

`run` needs no game install of its own. Its workers find the game the way your tests do, through
`VINTAGE_STORY`, or the install `--game` names.

## What runs where

- **Groups.**
  - Each test class in `Category=Live` (`[Trait(PharosTraits.Category, PharosTraits.Live)]`) gets
    a worker of its own.
  - Every other test shares one worker: those tests are quick, and a worker each would spend
    more time starting than testing.
  - When no test is in `Category=Live`, every class gets a worker of its own.
- **`--group collection`** gives each xUnit collection a worker instead of each class. Pharos's
  own live classes all sit in the `Sequential` collection, which only keeps them apart inside
  one process. Grouping by collection would run them in a single worker, so class is the
  default.
- **Order.** The longest groups start first, going by the durations in the last run's merged
  TRX when there is one; otherwise the larger groups start first. A group the last run did not
  have starts before the rest.
- **Filters.** `--filter` takes the same expressions as `dotnet test --filter`, and every worker
  applies it.
  - Listing evaluates fully qualified names and traits.
  - With a filter on `DisplayName` or `Name`, every test is listed and grouped, and the workers
    leave out the ones the filter does not match.

## What each worker gets

- **Its own data.** Each worker gets:
  - a client data folder, a server sandbox, and world and mod staging folders: temporary
    folders, as in any Pharos run;
  - its own ports: loopback sessions use in-memory networks, and servers that listen or
    `[DataFiles]` placeholders take free ports. A port is probed, then released for its user,
    so another process could take it in between. That is rare, but not impossible.
- **A display.** On Linux with no display (`DISPLAY` and `WAYLAND_DISPLAY` unset) and `xvfb-run`
  installed, each worker runs under a virtual display of its own. `--xvfb always` insists on
  one, and `--xvfb never` shares whatever display the runner has. Under a CI job already wrapped
  in `xvfb-run`, workers share that display; Pharos's clients do not need focus, so that works.
- **A share of the cores.** Mesa's software renderer uses every core for each client. Each worker
  gets `LP_NUM_THREADS` = cores ÷ workers, unless you set it.
  - Live tests also use the CPU heavily for the game itself: more workers than cores slows every
    one of them, and timing-sensitive watchdogs may trip.
  - Raise `PHAROS_TIMEOUT_SCALE` when you push the count up.
  - Each engine client also takes several hundred MB of memory.
- **Failure artifacts** under `<results-dir>/artifacts/worker-<n>`, or under `PHAROS_ARTIFACTS`
  when it is set. Every worker's `run.json` carries the same run id.

Resources outside the machine are shared: a remote dedicated server (`PHAROS_REMOTE_SERVER`) or
one online account. Keep the tests that use one of them in a single class, so they run in one
worker.

## Debugging one class

Use `--debug-class` to run one xUnit v2 or v3 class inside the Pharos process. This keeps the
test code in the process you attach the debugger to, rather than in a worker or test host:

```bash
pharos run tests/MyMod.Tests --debug-class MyMod.Tests.ForgeTests --wait-for-debugger
```

Pharos prints its PID and waits for the debugger before loading the test assembly. The class name
can be fully qualified or a short name that identifies exactly one class. `--filter` may only be
the matching class filter (`FullyQualifiedName~MyMod.Tests.ForgeTests`). To run one test method,
choose a class that contains only that method or use the normal worker mode with `--filter`.

Debug mode runs in the current process without worker isolation or Pharos watchdog timeouts, and
does not write TRX, JSON, HTML, or failure artifacts. The selected tests can change process-wide
state and can terminate the Pharos process. It cannot be combined with multiple workers, collection
grouping, sharding, repeats, reruns, quarantine, timeout overrides, `--results-dir`, or those output
options. If the tests need a display on a headless Linux machine, start Pharos under `xvfb-run`.

## Crashes and hangs

- **Crashes.** A worker whose test host crashes, or that stops before writing its results, fails
  its group with a result named `<group> (worker aborted)`. This also covers a crash after the
  last test, while fixtures are disposed. When listing applied the filter, every listed test the
  worker never reported fails too, with the end of the worker's output.
- **Hangs.** vstest stops a test host whose current test has run longer than `--test-timeout`
  (30 minutes, scaled by `PHAROS_TIMEOUT_SCALE`). The results it had are kept. Pharos's own
  scenario watchdogs normally fail a hung test long before.
- **Whole workers.** A worker that runs longer than `--worker-timeout` (60 minutes, scaled) is
  stopped with its whole process tree.
- **Stopping the run.** Ctrl+C, or SIGTERM from a CI runner, stops every worker.

A crash or a hang never hangs the run, and never passes.

## Output

- **Text.** The count of test methods listed (a theory once), a line for each finished group with
  its results (each theory row counted), then the failed tests with the start of their
  messages, the slowest groups, and a summary in the style of `dotnet test`. Each worker's full
  output is in `<results-dir>/workers/<n>.log`, beside its TRX and settings.
- **`--trx`.** One TRX with every result from every worker, and the errors vstest recorded. The
  default is `<results-dir>/pharos.trx`. Attachments stay where each worker wrote them, under
  `<results-dir>/workers/<n>`.
- **`--json`.** JSON lines on standard output instead of text:
  - `listed`;
  - `started`;
  - `groupStarted`;
  - `test`, one per result;
  - `groupFinished`, with `crashed` and `aborted`;
  - `summary`.
- **Exit codes.**
  - 0: every test passed, or none matched;
  - 1: a test failed, or a worker crashed or hung;
  - 2: the arguments were wrong, or the tests could not be built or listed.

## Repeating flaky scenarios

Pharos scenario Fact and Theory attributes accept `Attempts` and `RequiredSuccesses`. Defaults
are one attempt and one success. Each attempt creates a fresh scenario instance and runs its
complete setup, seed, environment, body, cleanup and teardown lifecycle. The runner stops once it
has enough successful attempts or cannot reach the required count. Only a classified body
failure is retried; setup, cleanup, teardown, timeout, cancellation, skip and worker failures
remain failures or skips. xUnit and TRX still receive one final result for each theory row.

Each `pharos run` writes a versioned `pharos-run.json` beside the merged TRX, with raw/final
outcomes, attempt history, flaky status, worker state, lost tests and each test's metric summaries.
Worker attempt fragments are diagnostic metadata; if a fragment cannot be written or read, flaky
status is unknown and the test result is unchanged.

```bash
pharos run tests/MyMod.Tests --filter "Category=Live" --repeat 5
pharos run tests/MyMod.Tests --filter "FullyQualifiedName~MyScenario" --until-fail --max 100
pharos run tests/MyMod.Tests --rerun-failed pharos-run/pharos-run.json
pharos run tests/MyMod.Tests --quarantine pharos.quarantine.json
```

`--repeat N` gives every run its own TRX and manifest under `run-001`, `run-002`, and so on,
then writes `pharos-repeat.json` with the aggregate. `--until-fail` requires a positive `--max`
and stops at the first raw test or infrastructure failure, even when a test failure is
quarantined for the command's exit status. `--rerun-failed` selects exact failed method and
theory display rows from a run manifest; it reports success without starting workers when there
are no raw test failures.

Quarantine is optional and only changes `pharos run`'s summary and exit code. TRX and manifest
raw outcomes retain the actual failure. A quarantine entry needs an exact fully qualified method,
an owner and an ISO `YYYY-MM-DD` expiry; an optional display name narrows it to a theory row.
Expiry is evaluated in UTC, and the listed day remains valid through that date. Only failures
whose attempt metadata identifies the body phase can be quarantined. Setup/cleanup/watchdog,
cancelled, lost and worker-level failures remain failures. A missing or invalid attempt fragment
fails closed and does not qualify for quarantine.
The text and JSON summaries count quarantined rows separately from passed, failed and skipped.

Example `pharos.quarantine.json`:

```json
{
  "schemaVersion": 1,
  "entries": [
    {
      "fullyQualifiedName": "MyMod.Tests.WorldScenarios.GeneratesCave",
      "displayName": "GeneratesCave(seed: 17)",
      "owner": "team-world",
      "expiresOn": "2026-11-01"
    }
  ]
}
```

## In CI

```yaml
- name: Live tests
  run: pharos run tests/MyMod.Tests --no-build --filter "Category=Live" --parallel 2 --trx live.trx
  env:
    VINTAGE_STORY: ${{ github.workspace }}/vs
    PHAROS_TIMEOUT_SCALE: "2"
- uses: actions/upload-artifact@v4
  if: failure()
  with:
    name: pharos-run
    path: pharos-run/
```

GitHub's standard Linux runners have four cores: two workers is a good start.

## Options

| Option | Default | |
|---|---|---|
| `--filter <expr>` | | A `dotnet test` filter. |
| `-p`, `--parallel <n>` | 1 | Workers at once. |
| `--group class\|collection` | class | How live tests are split. |
| `--list` | | List the groups and tests; run nothing. |
| `--trx <path>` | `<results-dir>/pharos.trx` | The merged results. |
| `--results-dir <dir>` | `pharos-run` | Worker logs, TRX files, artifacts. |
| `--test-timeout <min>` | 30 | Per test, before vstest stops the test host. |
| `--worker-timeout <min>` | 60 | Per worker, before it is stopped. |
| `--json` | | JSON lines instead of text. |
| `--repeat <n>` | 1 | Run independent complete runs and aggregate their manifests. |
| `--until-fail --max <n>` | | Repeat until any raw test or infrastructure failure, bounded by `n`. |
| `--rerun-failed <manifest>` | | Rerun raw failed test rows from a `pharos-run.json` manifest. |
| `--quarantine <json>` | | Apply an expiring, exact-name quarantine file to eligible body failures. |
| `--coverage` | | Measure mod assemblies discovered from `[ServerMods]` and `[ClientMods]`. Requires `dotnet-coverage` on `PATH`. |
| `--coverage-include <glob>` | | Include a mod DLL filename glob instead of discovering declarations; repeatable. |
| `--coverage-per-test` | | Write an isolated snapshot for every Pharos scenario and an `impact.json` mapping scenarios to files. |
| `--debug-class <name>` | | Run one xUnit class inside the Pharos process for debugging. |
| `--wait-for-debugger` | | Print the process ID and wait for a debugger before running. |
| `-c`, `--configuration <c>` | Release | A project's build configuration. |
| `--no-build` | | Use a project's last build. |
| `--game <path>` | `VINTAGE_STORY` | The game install workers use. |
| `--xvfb auto\|always\|never` | auto | A virtual display per worker. |
| `-v`, `--verbose` | | Print each worker's command and filter. |

Coverage reports are written to `PHAROS_ARTIFACTS/coverage/coverage.cobertura.xml` when that
variable is set, or to `<results-dir>/artifacts/coverage/coverage.cobertura.xml` otherwise.
Repeated runs and shards get separate subdirectories. Install the collector with
`dotnet tool install --global dotnet-coverage`. Mod assemblies need matching PDB files for source
line coverage. Automatic mod discovery stages adjacent PDB files from declared mod archives into
the run's private coverage folder; `--coverage-include` expects PDBs beside the DLL or on the
collector's standard symbol search path.
Dynamic instrumentation is not available on Linux ARM64 or macOS ARM64.

## Comparing two runs

`pharos diff before.trx after.trx` says what changed between two runs. It reports:

- tests that newly fail: failing in the second run, and passing, skipped or absent in the first;
- tests fixed, and tests still failing;
- tests newly skipped: skipped in the second run, and run in the first (a test that failed and is
  now skipped is never counted as fixed);
- tests that vanished, and new tests;
- passing tests that got much slower or faster.

```bash
pharos diff main.trx pr.trx --slower-than 50% --json > diff.json
pharos diff main.trx pr.trx --before-manifest main/pharos-run.json --after-manifest pr/pharos-run.json
```

| Option | Default | |
|---|---|---|
| `--slower-than <n%>` | 50% | Report a passing test more than this much slower... |
| `--min-delta <seconds>` | 1 | ...and at least this many seconds slower, so short tests do not count. |
| `--fail-on-slower` | off | Count slower tests as regressions. |
| `--fail-on-vanished` | off | Count tests gone from the second run as regressions. |
| `--fail-on-skipped` | off | Count newly skipped tests as regressions. |
| `--json` | off | Print the comparison as JSON. |
| `--before-manifest <json>` | | Attach flaky metadata from the first run manifest. |
| `--after-manifest <json>` | | Attach flaky metadata from the second run manifest. |

The text and JSON comparison reports a `flaky` value when its run manifest contains attempt
metadata. `true` means the test passed after an earlier failed attempt, `false` means it did not,
and an absent value means the metadata is unknown (for example, a legacy TRX or missing fragment).

Tests are matched by their class, method and display name, so each theory row is compared on its
own. A theory row whose display name changes from run to run (a GUID, a time, or arguments the
runner truncates with "...") shows up as one vanished and one new test every time. A test reported
twice in one file is compared by its worst result: failed, then passed, then skipped. A test that
took no time in the first run is reported slower by `--min-delta` alone.

A second run that stopped early, because its test host crashed or was stopped, or that has no
results while the first has some, always counts as a regression: the tests it never ran would
otherwise only show up as vanished.

Exit codes:

- 0: no regressions;
- 1: regressions (new failures, a second run that stopped early, and slower, vanished or newly
  skipped tests when asked);
- 2: bad arguments, or a file that is missing or is not a TRX file.

The JSON holds `schemaVersion` (1), the files and thresholds compared, `regressed` and `exitCode`,
`beforeAborted` and `afterAborted` when a run stopped early, one list per category (`newFailures`,
`fixed`, `stillFailing`, `newlySkipped`, `vanished`, `added`, `slower`, `faster`), and the test
counts. Each test gives its durations both as `"00:00:01.5"` strings and as `beforeSeconds` and
`afterSeconds` numbers.

A CI job can gate on the exit code directly: for instance, compare a pull request's run with the
latest run on main, or one game version's run with the next.
