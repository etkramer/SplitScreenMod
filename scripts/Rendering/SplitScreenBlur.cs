using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;
using static Etkramer.SplitScreen.Native.GameBuild;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Gives every view its own bloom and depth of field. The game shrinks and blurs one view at a time
/// at the top left of its small buffers, but several steps get the view's position on screen wrong.
/// Without this, the first player's bloom covers the other screens.
/// </summary>
/// <remarks>
/// The depth of field blur also draws the motion blur, see <see cref="SplitScreenMotionBlur"/>.
/// </remarks>
[Script]
public sealed unsafe class SplitScreenBlur : Script
{
    // RockOnBloomGatherPass, which shrinks the view
    private static readonly nint s_gatherPass = GameBuild.Offset(epic: 0x110990, steam: 0x1111D0);

    // RockGaussianBlurFilterBuffer for bloom, and the step it repeats
    private static readonly nint s_bloomBlur = GameBuild.Offset(epic: 0x5A1DE0, steam: 0x59FFA0);
    private static readonly nint s_bloomStep = GameBuild.Offset(epic: 0x5A19E0, steam: 0x59FBA0);

    // RockDOFBlurFilterBuffer for depth of field and motion blur, and the step it repeats
    private static readonly nint s_dofBlur = GameBuild.Offset(epic: 0x5A2DE0, steam: 0x5A0FA0);
    private static readonly nint s_dofStep = GameBuild.Offset(epic: 0x5A1EF0, steam: 0x5A00B0);

    // The first of the 8 versions of FRockOnSceneProxy::Render, which is a template
    private static readonly nint s_render = GameBuild.Offset(epic: 0x6E91E0, steam: 0x6E7D10);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DofBlur(DofBlurArguments arguments);

    private static DofBlur? s_dofBlurOriginal;

    public override void Main()
    {
        PatchGatherPass();
        PatchBlurs();
        PatchFinalDraw();

        s_dofBlurOriginal = DetourUtil.NewDetour<DofBlur>(s_dofBlur, DofBlurDetour);
    }

    /// <summary>
    /// Shrinks the view from its own position into the top left of a half-size buffer, and from
    /// there into the quarter-size bloom buffer.
    /// </summary>
    private static void PatchGatherPass()
    {
        // First shrink: fill the rest of the half-size buffer too
        PatchCall(
            s_gatherPass + 0x5BA,
            (nint)(delegate* unmanaged[Cdecl]<Quad, void>)&DrawWithRepeatedEdge
        );

        // First shrink: read from the view's position, not half of it (sar reg, 1 -> nop)
        Patch(s_gatherPass + 0x561, 0x90, 0x90);
        Patch(s_gatherPass + 0x58C, 0x90, 0x90);

        // Second shrink: read from 0,0 (sar reg, 1 -> xor reg, reg)
        Patch(s_gatherPass + 0xA39, 0x31, 0xC9);
        Patch(s_gatherPass + 0xA3B, 0x31, 0xC0);
    }

    /// <summary>Keeps the blurs at the top left, and other views out of the bloom.</summary>
    private static void PatchBlurs()
    {
        // Viewports: don't grow by the view's position, which stretches the image
        // (mov eax, [view position] -> xor eax, eax)
        Patch(s_bloomStep + 0x5D, 0x31, 0xC0, 0x90);
        Patch(s_bloomStep + 0x8A, 0x31, 0xC0, 0x90);
        Patch(s_dofStep + 0x76, 0x31, 0xC0, 0x90);
        Patch(s_dofStep + 0xAA, 0x31, 0xC0, 0x90);

        // Bloom: always clear the buffer and copy all of it, not only the view's area (jz/jbe ->
        // nop). Otherwise the glow of a larger view drawn before leaks in at the edge
        Patch(s_bloomStep + 0x2D1, 0x90, 0x90);
        Patch(s_bloomStep + 0x3A0, 0x90, 0x90);
        Patch(s_bloomStep + 0x3B6, 0x90, 0x90);

        // Bloom: copy the result from 0,0 (mov reg, [position] -> xor reg, reg)
        Patch(s_bloomBlur + 0xBA, 0x31, 0xC0, 0x90, 0x90);
        Patch(s_bloomBlur + 0xBF, 0x31, 0xC9, 0x90, 0x90);
    }

    /// <summary>Stops the final draw from reading past the view's right and bottom edge.</summary>
    private static void PatchFinalDraw()
    {
        for (var i = 0; i < 8; i++)
        {
            // The versions are alternately 0x1060 and 0x1040 bytes long
            var render = s_render + (i * 0x1050) + (i % 2 * 0x10);

            // add reg, 2 -> nop
            Patch(render + 0x160, 0x90, 0x90, 0x90);
            Patch(render + 0x1CA, 0x90, 0x90, 0x90);
        }
    }

    /// <summary>
    /// Draws a view and repeats its last column and row up to the end of the buffer. The blurs read
    /// past the edge, where a view that fills the buffer gets its last pixel again.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DrawWithRepeatedEdge(Quad view)
    {
        view.Draw();

        var rest = new Vector2(view.TargetSizeX, view.TargetSizeY) - view.Size;
        var lastPixel = view.UV + view.SizeUV - (view.SizeUV / view.Size / 2);

        var right = view with
        {
            Position = new(view.Size.X, 0),
            Size = new(rest.X, view.Size.Y),
            UV = new(lastPixel.X, view.UV.Y),
            SizeUV = new(0, view.SizeUV.Y),
        };
        var bottom = view with
        {
            Position = new(0, view.Size.Y),
            Size = new(view.Size.X, rest.Y),
            UV = new(view.UV.X, lastPixel.Y),
            SizeUV = new(view.SizeUV.X, 0),
        };
        var corner = view with
        {
            Position = view.Size,
            Size = rest,
            UV = lastPixel,
            SizeUV = Vector2.Zero,
        };
        right.Draw();
        bottom.Draw();
        corner.Draw();
    }

    /// <summary>Blurs the view at the top left of the buffer, where the shrunken view is.</summary>
    private static void DofBlurDetour(DofBlurArguments arguments)
    {
        if (arguments.MotionBlurActive != 0)
        {
            SplitScreenMotionBlur.SmearToOrigin(arguments.View);
        }

        arguments.DownsampledX = 0;
        arguments.DownsampledY = 0;
        s_dofBlurOriginal!(arguments);
    }

    /// <summary>
    /// The parameters of RockDOFBlurFilterBuffer. All of them are on the stack, so a struct passed
    /// by value matches them.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DofBlurArguments
    {
        public SceneView* View;
        public int ClearBuffer;
        public int DofActive;
        public int MotionBlurActive;
        public float ViewSizeX;
        public uint DownsampledX;
        public uint DownsampledY;
        public uint DownsampledSizeX;
        public uint DownsampledSizeY;
        public float KernelRadius;
        public float KernelScale;
        public int FilterColorIndex;
        public Vector2 SampleMaskMin;
        public Vector2 SampleMaskMax;
    }
}
