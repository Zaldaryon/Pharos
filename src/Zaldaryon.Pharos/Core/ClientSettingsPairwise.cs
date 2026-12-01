namespace Zaldaryon.Pharos.Core;

/// <summary>Supplies the finite setting factors used by <see cref="ClientSettingsPairwiseAttribute"/>.</summary>
public interface IClientSettingsSpace
{
    /// <summary>The distinct settings and values to cover pairwise.</summary>
    IReadOnlyList<ClientSettingsFactor> Factors { get; }
}

/// <summary>Common client settings spaces for pairwise theories.</summary>
public static class SettingsSpaces
{
    /// <summary>Graphics settings represented in the game's minimum, high, and maximum presets.</summary>
    public sealed class Graphics : IClientSettingsSpace
    {
        /// <inheritdoc />
        public IReadOnlyList<ClientSettingsFactor> Factors { get; } = Array.AsReadOnly<ClientSettingsFactor>([
            .. FromPresets(
                "viewDistance", "smoothShadows", "fxaa", "ssaoquality", "wavingStuff",
                "liquidFoamAndShinyEffect", "bloom", "godRays", "shadowMapQuality", "particleLevel",
                "maxDynamicLights", "ssaa", "lodBiasFar"),
            new("transparentRenderPass", false, true),
        ]);
    }

    /// <summary>GUI scale, font size, wireframe color preset, and HUD settings.</summary>
    public sealed class Interface : IClientSettingsSpace
    {
        /// <inheritdoc />
        public IReadOnlyList<ClientSettingsFactor> Factors { get; } = Array.AsReadOnly<ClientSettingsFactor>([
            new("guiScale", 0.5f, 1f, 4f),
            new("fontSize", 0.75f, 1f, 1.25f),
            new("guiColorsPreset", 1, 2, 3),
            new("showBlockInfoHud", false, true),
            new("showCoordinateHud", false, true),
        ]);
    }

    /// <summary>Low and high GUI scale and font size values.</summary>
    public sealed class Extremes : IClientSettingsSpace
    {
        /// <inheritdoc />
        public IReadOnlyList<ClientSettingsFactor> Factors { get; } = Array.AsReadOnly<ClientSettingsFactor>([
            new("guiScale", 0.5f, 4f),
            new("fontSize", 0.75f, 1.25f),
        ]);
    }

    private static IReadOnlyList<ClientSettingsFactor> FromPresets(params string[] keys)
    {
        ClientSettingsProfile[] presets = [
            ClientSettingsProfile.Preset("minimum"),
            ClientSettingsProfile.Preset("high"),
            ClientSettingsProfile.Preset("maximum"),
        ];

        return Array.AsReadOnly(keys
            .Select(key => new ClientSettingsFactor(key, [.. presets
                .Where(preset => preset.Values.ContainsKey(key))
                .Select(preset => preset.Values[key])
                .Distinct()]))
            .Where(factor => factor.Values.Count > 1)
            .ToArray());
    }
}

