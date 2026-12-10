using System.Reflection;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;
using Zaldaryon.Pharos.Scenarios;
using Zaldaryon.Pharos.Variants;

namespace Zaldaryon.Pharos.XUnit.V3;

/// <summary>
/// Runs an xUnit v3 scenario theory once per feature variant, optionally repeated and interleaved,
/// on a shared pooled host with rollback between rows.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class VariantsAttribute : DataAttribute, IVariantAttribute
{
    /// <summary>Creates one row for each inline variant name.</summary>
    public VariantsAttribute(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        InlineNames = Array.AsReadOnly((string[])names.Clone());
    }

    /// <summary>Creates rows from a <see cref="VariantSet"/> type.</summary>
    public VariantsAttribute(Type variantSetType)
    {
        VariantSetType = variantSetType ?? throw new ArgumentNullException(nameof(variantSetType));
        InlineNames = [];
    }

    /// <inheritdoc />
    public Type? VariantSetType { get; }

    /// <inheritdoc />
    public IReadOnlyList<string> InlineNames { get; }

    /// <summary>How many times each variant runs; at least 1.</summary>
    public int Repeat { get; set; } = 1;

    /// <summary>Whether repeated rows interleave variants in balanced pairs (default: true).</summary>
    public bool Interleave { get; set; } = true;

    /// <inheritdoc />
    public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(MethodInfo testMethod, DisposalTracker disposalTracker)
    {
        IReadOnlyList<ScenarioMatrixRow> rows = ScenarioMatrixRows.Variants(testMethod, this);
        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        List<ITheoryDataRow> result = new(rows.Count);
        foreach (ScenarioMatrixRow row in rows)
        {
            string name = (string)row.Arguments[0]!;
            int ordinal = seen.TryGetValue(name, out int count) ? count + 1 : 1;
            seen[name] = ordinal;
            TheoryDataRow theoryRow = new(name);
            if (Repeat > 1)
            {
                theoryRow.TestDisplayName = $"{testMethod.Name}(variant: \"{name}\") [{ordinal}/{Repeat}]";
            }

            result.Add(theoryRow);
        }

        return new ValueTask<IReadOnlyCollection<ITheoryDataRow>>(result);
    }

    /// <inheritdoc />
    public override bool SupportsDiscoveryEnumeration() => true;
}
