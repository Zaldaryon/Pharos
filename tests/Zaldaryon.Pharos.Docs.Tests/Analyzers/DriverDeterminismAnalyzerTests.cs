using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Zaldaryon.Pharos.Analyzers;

namespace Zaldaryon.Pharos.Docs.Tests.Analyzers;

public sealed class DriverDeterminismAnalyzerTests
{
    private readonly DriverDeterminismAnalyzer _analyzer = new();

    [Fact]
    public async Task DirectWallClockAndUnseededRandomSourcesInPharosDriver_AreErrors()
    {
        const string source = """
        using System;
        using System.Diagnostics;
        using DateClock = System.DateTime;
        using HostClock = System.Environment;

        namespace Zaldaryon.Pharos
        {
            public enum TimeDomain { None = 0 }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TimeDomainAttribute(TimeDomain domain, string? rationale = null) : Attribute;
        }

        namespace Zaldaryon.Pharos.Server
        {
            public sealed class ClockDriver
            {
                [TimeDomain(TimeDomain.None)]
                public int Read()
                {
                    _ = DateTime.UtcNow;
                    _ = DateClock.Now;
                    _ = Environment.TickCount;
                    _ = HostClock.TickCount64;
                    _ = Random.Shared;
                    _ = new Random();
                    _ = Stopwatch.GetTimestamp();
                    _ = Stopwatch.GetElapsedTime(0);
                    return 0;
                }

                [TimeDomain(TimeDomain.None)]
                public System.TimeSpan ReadElapsed(Stopwatch watch) => watch.Elapsed;
            }
        }
        """;

        var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync(_analyzer, source);

        Assert.True(diagnostics.Length == 9,
            string.Join("\n", diagnostics.Select(diagnostic => $"{diagnostic.Id}: {diagnostic.GetMessage()}")));
        Assert.All(diagnostics, diagnostic => Assert.Equal(DiagnosticIds.NondeterministicDriverSource, diagnostic.Id));
    }

