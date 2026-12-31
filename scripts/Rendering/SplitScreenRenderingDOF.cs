using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;
using static Etkramer.SplitScreen.Native.GameBuild;

namespace Etkramer.SplitScreen.Rendering;

// Fixes a bug with the DOF/bloom effects where P1's bloom is rendered over P2's screen
[Script]
public sealed unsafe class SplitScreenRenderingDOF : Script
{
    private static readonly IntPtr RockGaussianBlurOffset = GameBuild.Offset(
        epic: 0x5A1DE0,
        steam: 0x59FFA0
    );
    public static readonly IntPtr RockDOFBlurOffset = GameBuild.Offset(
        epic: 0x5A2DE0,
        steam: 0x5A0FA0
    );

    private static readonly IntPtr RockOnBloomGatherPassOffset = GameBuild.Offset(
        epic: 0x110990,
        steam: 0x1111D0
    );
    private static readonly IntPtr RockGaussianBlurStepOffset = GameBuild.Offset(
        epic: 0x5A19E0,
        steam: 0x59FBA0
    );
    private static readonly IntPtr RockDOFBlurStepOffset = GameBuild.Offset(
        epic: 0x5A1EF0,
        steam: 0x5A00B0
    );

    // The first of the 8 versions of FRockOnSceneProxy::Render, which is a template
    private static readonly IntPtr RockOnRenderOffset = GameBuild.Offset(
        epic: 0x6E91E0,
        steam: 0x6E7D10
    );

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void RockDOFBlurDelegate(
        IntPtr view,
        int clearBuffer,
        int dofActive,
        int motionBlurActive,
        float viewSizeX,
        uint downsampledX,
        uint downsampledY,
        uint downsampledSizeX,
        uint downsampledSizeY,
        float kernelRadius,
        float kernelScale,
        int filterColorIndex,
        Vector2 sampleMaskMin,
        Vector2 sampleMaskMax
    );

    private static RockDOFBlurDelegate? s_dofBlurOriginal;

    public override void Main()
    {
        PatchBloomForSplitScreen();

        s_dofBlurOriginal = DetourUtil.NewDetour<RockDOFBlurDelegate>(
            RockDOFBlurOffset,
            DOFBlurDetour
        );

        base.Main();
    }

    /// <summary>
    /// Makes bloom work for views that don't start at the top left of the screen. The view is
    /// downsampled into the top left of a half-size buffer, then of the quarter-size bloom buffer,
    /// and blurred there. The game applies the view's position in several steps that shouldn't.
    /// </summary>
    private static void PatchBloomForSplitScreen()
    {
        // First downsample: fill the rest of the half-size buffer too
        PatchCall(
            RockOnBloomGatherPassOffset + 0x5BA,
            (nint)(delegate* unmanaged[Cdecl]<Quad, void>)&DrawWithRepeatedEdge
        );

        // First downsample: read from the view's position, not half of it (sar reg, 1 -> nop)
        Patch(RockOnBloomGatherPassOffset + 0x561, 0x90, 0x90);
        Patch(RockOnBloomGatherPassOffset + 0x58C, 0x90, 0x90);

        // Second downsample: read from 0,0 (sar reg, 1 -> xor reg, reg)
        Patch(RockOnBloomGatherPassOffset + 0xA39, 0x31, 0xC9);
        Patch(RockOnBloomGatherPassOffset + 0xA3B, 0x31, 0xC0);

        // Blur viewports: don't grow by the view's position, which stretches the image
        // (mov eax, [view position] -> xor eax, eax)
        Patch(RockGaussianBlurStepOffset + 0x5D, 0x31, 0xC0, 0x90);
        Patch(RockGaussianBlurStepOffset + 0x8A, 0x31, 0xC0, 0x90);
        Patch(RockDOFBlurStepOffset + 0x76, 0x31, 0xC0, 0x90);
        Patch(RockDOFBlurStepOffset + 0xAA, 0x31, 0xC0, 0x90);

        // Bloom blur: always clear the buffer and copy all of it, not only the view's area (jz/jbe ->
        // nop). Otherwise the glow of a larger view drawn before leaks in at the edge
        Patch(RockGaussianBlurStepOffset + 0x2D1, 0x90, 0x90);
        Patch(RockGaussianBlurStepOffset + 0x3A0, 0x90, 0x90);
        Patch(RockGaussianBlurStepOffset + 0x3B6, 0x90, 0x90);

        // Bloom blur: copy the result from 0,0 (mov reg, [position] -> xor reg, reg)
        Patch(RockGaussianBlurOffset + 0xBA, 0x31, 0xC0, 0x90, 0x90);
        Patch(RockGaussianBlurOffset + 0xBF, 0x31, 0xC9, 0x90, 0x90);

        // Final draw: don't read past the view's right and bottom edge (add reg, 2 -> nop)
        for (var i = 0; i < 8; i++)
        {
            // The versions are alternately 0x1060 and 0x1040 bytes long
            var render = RockOnRenderOffset + (i * 0x1050) + (i % 2 * 0x10);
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

    private static void DOFBlurDetour(
        IntPtr view,
        int clearBuffer,
        int dofActive,
        int motionBlurActive,
        float viewSizeX,
        uint downsampledX,
        uint downsampledY,
        uint downsampledSizeX,
        uint downsampledSizeY,
        float kernelRadius,
        float kernelScale,
        int filterColorIndex,
        Vector2 sampleMaskMin,
        Vector2 sampleMaskMax
    )
    {
        if (motionBlurActive != 0)
        {
            SplitScreenMotionBlur.SmearToOrigin(view);
        }

        s_dofBlurOriginal!.Invoke(
            view,
            clearBuffer,
            dofActive,
            motionBlurActive,
            viewSizeX,
            0,
            0,
            downsampledSizeX,
            downsampledSizeY,
            kernelRadius,
            kernelScale,
            filterColorIndex,
            sampleMaskMin,
            sampleMaskMax
        );
    }
}
