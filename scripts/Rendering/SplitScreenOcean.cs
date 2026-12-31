using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Stops the ocean's waves from disappearing for one player when another player can't see the water.
/// The game skips the waves if the water was hidden the last time it was drawn, but it only
/// remembers one result, which the next player's view then uses.
/// </summary>
/// <remarks>
/// With this, the waves are always drawn, as the game does when it has no result yet. Anything in
/// front of the water still covers them. This also applies to solo play, where it looks the same and
/// only costs a single draw call while the water is hidden.
/// </remarks>
[Script]
public sealed class SplitScreenOcean : Script
{
    public override void Main()
    {
        // FRockOceanSceneProxy::DrawDynamicElements: don't read the result (mov ecx, [RHI] -> jmp)
        var drawOcean = GameBuild.Offset(epic: 0x1B8280, steam: 0x1B8FE0);
        GameBuild.Patch(drawOcean + 0x48C, 0xEB, 0x36);
    }
}
