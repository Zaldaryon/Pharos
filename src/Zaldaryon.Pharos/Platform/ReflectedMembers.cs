using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Platform;

/// <summary>A reflected or Harmony-patched member and the Pharos drivers that use it.</summary>
public sealed record ReflectedMember(string Assembly, string Type, string Member, IReadOnlyList<string> Drivers);

/// <summary>Registry of reflected game members, backed by the validated game-contract manifest.</summary>
public static class ReflectedMembers
{
    /// <summary>The declared game contracts, including optional and dynamically bound members.</summary>
    public static IReadOnlyList<ReflectedMember> All => GameContractInspector.ReflectedMembers
        .Select(contract => new ReflectedMember(contract.AssemblyName, contract.TypeName,
            contract.MemberName, contract.Drivers)).ToArray();
}
