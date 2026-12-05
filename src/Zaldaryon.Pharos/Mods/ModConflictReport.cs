using System.Text;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.Common;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Mods;

/// <summary>The kind of issue found while inspecting a booted mod set.</summary>
public enum ModConflictKind
{
    /// <summary>Multiple Harmony owners patch the same method.</summary>
    HarmonyPatchOverlap,
    /// <summary>Multiple mods applied a JSON patch to the same asset path.</summary>
    AssetPatchOverlap,
    /// <summary>A JSON patch failed or did not find its target.</summary>
    PatchFailure,
    /// <summary>Multiple registrations used the same block code.</summary>
    DuplicateBlockCode,
    /// <summary>Multiple registrations used the same item code.</summary>
    DuplicateItemCode,
    /// <summary>Multiple registrations used the same entity code.</summary>
    DuplicateEntityCode,
    /// <summary>Multiple recipes produce the same output code.</summary>
    RecipeOutputCollision,
    /// <summary>Multiple mods registered the same network channel.</summary>
    DuplicateNetworkChannel,
    /// <summary>The loader reported a missing or incompatible dependency.</summary>
    DependencyFailure,
    /// <summary>The loader disabled or failed to load a mod.</summary>
    DisabledOrErroredMod,
}

/// <summary>How strongly a finding indicates an incompatibility.</summary>
public enum ModConflictSeverity
{
    /// <summary>The finding is diagnostic and may be intentional.</summary>
    Warning,
    /// <summary>The loader or patching operation reported a failure.</summary>
    Error,
}

/// <summary>One Harmony patch installed on a target method.</summary>
public sealed record HarmonyPatchRecord(
    string TargetMethod,
    string Owner,
    string PatchType,
    string PatchMethod,
    int Priority,
    IReadOnlyList<string> Before,
    IReadOnlyList<string> After,
    bool CanSkipOriginal,
    string? ModId);

/// <summary>A registration captured while a mod system was running.</summary>
public sealed record RegistryRegistration(
    string Kind,
    string Code,
    string? ModId,
    EnumAppSide Side,
    int Order);

/// <summary>One conflict or compatibility warning found in a booted mod set.</summary>
public sealed record ModConflictFinding(
    ModConflictKind Kind,
    ModConflictSeverity Severity,
    EnumAppSide Side,
    string Key,
    IReadOnlyList<string> Mods,
    string Evidence);

