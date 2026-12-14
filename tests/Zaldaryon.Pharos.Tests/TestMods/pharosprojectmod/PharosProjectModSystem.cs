using Vintagestory.API.Common;

namespace PharosProjectMod;

public sealed class PharosProjectModSystem : ModSystem
{
    public static int CoverageProbe(int value)
    {
        if (value < 0) return -value;
        return value + 1;
    }
}