    [Fact]
    public async Task SeededRandomOutsidePharosAndDeclaredMeasurement_AreAllowed()
    {
        const string source = """
        using System;
        using System.Diagnostics;

        namespace Zaldaryon.Pharos
        {
            [Flags]
            public enum TimeDomain { None = 0, Dt = 4, WallClockMeasurement = 32 }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TimeDomainAttribute(TimeDomain domain, string? rationale = null) : Attribute;
        }

        namespace Zaldaryon.Pharos.UI
        {
            public sealed class HandbookDriver
            {
                [TimeDomain(TimeDomain.WallClockMeasurement, "Bounds a diagnostic measurement.")]
                public Stopwatch StartMeasurement()
                {
                    _ = Stopwatch.GetElapsedTime(0);
                    return Stopwatch.StartNew();
                }
            }
        }

        namespace Mods
        {
            public sealed class RandomDriver
            {
                public int Next() => new Random(42).Next();
            }
        }
        """;

        var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync(_analyzer, source);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task WallClockMeasurementDeclaration_DoesNotAllowUnseededRandom_AndNeedsRationale()
    {
        const string source = """
        using System;

        namespace Zaldaryon.Pharos
        {
            public enum TimeDomain { WallClockMeasurement = 32 }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TimeDomainAttribute(TimeDomain domain, string? rationale = null) : Attribute;
        }

        namespace Zaldaryon.Pharos.Server
        {
            public sealed class MeasureDriver
            {
                [TimeDomain(TimeDomain.WallClockMeasurement)]
                public int Next() => Random.Shared.Next();
            }
        }
        """;

        var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync(_analyzer, source);

        Assert.Equal(2, diagnostics.Length);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.NondeterministicDriverSource);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == DiagnosticIds.InvalidDriverTimeDomain);
    }

    [Fact]
    public async Task DtDeclaration_DoesNotAllowAnArbitraryStopwatch()
    {
        const string source = """
        using System;
        using System.Diagnostics;

        namespace Zaldaryon.Pharos
        {
            [Flags]
            public enum TimeDomain { None = 0, Dt = 4 }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TimeDomainAttribute(TimeDomain domain) : Attribute;
        }

        namespace Zaldaryon.Pharos.Server
        {
            public sealed class ClockDriver
            {
                [TimeDomain(TimeDomain.Dt)]
                public TimeSpan ReadElapsed(Stopwatch watch) => watch.Elapsed;
            }
        }
        """;

        var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync(_analyzer, source);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticIds.NondeterministicDriverSource, diagnostic.Id);
    }

    [Fact]
    public async Task KnownCalendarVirtualClockBridge_MayReadPatchedElapsedTime()
    {
        const string source = """
        using System;
        using System.Diagnostics;

        namespace Zaldaryon.Pharos
        {
            [Flags]
            public enum TimeDomain { None = 0, Calendar = 2, Dt = 4 }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TimeDomainAttribute(TimeDomain domain) : Attribute;
        }

        namespace Zaldaryon.Pharos.Server
        {
            public static class ServerClockPatches
            {
                public static long? CalendarPendingMilliseconds(Stopwatch watch) => null;
            }

            public sealed class CalendarDriver
            {
                public static class Internals
                {
                    [TimeDomain(TimeDomain.Calendar | TimeDomain.Dt)]
                    public static double ProjectedSeconds(Stopwatch watch)
                    {
                        double elapsed = ServerClockPatches.CalendarPendingMilliseconds(watch) is { } simulatedMs
                            ? simulatedMs / 1000.0
                            : watch.Elapsed.TotalSeconds;
                        return elapsed;
                    }
                }
            }
        }
        """;

        var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync(_analyzer, source);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task TimeDomainRejectsUnknownFlagsAndUnexplainedWallClockMeasurement()
    {
        const string source = """
        using System;

        namespace Zaldaryon.Pharos
        {
            [Flags]
            public enum TimeDomain { None = 0, WallClockMeasurement = 32 }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TimeDomainAttribute(TimeDomain domain, string? rationale = null) : Attribute;
        }

        namespace Zaldaryon.Pharos.Server
        {
            public sealed class InvalidDomainsDriver
            {
                [TimeDomain(TimeDomain.WallClockMeasurement, " ")]
                public void MissingRationale() { }

                [TimeDomain((TimeDomain)128)]
                public void UnknownFlag() { }
            }
        }
        """;

        var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync(_analyzer, source);

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Equal(DiagnosticIds.InvalidDriverTimeDomain, diagnostic.Id));
    }

    [Fact]
    public async Task AdvancingTicksRequiresTheTicksTimeDomain()
    {
        const string source = """
        using System;

        namespace Zaldaryon.Pharos
        {
            [Flags]
            public enum TimeDomain { None = 0, Ticks = 1 }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TimeDomainAttribute(TimeDomain domain) : Attribute;
        }

        namespace Zaldaryon.Pharos.Server
        {
            public sealed class EmbeddedServerHost
            {
                public void Tick() { }
            }

            public sealed class WorldDriver
            {
                [TimeDomain(TimeDomain.None)]
                public void Run(EmbeddedServerHost host) => host.Tick();

                [TimeDomain(TimeDomain.Ticks)]
                public void Advance(EmbeddedServerHost host) => host.Tick();
            }
        }
        """;

        var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync(_analyzer, source);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticIds.DriverTicksNotDeclared, diagnostic.Id);
    }

    [Fact]
    public async Task PublicPharosDriverMethodWithoutTimeDomain_IsAnError()
    {
        const string source = """
        using System;

        namespace Zaldaryon.Pharos
        {
            public enum TimeDomain { None = 0 }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class TimeDomainAttribute(TimeDomain domain) : Attribute;
        }

        namespace Zaldaryon.Pharos.Server
        {
            public sealed class IncompleteDriver
            {
                public void Run() { }
            }
        }
        """;

        var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync(_analyzer, source);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticIds.DriverMethodMissingTimeDomain, diagnostic.Id);
    }
}
