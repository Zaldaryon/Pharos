namespace Zaldaryon.Pharos;

/// <summary>The simulated or external time sources a driver method may observe or change.</summary>
[Flags]
public enum TimeDomain
{
    /// <summary>The method does not depend on a time source.</summary>
    None = 0,

    /// <summary>Server ticks or client frames.</summary>
    Ticks = 1 << 0,

    /// <summary>The in-game calendar.</summary>
    Calendar = 1 << 1,

    /// <summary>Elapsed time supplied to a simulation step.</summary>
    Dt = 1 << 2,

    /// <summary>Seeded random sources.</summary>
    Random = 1 << 3,

    /// <summary>Work performed by background systems.</summary>
    Background = 1 << 4,

    /// <summary>Wall-clock time used only to bound or report a measurement.</summary>
    WallClockMeasurement = 1 << 5,
}

/// <summary>Declares the time sources a public driver method may observe or change.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class TimeDomainAttribute : Attribute
{
    /// <summary>Declares the time sources the method may observe or change.</summary>
    public TimeDomainAttribute(TimeDomain domain) => Domain = domain;

    /// <summary>Declares a wall-clock measurement, with an explanation for why it needs real time.</summary>
    public TimeDomainAttribute(TimeDomain domain, string rationale)
    {
        Domain = domain;
        Rationale = rationale;
    }

    /// <summary>The declared time sources.</summary>
    public TimeDomain Domain { get; }

    /// <summary>Why a method needs wall-clock time, or null when it does not.</summary>
    public string? Rationale { get; }
}