/// <summary>The findings and coverage notes from inspecting a booted mod pack.</summary>
public sealed class ModConflictReport
{
    internal ModConflictReport(IEnumerable<ModConflictFinding> findings, IEnumerable<string> notes)
    {
        Findings = Array.AsReadOnly(findings
            .OrderBy(finding => finding.Severity)
            .ThenBy(finding => finding.Kind)
            .ThenBy(finding => finding.Side)
            .ThenBy(finding => finding.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray());
        Notes = Array.AsReadOnly(notes.Distinct(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Detected conflicts and warnings.</summary>
    public IReadOnlyList<ModConflictFinding> Findings { get; }

    /// <summary>Observability gaps that prevent a complete negative result.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>Whether the inspected loaders reported full coverage for the supported categories.</summary>
    public bool IsComplete => Notes.Count == 0;

    /// <summary>Formats findings and coverage notes for a command-line report.</summary>
    public string Format()
    {
        StringBuilder text = new();
        if (Findings.Count == 0) text.AppendLine("No mod conflicts were detected.");
        foreach (ModConflictFinding finding in Findings)
        {
            text.AppendLine($"{finding.Severity} {finding.Kind} [{finding.Side}] {finding.Key}");
            if (finding.Mods.Count > 0) text.AppendLine("  Mods: " + string.Join(", ", finding.Mods));
            text.AppendLine("  " + finding.Evidence);
        }
        foreach (string note in Notes) text.AppendLine("Coverage: " + note);
        return text.ToString();
    }
}

/// <summary>Analyzes real loader snapshots from the server, client, or both sides.</summary>
public static class ModConflicts
{
    /// <summary>Analyzes the server's booted mod set.</summary>
    public static ModConflictReport Analyze(EmbeddedServerHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return Analyze(host.Mods);
    }

    /// <summary>Analyzes the client's booted mod set.</summary>
    public static ModConflictReport Analyze(HeadlessClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        return Analyze(client.Mods);
    }

    /// <summary>Analyzes both sides of a loopback session after the client has joined.</summary>
    public static ModConflictReport Analyze(EmbeddedServerHost server, HeadlessClient client)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(client);
        return Analyze(server.Mods, client.Mods);
    }

    /// <summary>Analyzes one loader snapshot.</summary>
    public static ModConflictReport Analyze(ModLoadReport report) => Analyze(report, null);

    /// <summary>Analyzes one or both loader snapshots.</summary>
    public static ModConflictReport Analyze(ModLoadReport server, ModLoadReport? client)
    {
        ArgumentNullException.ThrowIfNull(server);
        List<ModConflictFinding> findings = [];
        List<string> notes = [];
        AddReport(server, findings, notes);
        if (client != null) AddReport(client, findings, notes);
        return new ModConflictReport(findings, notes);
    }

    private static void AddReport(ModLoadReport report, List<ModConflictFinding> findings, List<string> notes)
    {
        foreach (LoadedMod mod in report.Loaded.Values)
        {
            if (mod.Status is ModStatus.Disabled or ModStatus.Errored || mod.Error != null)
            {
                string evidence = mod.Error == null ? $"The loader marked {mod.Id} as {mod.Status}." : $"{mod.Id}: {mod.Error}.";
                findings.Add(new ModConflictFinding(ModConflictKind.DisabledOrErroredMod, ModConflictSeverity.Error, report.Side, mod.Id, [mod.Id], evidence));
            }
        }

        foreach (string missing in report.MissingDependencies)
            findings.Add(new ModConflictFinding(ModConflictKind.DependencyFailure, ModConflictSeverity.Error, report.Side, missing, [], $"The loader could not resolve dependency '{missing}'."));

        foreach (PatchResult patch in report.Patches.Where(patch => patch.Outcome is PatchOutcome.Error or PatchOutcome.NotFound))
        {
            findings.Add(new ModConflictFinding(
                ModConflictKind.PatchFailure,
                ModConflictSeverity.Error,
                report.Side,
                patch.Target ?? patch.Source,
                [patch.SourceMod],
                patch.ToString()));
        }

        foreach (IGrouping<(string Target, string Path), PatchResult> group in report.Patches
            .Where(patch => patch.Outcome == PatchOutcome.Applied && patch.Target != null && patch.Path != null)
            .GroupBy(patch => (patch.Target!, patch.Path!), new AssetPatchKeyComparer()))
        {
            PatchResult[] patches = group.OrderBy(patch => patch.ApplyOrder ?? int.MaxValue).ToArray();
            string[] mods = patches.Select(patch => patch.SourceMod).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (mods.Length < 2) continue;
            string order = string.Join(" -> ", patches.Select(patch => $"{patch.SourceMod}[{patch.Index}] {patch.Op}"));
            findings.Add(new ModConflictFinding(
                ModConflictKind.AssetPatchOverlap,
                ModConflictSeverity.Warning,
                report.Side,
                group.Key.Target + group.Key.Path,
                mods,
                $"Applied patch order: {order}. The final value may depend on this order."));
        }

        foreach (IGrouping<string, HarmonyPatchRecord> group in report.HarmonyPatches
            .GroupBy(patch => patch.TargetMethod, StringComparer.Ordinal))
        {
            HarmonyPatchRecord[] patches = group.ToArray();
            string[] owners = patches.Select(patch => patch.Owner).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            string[] mods = patches.Select(patch => patch.ModId ?? patch.Owner).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
            if (owners.Length < 2 && mods.Length < 2) continue;
            string evidence = string.Join("; ", patches.OrderByDescending(patch => patch.Priority).Select(patch =>
                $"{patch.Owner} ({patch.PatchType} {patch.PatchMethod}, priority {patch.Priority}{(patch.CanSkipOriginal ? ", bool prefix can skip the original" : "")})"));
            findings.Add(new ModConflictFinding(ModConflictKind.HarmonyPatchOverlap, ModConflictSeverity.Warning, report.Side, group.Key, mods, evidence));
        }

        foreach (IGrouping<(string Kind, string Code), RegistryRegistration> group in report.Registrations
            .GroupBy(registration => (
                registration.Kind,
                registration.Code), new RegistrationKeyComparer()))
        {
            RegistryRegistration[] registrations = group.OrderBy(registration => registration.Order).ToArray();
            string[] mods = registrations.Select(registration => registration.ModId)
                .Where(modId => !string.IsNullOrWhiteSpace(modId))
                .Select(modId => modId!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (registrations.Length > 1
                && registrations.Any(registration => string.IsNullOrWhiteSpace(registration.ModId)))
            {
                notes.Add($"Registry registration ownership is unknown for {group.Key.Kind} '{group.Key.Code}'.");
            }
            // A single mod commonly registers several recipes with the same output and can
            // register the same channel from multiple systems. This report is about conflicts
            // between mods, so same-mod registrations are not cross-mod conflicts.
            if (mods.Length < 2) continue;
            ModConflictKind? kind = group.Key.Kind switch
            {
                "block" => ModConflictKind.DuplicateBlockCode,
                "item" => ModConflictKind.DuplicateItemCode,
                "entity" => ModConflictKind.DuplicateEntityCode,
                "recipe-output" => ModConflictKind.RecipeOutputCollision,
                "channel-tcp" or "channel-udp" => ModConflictKind.DuplicateNetworkChannel,
                _ => null,
            };
            if (kind == null) continue;
            ModConflictSeverity severity = kind == ModConflictKind.RecipeOutputCollision ? ModConflictSeverity.Warning : ModConflictSeverity.Error;
            findings.Add(new ModConflictFinding(kind.Value, severity, group.First().Side, group.Key.Code, mods,
                $"Registration attempts: {string.Join(" -> ", registrations.Select(registration =>
                {
                    string type = registration.Kind switch
                    {
                        "channel-tcp" => "TCP channel",
                        "channel-udp" => "UDP channel",
                        "recipe-output" => "recipe output",
                        _ => registration.Kind,
                    };
                    return $"{registration.ModId ?? "(unknown mod)"} ({type})";
                }))}."));
        }

        foreach (string note in report.Notes.Where(note => note.StartsWith("Harmony patch inspection is unavailable", StringComparison.Ordinal)
            || note.StartsWith("JSON patch inspection is unavailable", StringComparison.Ordinal)
            || note.StartsWith("JSON patch inspection is incomplete:", StringComparison.Ordinal)
            || note.StartsWith("Registry conflict inspection is unavailable", StringComparison.Ordinal)
            || note.StartsWith("Registry conflict inspection is incomplete:", StringComparison.Ordinal)
            || note.StartsWith("Registry registration ownership is unknown", StringComparison.Ordinal)))
            notes.Add($"{report.Side}: {note}");
    }

    private sealed class AssetPatchKeyComparer : IEqualityComparer<(string Target, string Path)>
    {
        public bool Equals((string Target, string Path) left, (string Target, string Path) right) =>
            StringComparer.OrdinalIgnoreCase.Equals(left.Target, right.Target) && StringComparer.Ordinal.Equals(left.Path, right.Path);

        public int GetHashCode((string Target, string Path) value) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(value.Target), StringComparer.Ordinal.GetHashCode(value.Path));
    }

    private sealed class RegistrationKeyComparer : IEqualityComparer<(string Kind, string Code)>
    {
        public bool Equals((string Kind, string Code) left, (string Kind, string Code) right) =>
            StringComparer.OrdinalIgnoreCase.Equals(left.Kind, right.Kind)
            && (left.Kind.StartsWith("channel-", StringComparison.OrdinalIgnoreCase)
                ? StringComparer.Ordinal.Equals(left.Code, right.Code)
                : StringComparer.OrdinalIgnoreCase.Equals(left.Code, right.Code));

        public int GetHashCode((string Kind, string Code) value) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(value.Kind),
                value.Kind.StartsWith("channel-", StringComparison.OrdinalIgnoreCase)
                    ? StringComparer.Ordinal.GetHashCode(value.Code)
                    : StringComparer.OrdinalIgnoreCase.GetHashCode(value.Code));
    }
}
