using Zaldaryon.Pharos.Inspection;

namespace Zaldaryon.Pharos.Assertions;

public static partial class PharosAssert
{
    /// <summary>Fails if a model resolved any of its textures to the engine's unknown texture.</summary>
    public static void NoMissingTextures(ShapeReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.MissingTextures.Count > 0 || report.MissingTextureDiagnostics.Count > 0)
            throw new PharosAssertException($"Missing textures in {report.Domain}: " +
                string.Join("; ", report.MissingTextures.Take(25).Select(model => $"{model.Collectible} [{model.Role}] {model.Shape}").Concat(report.MissingTextureDiagnostics.Take(25))));
    }

    /// <summary>Fails if a named model could not be loaded or tessellated by the engine.</summary>
    public static void NoMissingShapes(ShapeReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.MissingShapes.Count > 0)
            throw new PharosAssertException($"Missing or failed shapes in {report.Domain}: " +
                string.Join("; ", report.MissingShapes.Take(25).Select(model => $"{model.Collectible} [{model.Role}] {model.Shape}: {model.Error}")));
    }
}