internal static class ClientSettingsPairwiseGenerator
{
    public static IReadOnlyList<ClientSettingsProfile> Generate(IClientSettingsSpace space)
    {
        ArgumentNullException.ThrowIfNull(space);
        IReadOnlyList<ClientSettingsFactor> suppliedFactors = space.Factors
            ?? throw new ArgumentException("A client settings space must provide factors.", nameof(space));
        if (suppliedFactors.Count == 0) throw new ArgumentException("A client settings space needs at least one factor.", nameof(space));

        ClientSettingsFactor[] factors = [.. suppliedFactors];
        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        foreach (ClientSettingsFactor? factor in factors)
        {
            if (factor == null) throw new ArgumentException("A client settings space cannot contain a null factor.", nameof(space));
            if (!keys.Add(factor.Key)) throw new ArgumentException($"The client settings space repeats the setting key '{factor.Key}'.", nameof(space));
        }

        List<int[]> rows = [];
        if (factors.Length == 1)
        {
            for (int value = 0; value < factors[0].Values.Count; value++)
            {
                int[] row = new int[1];
                row[0] = value;
                rows.Add(row);
            }
        }
        else
        {
            for (int firstValue = 0; firstValue < factors[0].Values.Count; firstValue++)
            {
                for (int secondValue = 0; secondValue < factors[1].Values.Count; secondValue++)
                {
                    int[] row = new int[factors.Length];
                    row[0] = firstValue;
                    row[1] = secondValue;
                    rows.Add(row);
                }
            }

            for (int factorIndex = 2; factorIndex < factors.Length; factorIndex++)
            {
                HashSet<Pair> covered = [];
                foreach (int[] row in rows)
                {
                    int bestValue = 0;
                    int bestScore = -1;
                    for (int candidateValue = 0; candidateValue < factors[factorIndex].Values.Count; candidateValue++)
                    {
                        int score = 0;
                        for (int previousFactor = 0; previousFactor < factorIndex; previousFactor++)
                        {
                            if (!covered.Contains(new Pair(previousFactor, row[previousFactor], candidateValue))) score++;
                        }
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestValue = candidateValue;
                        }
                    }

                    row[factorIndex] = bestValue;
                    for (int previousFactor = 0; previousFactor < factorIndex; previousFactor++)
                    {
                        covered.Add(new Pair(previousFactor, row[previousFactor], bestValue));
                    }
                }

                while (TryFindUncoveredPair(factors, factorIndex, covered, out int anchorFactor, out int anchorValue, out int newValue))
                {
                    int[] row = new int[factors.Length];
                    row[factorIndex] = newValue;
                    row[anchorFactor] = anchorValue;

                    for (int previousFactor = 0; previousFactor < factorIndex; previousFactor++)
                    {
                        if (previousFactor == anchorFactor) continue;

                        for (int candidateValue = 0; candidateValue < factors[previousFactor].Values.Count; candidateValue++)
                        {
                            if (!covered.Contains(new Pair(previousFactor, candidateValue, newValue)))
                            {
                                row[previousFactor] = candidateValue;
                                break;
                            }
                        }
                    }

                    rows.Add(row);
                    for (int previousFactor = 0; previousFactor < factorIndex; previousFactor++)
                    {
                        covered.Add(new Pair(previousFactor, row[previousFactor], newValue));
                    }
                }
            }
        }

        return Array.AsReadOnly(rows.Select((row, index) => ClientSettingsProfile.Of(
            $"{space.GetType().Name}-{index + 1:000}",
            [.. factors.Select((factor, factorIndex) => (factor.Key, factor.Values[row[factorIndex]]))])).ToArray());
    }

    private static bool TryFindUncoveredPair(
        IReadOnlyList<ClientSettingsFactor> factors,
        int factorIndex,
        HashSet<Pair> covered,
        out int anchorFactor,
        out int anchorValue,
        out int newValue)
    {
        for (int previousFactor = 0; previousFactor < factorIndex; previousFactor++)
        {
            for (int previousValue = 0; previousValue < factors[previousFactor].Values.Count; previousValue++)
            {
                for (int candidateValue = 0; candidateValue < factors[factorIndex].Values.Count; candidateValue++)
                {
                    if (covered.Contains(new Pair(previousFactor, previousValue, candidateValue))) continue;
                    anchorFactor = previousFactor;
                    anchorValue = previousValue;
                    newValue = candidateValue;
                    return true;
                }
            }
        }

        anchorFactor = anchorValue = newValue = 0;
        return false;
    }

    private readonly record struct Pair(int Factor, int Value, int OtherValue);
}

internal static class ClientSettingsSpaceFactory
{
    public static IClientSettingsSpace Create(Type spaceType)
    {
        ArgumentNullException.ThrowIfNull(spaceType);
        if (!spaceType.IsClass || spaceType.IsAbstract || !typeof(IClientSettingsSpace).IsAssignableFrom(spaceType))
        {
            throw new ArgumentException($"'{spaceType}' must be a concrete class implementing {nameof(IClientSettingsSpace)}.", nameof(spaceType));
        }

        if (spaceType.GetConstructor(Type.EmptyTypes) == null)
        {
            throw new ArgumentException($"'{spaceType}' must have a public parameterless constructor.", nameof(spaceType));
        }

        try
        {
            return (IClientSettingsSpace)Activator.CreateInstance(spaceType)!;
        }
        catch (System.Reflection.TargetInvocationException exception)
        {
            throw new ArgumentException($"Could not create the client settings space '{spaceType}'.", nameof(spaceType), exception.InnerException ?? exception);
        }
    }
}
