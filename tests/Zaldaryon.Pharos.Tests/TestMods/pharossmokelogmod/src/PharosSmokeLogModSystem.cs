using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace PharosSmokeLogMod;

public sealed class PharosSmokeLogModSystem : ModSystem
{
    public override void StartServerSide(ICoreServerAPI api)
    {
        api.Logger.Notification("Pharos smoke log capture marker.");
    }
}
