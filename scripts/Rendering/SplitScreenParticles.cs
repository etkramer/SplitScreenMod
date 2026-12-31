using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;
using static Etkramer.SplitScreen.Native.GameBuild;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Shows low-resolution particles to every player, such as the PhysX smoke of smoke pellets. The
/// game draws them into a small buffer first and then draws that over the view, but it adds the
/// view's position twice. The particles of all players but the first ended up off-screen.
/// </summary>
/// <remarks>
/// The game keeps every view at the top left of the small buffers. The shaders look up the scene's
/// depth at the view's real position though, so each view gets its own area here instead.
/// </remarks>
[Script]
public sealed unsafe class SplitScreenParticles : Script
{
    // Shrinks the scene to the size of the small buffer, for the particles to read its depth
    private static readonly nint s_shrinkScene = GameBuild.Offset(epic: 0x5EA3A0, steam: 0x5E8F80);

    // FTranslucentPrimSet::Draw
    private static readonly nint s_draw = GameBuild.Offset(epic: 0x5F3B70, steam: 0x5F21F0);

    private static Vector2 s_viewPosition;

    public override void Main()
    {
        var setViewport = (nint)
            (delegate* unmanaged[Stdcall]<uint*, float, uint, uint, float, void>)&SetViewport;

        // Pass the view instead of 0,0 (push 0; push 0; call -> push view; call)
        Patch(s_shrinkScene + 0x95, 0x53);
        PatchCall(s_shrinkScene + 0x96, setViewport);
        Patch(s_draw + 0x3B5, 0x57);
        PatchCall(s_draw + 0x3B6, setViewport);
        Patch(s_draw + 0x3BB, 0x90, 0x90);

        PatchCall(s_draw + 0x1026, (nint)(delegate* unmanaged[Cdecl]<Quad, void>)&DrawOverView);

        base.Main();
    }

    /// <summary>Moves the viewport in a small buffer from the top left to the view's area.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SetViewport(uint* view, float minZ, uint sizeX, uint sizeY, float maxZ)
    {
        // The view's position and size on screen
        var rect = view + 0x10;
        var downsampleFactor = rect[2] / sizeX;
        s_viewPosition = new(rect[0] / downsampleFactor, rect[1] / downsampleFactor);

        Viewport.Set(s_viewPosition, s_viewPosition + new Vector2(sizeX, sizeY));
    }

    /// <summary>Draws the view's area of the small buffer over the whole view.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DrawOverView(Quad quad)
    {
        quad.Position = Vector2.Zero;
        quad.UV = s_viewPosition;
        quad.Draw();
    }
}
