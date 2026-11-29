# Mod sandbox guards

Scenario tests can detect and stop common managed API operations by mods. The guards are for accidental writes to a real Vintage Story data folder, unexpected network calls, process launches and managed reads of CI credentials. They are installed before the game loads mods.

This is an in-process guard, not an operating-system sandbox or a security boundary. Untrusted mod packs must run in an isolated container or runner with no secrets mounted.

## Modes

`SandboxMode` has three values:

| Mode | File, network and process operations outside the allowlist | Secret environment reads |
| --- | --- | --- |
| `Off` | Run without recording | Read normally |
| `Report` | Record and allow | Redact to `null` or omit from enumeration, and record |
| `Enforce` | Record and throw before the operation | Redact to `null` or omit from enumeration, and record |

The mode can be set on an assembly, test class, or test method. A method setting overrides a class setting, which overrides an assembly setting. With no attribute, scenario tests use `Enforce` when `CI` is `true` or `1`, and `Off` otherwise.

```csharp
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Scenarios;

[Sandbox(SandboxMode.Enforce)]
public sealed class ModSmokeTests : ServerScenarioBase
{
    [ServerScenario]
    public void Mod_keeps_writes_inside_its_sandbox()
    {
        PharosAssert.SandboxClean(Sandbox, "mymod");
    }
}
```

`ClientScenarioBase`, `ServerScenarioBase`, and `ClientServerScenarioBase` expose the current scenario's `Sandbox`. Its `Events` property is a snapshot of events observed so far. `PharosAssert.SandboxClean(sandbox, modId)` fails when the named mod has any recorded event. In `Enforce`, a blocked operation throws `SandboxViolationException` before producing its side effect; a test may catch it and inspect `sandbox.Events`.

## Guarded operations

- File and directory creation, mutation and write access through `File` (including async writes), `FileStream`, `RandomAccess`, `Directory`, `FileInfo` and `DirectoryInfo` are checked against the scenario data folder, the Vintage Story installation and the system temporary folder.
- `HttpClient` sends, legacy `WebRequest`/`WebClient` calls, `Socket.Connect`/`ConnectAsync`, and DNS lookups are checked. Loopback and Unix-domain socket connections are allowed.
- `Process.Start` is checked. Reports include the executable name, never its arguments.
- Managed `Environment.GetEnvironmentVariable` and `GetEnvironmentVariables` calls from a mod redact names containing common credential tokens (`TOKEN`, `KEY`, `SECRET`, `PASSWORD`, `CREDENTIAL`, `PAT`, `BEARER`, and related key suffixes), plus `NUGET_*`, `PHAROS_VS_*`, and `NIGHTVEIL_VS_*`. Values are never included in events.

Filesystem checks resolve symbolic links and parent traversal in filesystem order. Delete and move operations also check the directory entry's parent, so a link outside an allowed root cannot be removed or renamed just because it points inside. This still cannot eliminate time-of-check/time-of-use races.

Events identify the test, mod, operation, sanitized target and whether Pharos blocked it. HTTP reports contain only host and port, not URL paths or queries. xUnit output and `pharos report` include events, including events from passing tests. A `SandboxClean` assertion can be used when `Report` mode should make the scenario fail explicitly.

The current implementation guards managed APIs. It cannot stop P/Invoke or native calls, reflection, `/proc/self/environ`, symlink races, other filesystem APIs or direct process-memory access. A pre-existing hard link inside an allowed root can also share a file with a path outside that root; path-based guards cannot detect the external name. Mods run in the test process and can bypass Harmony hooks. Keep valuable credentials out of runs that execute untrusted mods.
