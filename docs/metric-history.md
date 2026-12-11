# Metric history, trends and budgets

A single [`pharos compare`](compare.md) cannot see a metric that drifts 3% per release. The history
store keeps every recorded metric so budgets, charts and pull request comments can look back. It is
a file: no service, no account, no network call.

## Record

```bash
pharos run MyMod.Tests --results-dir results
pharos history add results/pharos-run.json --store pharos-history \
  --branch main --commit "$GITHUB_SHA" --testbed linux-llvmpipe
```

`--store` takes a `.jsonl` file or a folder holding `history.jsonl`; `PHAROS_HISTORY_STORE` sets it
once. Keep it in a `pharos-history` branch, in the CI cache, or anywhere on disk. Each line is one
metric of one test, or one test's outcome, duration and boot time. A line cut short by an
interrupted job is skipped.

Series are separate per test, metric, testbed and series version. Name the testbed after the
machine and driver (`linux-llvmpipe`, `windows-nvidia`) so software rendering and a GPU never share
numbers; `GlRendererInfo.TestbedKey` builds that name from a live renderer. Without `--testbed` the
key is `<os>-unknown`.

When a test starts measuring something else, bump its version to start a new series:

```csharp
using Zaldaryon.Pharos.Metrics;

[CollectMetrics(Version = 2)]
public class ForgeTests : ClientServerScenarioBase { }
```

`[FrameBudget(Version = 2)]` does the same.

## Budgets over history

```csharp
using Zaldaryon.Pharos.Metrics;
using Zaldaryon.Pharos.Metrics.History;

[CollectMetrics]
public class ForgeBudgetTests : ClientServerScenarioBase
{
    public void CheckForge(double[] samples)
    {
        foreach (double ms in samples) Zaldaryon.Pharos.Metrics.Metrics.Record("forge.ms", ms, MetricUnit.Milliseconds);

        PerfBudget.AssertNoRegression("forge.ms", samples,
            History.Last(20, testbed: "linux-llvmpipe"));
    }
}
```

The window reads the running test's own series. Set `seriesVersion` when the test declares one, and
`test` outside a scenario. A sampled metric regresses when the Mann-Whitney test is significant
(p < 0.05) and the median is worse by at least `minEffect` (5%). It needs two samples on each side.
An exact metric (a count or a byte total) is compared directly with the history median, and any
change in the worse direction fails. With no history, too few samples, or a window that mixes
testbeds or tests, the result is `Inconclusive` and passes, so check `Verdict` if that matters to you.

For absolute limits use `PerfBudget.AssertAbsolute(name, measured, limit)`. `FrameBaseline.Check`
also accepts a window, and compares the measurement's per-frame work time with it.

## Dashboard

```bash
pharos dashboard --history pharos-history --out site/ --budgets pharos.compare.json --compat compatibility.md
```

The site is static HTML and SVG with no script: per metric, a chart with commits on the x axis, the
budget line and markers where the series changed; per test, outcomes, median duration and flaky
rate; boot time per class; and the first table of the `--compat` Markdown or JSON file. The budget
line applies the rule to the first value of each series. Markers use the same rank test as
`pharos compare`, five points on each side, so a timed series needs ten points before it can be
marked. An exact series is marked at every change.

This repository's [`dashboard.yml`](../.github/workflows/dashboard.yml) records each green run of
`main` and publishes to GitHub Pages; copy it for your own. The
[reusable mod workflow](templates.md) takes `history: true` to keep history in the Actions cache, point
`History.Last(...)` at it during the tests and add the site to its uploaded results.

## Pull request comment

```yaml
permissions:
  contents: read
  pull-requests: write

steps:
  - uses: actions/checkout@v4
    with:
      fetch-depth: 0
  # set up .NET and Vintage Story here
  - uses: Zaldaryon/Pharos/.github/actions/compare-comment@main
    with:
      test-project: MyMod.Tests
      budgets: pharos.compare.json
      testbed: linux-llvmpipe
```

The action needs a CLI that has `compare --comment`. Until a Pharos release ships it, build
`Zaldaryon.Pharos.Cli` from `main` and put `pharos` on `PATH` before this step.

It compares against the pull request's base commit, then creates or updates one comment with the
verdict counts, outcome changes, regressed, improved, added and removed metrics, and links. With
`comparison-json` it only renders a report you already have. A pull request from a fork has a
read-only token, so the comment goes to the step summary instead. Do not switch to
`pull_request_target` to get around that: the action runs the pull request's code.

Locally, `pharos compare ... --comment comment.md` or
`pharos compare --from-json compare.json --comment comment.md` writes the same text.

## Export

```bash
pharos history export --store pharos-history --format bencher --out bencher.json
pharos history export --store pharos-history --format benchmarkdotnet-json --out summary.json
pharos history export --store pharos-history --format csv --out metrics.csv
```

`--testbed`, `--branch`, `--metric` (with `*` and `?`) and `--limit` narrow the export. The
BenchmarkDotNet file follows the shape of its summary JSON with the fields history has.
