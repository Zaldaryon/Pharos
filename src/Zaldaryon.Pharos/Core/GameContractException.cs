namespace Zaldaryon.Pharos.Core;

/// <summary>
/// Reports a game member contract that is missing or ambiguous in the installed Vintage Story
/// version. The exception identifies the affected Pharos caller and the member that could not be
/// resolved.
/// </summary>
public sealed class GameContractException : InvalidOperationException
{
    internal GameContractException(string driver, Type targetType, string memberName, string reason, IReadOnlyList<string>? candidates = null)
        : base(CreateMessage(driver, targetType, memberName, reason, candidates))
    {
        Driver = driver;
        TargetType = targetType.FullName ?? targetType.Name;
        MemberName = memberName;
        GameVersion = InstalledGame.Version;
        Candidates = candidates ?? [];
        GameContractAvailability.MarkUnavailable(Driver, GameVersion, Message);
    }

    /// <summary>The Pharos method that required the missing member.</summary>
    public string Driver { get; }

    /// <summary>The full name of the game type that was inspected.</summary>
    public string TargetType { get; }

    /// <summary>The game member name that could not be resolved uniquely.</summary>
    public string MemberName { get; }

    /// <summary>The installed Vintage Story version, or <c>unknown</c> when unavailable.</summary>
    public string GameVersion { get; }

    /// <summary>Candidate signatures when the name matched more than one member.</summary>
    public IReadOnlyList<string> Candidates { get; }

    internal static GameContractException Missing(Type targetType, string memberName) =>
        new(Caller(), targetType, memberName, "the member was not found");

    internal static GameContractException Ambiguous(Type targetType, string memberName, IReadOnlyList<string> candidates) =>
        new(Caller(), targetType, memberName, "the member matched multiple overloads", candidates);

    private static string Caller()
    {
        System.Reflection.MethodBase? caller = new System.Diagnostics.StackTrace(fNeedFileInfo: false)
            .GetFrames()?
            .Select(frame => frame.GetMethod())
            .FirstOrDefault(method => method?.DeclaringType is { } type
                && type != typeof(GameContractException)
                && type != typeof(Zaldaryon.Pharos.Server.GameMembers));
        return caller == null ? "unknown Pharos driver" : DriverName(caller);
    }

    internal static string DriverName(System.Reflection.MethodBase method)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (method.DeclaringType is not { } declaringType) return method.Name;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Static;

        if (method.Name == "MoveNext" && declaringType.DeclaringType is { } asyncOwner)
        {
            System.Reflection.MethodBase? original = asyncOwner.GetMethods(flags)
                .Cast<System.Reflection.MethodBase>()
                .Concat(asyncOwner.GetConstructors(flags))
                .FirstOrDefault(candidate => candidate.GetCustomAttributes(inherit: false).OfType<System.Runtime.CompilerServices.StateMachineAttribute>()
                    .Any(attribute => attribute.StateMachineType == declaringType));
            if (original != null) return PlainName(original);
        }

        if (method.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false)
            || declaringType.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false)
            || method.Name.StartsWith('<'))
        {
            int start = method.Name.IndexOf('<');
            int end = start < 0 ? -1 : method.Name.IndexOf('>', start + 1);
            if (start >= 0 && end > start + 1)
            {
                string originalName = method.Name[(start + 1)..end];
                Type owner = declaringType.DeclaringType ?? declaringType;
                return $"{owner.FullName}.{originalName}";
            }
        }

        return PlainName(method);

        static string PlainName(System.Reflection.MethodBase value) =>
            $"{value.DeclaringType?.FullName ?? "unknown type"}.{value.Name}";
    }

    private static string CreateMessage(string driver, Type targetType, string memberName, string reason, IReadOnlyList<string>? candidates)
    {
        string version = InstalledGame.Version;
        string message = $"Pharos driver {driver} cannot use {targetType.FullName ?? targetType.Name}.{memberName} on Vintage Story {version}: {reason}.";
        return candidates is { Count: > 0 }
            ? $"{message} Candidates: {string.Join("; ", candidates)}."
            : message;
    }
}
