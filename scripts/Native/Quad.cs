using System.Numerics;
using System.Runtime.InteropServices;

namespace Etkramer.SplitScreen.Native;

/// <summary>
/// The parameters of DrawDenormalizedQuad, which most post-process effects draw with. Positions and
/// UVs are in pixels.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct Quad
{
    private static readonly nint s_draw = GameBuild.Offset(epic: 0x591C60, steam: 0x590540);

    public Vector2 Position;
    public Vector2 Size;
    public Vector2 UV;
    public Vector2 SizeUV;
    public uint TargetSizeX;
    public uint TargetSizeY;
    public uint TextureSizeX;
    public uint TextureSizeY;
    public float Z;

    public readonly void Draw() =>
        ((delegate* unmanaged[Cdecl]<Quad, void>)MemUtil.GetPointer(s_draw))(this);
}
