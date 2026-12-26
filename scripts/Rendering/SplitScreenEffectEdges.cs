using System.Numerics;
using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Fixes full-screen effects like the pause menu's not fully covering the first row and column of
/// each view, which left a faint colored line between the players' screens.
/// </summary>
[Script]
public sealed class SplitScreenEffectEdges : Script
{
    public override unsafe void Main()
    {
        // The address of FMatrix::Identity in FTileRenderer::DrawTile's call to PrepareShaders
        var operand = MemUtil.GetPointer<IntPtr>(GameBuild.Offset(epic: 0x201F8A, steam: 0x201BFA));
        if (PInvoke.VirtualProtect((IntPtr)operand, 4, 0x40, out _))
        {
            // Never freed: the game reads it for every effect it draws
            var matrix = (Matrix4x4*)NativeMemory.Alloc((nuint)sizeof(Matrix4x4));
            *matrix = Matrix4x4.CreateTranslation(-0.005f, 0.005f, 0f);
            *operand = (IntPtr)matrix;
        }

        base.Main();
    }
}
