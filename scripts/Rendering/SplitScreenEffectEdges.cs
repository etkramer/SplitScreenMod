using System.Numerics;
using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Makes full-screen effects cover their whole view. They miss part of its first row and column, so
/// the pause effect left a faint colored line between the players' screens.
/// </summary>
/// <remarks>
/// FTileRenderer::DrawTile draws these effects as one large triangle. Its left and top edges lie
/// exactly on the edges of the view, while the others are far outside. Moving it up and left is
/// therefore enough, and the part outside the view is cut off.
/// </remarks>
[Script]
public sealed class SplitScreenEffectEdges : Script
{
    /// <summary>
    /// How far to move the triangle, where the view is 2 wide and high. This is about a pixel for a
    /// view 450 pixels high; much less only weakens the line.
    /// </summary>
    const float Shift = 0.0025f;

    /// <summary>
    /// Replaces the matrix that positions the triangle, which is always the identity matrix.
    /// </summary>
    public override unsafe void Main()
    {
        // The operand of "push offset FMatrix::Identity"
        var operand = MemUtil.GetPointer<IntPtr>(GameBuild.Offset(epic: 0x201F8A, steam: 0x201BFA));
        if (PInvoke.VirtualProtect((IntPtr)operand, (nuint)sizeof(IntPtr), 0x40, out _))
        {
            // Never freed, since the game reads it whenever it draws an effect
            var matrix = (Matrix4x4*)NativeMemory.Alloc((nuint)sizeof(Matrix4x4));
            *matrix = Matrix4x4.CreateTranslation(-Shift, Shift, 0f);
            *operand = (IntPtr)matrix;
        }
    }
}
