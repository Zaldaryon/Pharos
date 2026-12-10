# NUnit, MSTest and TUnit

Pharos scenarios run under xUnit, NUnit, MSTest and TUnit. The three packages below are previews,
versioned `0.8.0-preview` like `Zaldaryon.Pharos.XUnit.V3`. They use the attribute names and base
classes of the xUnit packages: a test class still inherits `ServerScenarioBase`,
`ClientScenarioBase` or `ClientServerScenarioBase`, and a test method still carries
`[ServerScenario]`, `[ClientScenario]` or `[ClientServerScenario]`.

| Package | Framework | Tested with |
|---|---|---|
| `Zaldaryon.Pharos.NUnit` | NUnit 4.3 or later | NUnit 4.6.1 and 5.0.0, NUnit3TestAdapter 6.4.0 |
| `Zaldaryon.Pharos.MSTest` | MSTest 4.0 or later | MSTest 4.5.3 |
| `Zaldaryon.Pharos.TUnit` | TUnit 1.91.0 | TUnit 1.91.0 |

TUnit changes its extension points between minor versions, so the TUnit package names the version
it was built and tested with. A later TUnit may need a later Pharos package.

Each package hands the test to the same scenario engine, which runs the gates, the attempts, the
watchdog, the failure artifacts and the isolation report. A conformance suite runs the same
scenario bodies under all four frameworks in CI, on Linux and Windows, and fails when one framework
reports a scenario differently from xUnit. See [Conformance](#conformance).

## A new test project

```bash
dotnet new install Zaldaryon.Pharos.Templates
dotnet new pharos-mod-tests -o MyMod.Tests --mod-project ../MyMod/MyMod.csproj --framework nunit
```

`--framework` takes `nunit`, `mstest` or `tunit` as well as `xunit2` and `xunit3`. See
[Templates](templates.md).

## Writing scenarios

NUnit:

```cs
using NUnit.Framework;
using Zaldaryon.Pharos.NUnit;
using Zaldaryon.Pharos.XUnit;

public sealed class ForgeTests : ServerScenarioBase
{
    [ServerScenario]
    public void Forge_heats() => Server.Ticks(20);

    [ServerScenario(Attempts = 2)]
    [TestCase("copper")]
    [TestCase("tin")]
    public void Ingot_melts(string metal) { }
}
```

MSTest:

```cs
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zaldaryon.Pharos.MSTest;
using Zaldaryon.Pharos.XUnit;

[TestClass]
public sealed class ForgeTests : ServerScenarioBase
{
    [ServerScenario]
    public void Forge_heats() => Server.Ticks(20);

    [ServerScenario]
    [DataRow("copper")]
    [DataRow("tin")]
    public void Ingot_melts(string metal) { }
}
```

TUnit, where the scenario attribute goes next to `[Test]`:

```cs
using TUnit.Core;
using Zaldaryon.Pharos.TUnit;
using Zaldaryon.Pharos.XUnit;

public sealed class ForgeTests : ServerScenarioBase
{
    [Test]
    [ServerScenario]
    public void Forge_heats() => Server.Ticks(20);

    [Test]
    [ServerScenario]
    [Arguments("copper")]
    [Arguments("tin")]
    public void Ingot_melts(string metal) { }
}
```

The base classes live in the `Zaldaryon.Pharos.XUnit` namespace of the core package, whatever the
framework. Class attributes such as `[ServerWorld]`, `[ServerMods]` and `[RequireGameVersion]` work
as they do under xUnit.

### Rows

The framework's own data attributes give a scenario its rows: `[TestCase]` and `[TestCaseSource]`,
`[DataRow]` and `[DynamicData]`, `[Arguments]` and `[MethodDataSource]`. Each row is its own test
and gets its own attempts. Under xUnit the rows need `[ServerTheory]`; here the scenario attribute
takes them.

The Pharos matrix attributes are in each package: `[WorldConfigMatrix]`, `[ServerConfigMatrix]`,
`[ModConfigMatrix]`, `[ClientSettingsMatrix]`, `[ClientSettingsPairwise]`, `[WindowSizes]`,
`[CommandPrivilegeMatrix]`, `[Languages]`, `[AllLanguages]` and `[ContentSweep]`. A row that
`[ClientSettingsMatrix]` or `[WindowSizes]` skips is reported as skipped with its reason: NUnit
marks it ignored when it builds the tests, MSTest and TUnit when the row runs.

### Setup and cleanup

The engine builds a fresh instance of the test class for every attempt and calls its
`InitializeAsync` and `DisposeAsync`. The instance the framework builds itself never runs a
scenario. So per-test hooks would run on the wrong instance:

| Framework | Hooks a scenario class cannot have |
|---|---|
| NUnit | instance `[SetUp]`, `[TearDown]`, `[OneTimeSetUp]` and `[OneTimeTearDown]` methods |
| MSTest | instance `[TestInitialize]` and `[TestCleanup]` methods, and a `TestContext` property |
| TUnit | instance `[Before(Test)]` and `[After(Test)]` methods |

A scenario in such a class fails with a message naming the method or property. Override
`InitializeAsync` or `DisposeAsync`, calling the base method, or put the code in the test body.
Static hooks, such as a static `[OneTimeSetUp]` or `[ClassInitialize]`, run once for the class and
are fine.

### Serial runs

The game keeps process-wide static state, so scenarios never run at the same time in one process:

- NUnit: the scenario attributes set `ParallelScope.None`.
- MSTest: a scenario in an assembly marked `[Parallelize]` fails unless its class or method is
  marked `[DoNotParallelize]`. Parallel execution turned on in a runsettings file is not detected.
- TUnit: the scenario attributes add the `pharos` `[NotInParallel]` key.

`pharos run --parallel` runs test classes in separate worker processes, which is how to run
scenarios side by side.

### Categories

The NUnit and TUnit scenario attributes give the test the `Live` category, as the xUnit ones do.
MSTest reads categories from category attributes only, so add `[Live]` from
`Zaldaryon.Pharos.MSTest` to a class or method to filter it with
`dotnet test --filter TestCategory=Live`. `pharos run` finds MSTest scenarios without it.

### Smoke test

`ModSmokeTest` is in each package. MSTest runs it in a class marked `[TestClass]`, and TUnit in a
class marked `[InheritsTests]`:

```cs
[InheritsTests]
public sealed class Smoke : ModSmokeTest;
```

## Running with pharos run

`pharos run` reads the test project's `.deps.json` to choose how to list and run its tests:

- NUnit and MSTest run through `dotnet vstest`, as xUnit v2 does, with `Category=Live` or
  `TestCategory=Live` choosing the tests that get a worker per class. MSTest scenarios also count,
  found from the assembly's metadata.
- TUnit runs as its own test application on Microsoft.Testing.Platform. `pharos run` lists the
  `[Test]` methods from the assembly's metadata, base classes marked `[InheritsTests]` included,
  gives each class a worker of its own, and selects its methods with `--treenode-filter`. The
  `--filter` expression is evaluated by `pharos run`, with the `FullyQualifiedName`, `Name`,
  `ClassName` and `Category` (or `TestCategory`, `Trait`, `Traits`) properties. A `DisplayName`
  term selects every row of a method.

`pharos run --debug-class` runs xUnit tests only. For the other frameworks, start the test under
the IDE's runner with the debugger attached.

TUnit reads no runsettings file, so set `LIBGL_ALWAYS_SOFTWARE`, `ALSOFT_DRIVERS` and the `PHAROS_*`
variables in the environment that runs the tests.

The merged TRX, `pharos-run.json`, `pharos report` and `pharos diff` work as they do for xUnit.
NUnit, MSTest and TUnit name a test in the TRX by its method and row values, without the class,
while xUnit uses the full name. `pharos diff` matches tests by class and name, so two classes with a
method of the same name stay apart.

## Conformance

`tests/Conformance` holds one test project per framework. They compile the same scenario bodies
from `ConformanceScenarios.cs`, with only the attributes changed: a pass, a failure, a skip in the
body, a skip at a game version gate, a retry that passes on its second attempt, data rows, a
`[ServerConfigMatrix]`, an inherited scenario and a body that outruns its watchdog.

CI runs each project with `pharos run`, NUnit on both 4.6 and 5.0, and
`scripts/check_adapter_conformance.py` compares the results with xUnit's. For every scenario it
compares the outcome, the number of attempts, whether the run was flaky, the phase a failure was
classified in, whether failure artifacts were saved, and whether the isolation report reached the
test output. To run it locally:

```bash
for framework in XUnit NUnit MSTest TUnit; do
  dotnet build tests/Conformance/Zaldaryon.Pharos.Conformance.$framework -c Release
  pharos run tests/Conformance/Zaldaryon.Pharos.Conformance.$framework --no-build --parallel 4 \
    --results-dir out/$framework
done
python3 scripts/check_adapter_conformance.py xunit=out/XUnit nunit=out/NUnit mstest=out/MSTest tunit=out/TUnit
```

Some scenarios fail on purpose, so `pharos run` exits with an error; the comparison is the result.
