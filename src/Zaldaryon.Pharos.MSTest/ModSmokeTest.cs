using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.MSTest;

/// <summary>
/// A ready-made smoke test for a mod: boots a server and an engine-mode client with the mods,
/// joins, runs the commands, walks and looks around, and fails on a crash, a disconnect, a
/// timeout, a failed command or an error logged on either side. Mark the class that inherits it
/// <c>[TestClass]</c>.
/// </summary>
public abstract class ModSmokeTest : ModSmokeTestBase
{
    /// <summary>
    /// The smoke test: commands, then a walk, a turn, a jump and a look up and down, checking
    /// after each step that the client is still in the world and the server still running.
    /// </summary>
    [ClientServerScenario(TimeoutMs = SmokeTimeoutMs)]
    [Live]
    public new Task ModBootsJoinsAndPlays() => base.ModBootsJoinsAndPlays();
}
