using System.Numerics;
using System.Runtime.InteropServices;
using BmSDK;
using BmSDK.BmGame;
using Etkramer.SplitScreen.Native;
using Process = System.Diagnostics.Process;

namespace Etkramer.SplitScreen.Rendering;

// Fixes a bug with the DOF/bloom effects where P1's bloom is rendered over P2's screen
[Script]
public sealed class SplitScreenRenderingDOF : Script
{
    public static readonly IntPtr RockGaussianBlurOffset = GameBuild.Offset(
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

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void RockGaussianBlurDelegate(
        IntPtr view,
        uint downsampledX,
        uint downsampledY,
        uint downsampledSizeX,
        uint downsampledSizeY,
        float kernelRadius,
        float kernelScale,
        int filterColorIndex,
        Vector2 sampleMaskMin,
        Vector2 sampleMaskMax,
        float bloomThreshold,
        float bloomScale,
        GameObject.FLinearColor bloomTint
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

    private static RockGaussianBlurDelegate? _gaussianBlurOriginal;
    private static RockDOFBlurDelegate? _dofBlurOriginal;

    public override void Main()
    {
        PatchRockOnBloomGatherPass();

        _gaussianBlurOriginal = DetourUtil.NewDetour<RockGaussianBlurDelegate>(
            RockGaussianBlurOffset,
            GaussianBlurDetour
        );

        _dofBlurOriginal = DetourUtil.NewDetour<RockDOFBlurDelegate>(
            RockDOFBlurOffset,
            DOFBlurDetour
        );

        base.Main();
    }

    /// <summary>
    /// Makes the bloom gather pass work for views that don't start at the top left of the screen.
    /// It downsamples the view into the top left of a shared half-size buffer, then that into the
    /// quarter-size bloom buffer, but reads both from half the view's position.
    /// </summary>
    private static unsafe void PatchRockOnBloomGatherPass()
    {
        const int patchedSize = 0xA3D;
        var gatherPass =
            Process.GetCurrentProcess().MainModule!.BaseAddress + RockOnBloomGatherPassOffset;

        if (!PInvoke.VirtualProtect(gatherPass, patchedSize, 0x40, out var oldProtect))
        {
            Debug.LogWarning("RockOn bloom gather patch: VirtualProtect failed");
            return;
        }

        // Always clear the half-size buffer (jz -> nop)
        Write(0x261, 0x90, 0x90);

        // First downsample: read from the view's position, not half of it (sar reg, 1 -> nop)
        Write(0x561, 0x90, 0x90);
        Write(0x58C, 0x90, 0x90);

        // Second downsample: read from 0,0 (sar reg, 1 -> xor reg, reg)
        Write(0xA39, 0x31, 0xC9);
        Write(0xA3B, 0x31, 0xC0);

        PInvoke.VirtualProtect(gatherPass, patchedSize, oldProtect, out _);

        void Write(int offset, byte first, byte second)
        {
            var address = (byte*)(gatherPass + offset);
            address[0] = first;
            address[1] = second;
        }
    }

    private static void GaussianBlurDetour(
        IntPtr view,
        uint downsampledX,
        uint downsampledY,
        uint downsampledSizeX,
        uint downsampledSizeY,
        float kernelRadius,
        float kernelScale,
        int filterColorIndex,
        Vector2 sampleMaskMin,
        Vector2 sampleMaskMax,
        float bloomThreshold,
        float bloomScale,
        GameObject.FLinearColor bloomTint
    )
    {
        _gaussianBlurOriginal!.Invoke(
            view,
            0,
            0,
            downsampledSizeX,
            downsampledSizeY,
            kernelRadius,
            kernelScale,
            filterColorIndex,
            sampleMaskMin,
            sampleMaskMax,
            bloomThreshold,
            bloomScale,
            bloomTint
        );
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
        _dofBlurOriginal!.Invoke(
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

    public override void OnTick()
    {
        // DOF produces split-screen artifacts. Volume overrides kill
        // the baseline pipeline; per-camera RDOFManager overrides suppress the
        // zoom/gadget DOF paths which bypass volume settings.
        var engine = Game.GetEngine();
        if (engine.GamePlayers.Count >= 2)
        {
            var worldInfo = Game.GetWorldInfo();
            for (
                var v = worldInfo.HighestPriorityPostProcessVolume;
                v != null;
                v = v.NextLowerPriorityVolume
            )
            {
                var settings = v.Settings;

                settings.bOverride_EnableDOF = true;
                settings.bEnableDOF = false;
                settings.bOverride_bEnableHighQualityDOF = true;
                settings.bEnableHighQualityDOF = false;
                settings.bOverride_DOF_MaxNearBlurAmount = true;
                settings.DOF_MaxNearBlurAmount = 0f;
                settings.bOverride_DOF_MaxFarBlurAmount = true;
                settings.DOF_MaxFarBlurAmount = 0f;
                settings.bOverride_DOF_MinBlurAmount = true;
                settings.DOF_MinBlurAmount = 0f;
                settings.bOverride_DOF_BlurKernelSize = true;
                settings.DOF_BlurKernelSize = 0f;

                v.Settings = settings;
            }

            foreach (var player in engine.GamePlayers)
            {
                var camera = (player.Actor as RPlayerController)?.PlayerCamera as R3rdPersonCamera;
                var dofManager = camera?.DOFManager;
                if (dofManager == null)
                {
                    continue;
                }

                dofManager.ResetBlurs();
                dofManager.Dof = DisableDof(dofManager.Dof);
                dofManager.OldDof = DisableDof(dofManager.OldDof);
                dofManager.ChangedDof = false;

                // Resonator patches PP directly,
                // bypassing the volume + DOFManager paths. Zero its DOF fields.
                camera!.ResonatorScreenScene_DOFNear = 0f;
                camera.ResonatorScreenScene_DOFFar = 0f;
                camera.ResonatorScreenScene_DOFFalloff = 0f;
                camera.ResonatorScreenScene_DOFRadius = 0f;
                camera.ResonatorScreenScene_DOFDistance = 0f;
            }
        }

        base.OnTick();
    }

    private static RDOFManager.FDofStruct DisableDof(RDOFManager.FDofStruct dof)
    {
        dof.bEnableDOF = false;
        dof.MaxNearBlurAmount = 0f;
        dof.MaxFarBlurAmount = 0f;
        dof.BlurKernelSize = 0f;
        return dof;
    }
}
