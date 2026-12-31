using System.Numerics;

namespace Etkramer.SplitScreen.Native;

/// <summary>The part of the render target that the game's renderer draws into.</summary>
public static unsafe class Viewport
{
    private static readonly nint s_rhi = GameBuild.Offset(epic: 0x1236618, steam: 0x124B9F8);

    /// <summary>
    /// Changes the area. The game resets it whenever it switches to another render target.
    /// </summary>
    public static void Set(Vector2 min, Vector2 max)
    {
        var rhi = *MemUtil.GetPointer<nint>(s_rhi);
        var set = *(delegate* unmanaged[Thiscall]<
            nint,
            uint,
            uint,
            float,
            uint,
            uint,
            float,
            void>*)(*(nint*)rhi + 0x138);
        set(rhi, (uint)min.X, (uint)min.Y, 0, (uint)max.X, (uint)max.Y, 1);
    }
}
