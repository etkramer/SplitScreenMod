using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;
using static Etkramer.SplitScreen.Native.GameBuild;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Gives every view its own motion blur. All views share one velocity buffer, but the camera and
/// smear passes ignore the view's position in it, and the blur always reads from the top left.
/// Here, the camera pass writes to the view's own area, and the smear pass moves the result to the
/// top left right before the view is blurred.
/// </summary>
[Script]
public sealed unsafe class SplitScreenMotionBlur : Script
{
    private static readonly nint s_cameraPass = GameBuild.Offset(epic: 0x5EA7B0, steam: 0x5E9390);
    private static readonly nint s_smearPass = GameBuild.Offset(epic: 0x5EAA20, steam: 0x5E9600);
    private static readonly nint s_drawQuad = GameBuild.Offset(epic: 0x591C60, steam: 0x590540);
    private static readonly nint s_begin = GameBuild.Offset(epic: 0x5B7060, steam: 0x5B5600);
    private static readonly nint s_finish = GameBuild.Offset(epic: 0x5B7110, steam: 0x5B56B0);
    private static readonly nint s_targets = GameBuild.Offset(epic: 0x127AF58, steam: 0x1290338);
    private static readonly nint s_rhi = GameBuild.Offset(epic: 0x1236618, steam: 0x124B9F8);

    // In FSceneRenderer::RenderVelocities: the smear pass call, and the clear after a camera cut
    private static readonly nint s_smearCall = GameBuild.Offset(epic: 0x5F65E5, steam: 0x5F4C65);
    private static readonly nint s_cameraCut = GameBuild.Offset(epic: 0x5F6082, steam: 0x5F4702);

    /// <summary>The parameters of DrawDenormalizedQuad.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Quad
    {
        public Vector2 Position;
        public Vector2 Size;
        public Vector2 UV;
        public Vector2 SizeUV;
        public uint TargetSizeX;
        public uint TargetSizeY;
        public uint TextureSizeX;
        public uint TextureSizeY;
        public float Z;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ViewPass(IntPtr view);

    private static ViewPass? s_cameraPassOriginal;
    private static Vector2 s_viewPosition;

    public override void Main()
    {
        s_cameraPassOriginal = DetourUtil.NewDetour<ViewPass>(s_cameraPass, CameraPassDetour);

        // SetViewport does this instead (push 0; push 0; call -> add esp, 16)
        Patch(s_cameraPass + 0xC4, 0x83, 0xC4, 0x10, 0x90, 0x90, 0x90);
        Patch(s_smearPass + 0xC2, 0x83, 0xC4, 0x10, 0x90, 0x90, 0x90);

        var drawQuad = (nint)(delegate* unmanaged[Cdecl]<Quad, void>)&DrawQuad;
        PatchCall(s_cameraPass + 0x20B, drawQuad);
        PatchCall(s_smearPass + 0x209, drawQuad);

        // Too early for the smear pass, SmearToOrigin runs it instead
        Patch(s_smearCall, 0x90, 0x90, 0x90, 0x90, 0x90);

        // Run the camera pass, which clears only the view's own area after a cut
        // (push esi; call s_cameraPass; pop ecx; jmp past the clear)
        Patch(s_cameraCut, 0x56);
        PatchCall(s_cameraCut + 1, MemUtil.GetIntPointer(s_cameraPass));
        Patch(s_cameraCut + 6, 0x59, 0xE9, 0xF5, 0x00, 0x00, 0x00);

        base.Main();
    }

    /// <summary>
    /// Smears a view's velocities and leaves them at the top left of the buffer. That overwrites
    /// the views before it, so it must run right before the view is blurred.
    /// </summary>
    public static void SmearToOrigin(IntPtr view)
    {
        var targets = MemUtil.GetIntPointer(s_targets);
        ((delegate* unmanaged[Thiscall]<nint, void>)MemUtil.GetPointer(s_begin))(targets);
        SetViewport(view, atOrigin: true);
        ((delegate* unmanaged[Cdecl]<nint, void>)MemUtil.GetPointer(s_smearPass))(view);
        ((delegate* unmanaged[Thiscall]<nint, void>)MemUtil.GetPointer(s_finish))(targets);
    }

    private static void CameraPassDetour(IntPtr view)
    {
        SetViewport(view, atOrigin: false);
        s_cameraPassOriginal!(view);
    }

    private static void SetViewport(IntPtr view, bool atOrigin)
    {
        var downsampleFactor = *MemUtil.GetPointer<uint>(s_targets + 0x48);
        var rect = (uint*)(view + 0x40);
        s_viewPosition = new(rect[0] / downsampleFactor, rect[1] / downsampleFactor);

        var min = atOrigin ? Vector2.Zero : s_viewPosition;
        var max = min + new Vector2(rect[2] / downsampleFactor, rect[3] / downsampleFactor);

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

    /// <summary>Reads from the view's position and fills the viewport, as in single-player.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DrawQuad(Quad quad)
    {
        quad.UV = s_viewPosition;
        quad.TargetSizeX = (uint)quad.Size.X;
        quad.TargetSizeY = (uint)quad.Size.Y;
        ((delegate* unmanaged[Cdecl]<Quad, void>)MemUtil.GetPointer(s_drawQuad))(quad);
    }

    private static void PatchCall(nint offset, nint target)
    {
        var relative = (int)(target - (MemUtil.GetIntPointer(offset) + 5));
        Patch(offset, [0xE8, .. BitConverter.GetBytes(relative)]);
    }
}
