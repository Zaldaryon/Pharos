using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Assertions;

public static partial class PharosAssert
{
    /// <summary>Fails when generated records in a group violate the definitions' minimum distance.</summary>
    public static void MinDistanceRespected(EmbeddedServerHost host, string group, WorldgenArea region)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(group);
        var records = host.Structures.Generated(region).Where(r => r.Group == group).ToArray();
        var minimums = records.Select(r => host.Structures.MinimumDistance(group, r.Code)).ToArray();
        for (int i = 0; i < records.Length; i++)
            for (int j = i + 1; j < records.Length; j++)
            {
                int min = Math.Max(minimums[i], minimums[j]);
                var first = records[i].Bounds.Center;
                var second = records[j].Bounds.Center;
                double dx = (double)first.X - second.X, dy = (double)first.Y - second.Y, dz = (double)first.Z - second.Z;
                if (dx * dx + dy * dy + dz * dz < (double)min * min)
                    throw new PharosAssertException($"Structures '{records[i].NativeCode}' and '{records[j].NativeCode}' in group '{group}' are closer than {min} blocks: {first}, {second}.");
            }
    }

    /// <summary>Fails if a domain's native loot definitions reference a missing item or block.</summary>
    public static void LootResolves(EmbeddedServerHost host, string domain)
    {
        ArgumentNullException.ThrowIfNull(host);
        var missing = host.Structures.Loot.Unresolved(domain);
        if (missing.Count != 0) throw new PharosAssertException($"Unresolved loot in {domain}: " + string.Join("; ", missing.Select(m => $"{m.Source} -> {m.Class} {m.Code}")));
    }
}
