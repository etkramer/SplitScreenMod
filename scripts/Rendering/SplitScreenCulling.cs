using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Makes the game work out what is visible for every player. It only does so for the first view, so
/// the others would stay empty.
/// </summary>
/// <remarks>
/// The detour checks the number of views instead of <see cref="GameState"/> to leave solo play
/// alone, because it runs on the render thread, where engine objects aren't safe to use. The
/// patch is always active, but makes no difference with a single view.
/// </remarks>
[Script]
public sealed unsafe class SplitScreenCulling : Script
{
    /// <summary>
    /// FSceneRenderer::PerformViewFrustumCulling, which finds the visible objects of a renderer.
    /// </summary>
    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    delegate void PerformViewFrustumCullingDelegate(SceneRenderer* self);

    static PerformViewFrustumCullingDelegate? s_performViewFrustumCullingBase;

    public override void Main()
    {
        // Culling for one player marks objects as checked this frame, so the next player's check for
        // "last frame" failed and drew them even behind walls. Accept both (jz -> jae)
        var processPrimitiveCulling = GameBuild.Offset(epic: 0x5A9330, steam: 0x5A7730);
        var jump = MemUtil.GetPointer<byte>(processPrimitiveCulling + 0x65B);
        if (PInvoke.VirtualProtect((nint)jump, 1, 0x40, out var oldProtect))
        {
            *jump = 0x73;
            PInvoke.VirtualProtect((nint)jump, 1, oldProtect, out _);
        }
        else
        {
            Debug.LogWarning("Occlusion patch: VirtualProtect failed");
        }

        s_performViewFrustumCullingBase = DetourUtil.NewDetour<PerformViewFrustumCullingDelegate>(
            GameBuild.Offset(epic: 0x5A9AA0, steam: 0x5A7EA0),
            PerformViewFrustumCullingDetour
        );
    }

    /// <summary>
    /// Runs the culling once per view, each time with a renderer that seems to have only that view.
    /// </summary>
    /// <remarks>
    /// Reflections come through here too, with a view per player. For a single view, the game only
    /// goes through the few objects that can show up in them, but for several it goes through the
    /// whole scene. So this has to wrap the whole culling, not just ProcessPrimitiveCulling.
    /// </remarks>
    static void PerformViewFrustumCullingDetour(SceneRenderer* self)
    {
        var viewCount = self->ViewCount;
        if (viewCount <= 1)
        {
            s_performViewFrustumCullingBase!(self);
            return;
        }

        var views = self->Views;
        var familyViews = self->FamilyViews;
        var familyViewCount = self->FamilyViewCount;

        self->ViewCount = 1;
        self->FamilyViewCount = 1;
        for (var i = 0; i < viewCount; i++)
        {
            self->Views = views + i;
            // Characters and particles pick their detail level for the family's first view
            self->FamilyViews = familyViews + i;
            s_performViewFrustumCullingBase!(self);
        }

        self->Views = views;
        self->ViewCount = viewCount;
        self->FamilyViews = familyViews;
        self->FamilyViewCount = familyViewCount;
    }

    /// <summary>
    /// The parts of FSceneRenderer that hold the views. It has its own copies of both the views and
    /// the family they came from.
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    struct SceneRenderer
    {
        /// <summary>
        /// The views of the family, as an array of pointers.
        /// </summary>
        [FieldOffset(4)]
        public IntPtr* FamilyViews;

        [FieldOffset(8)]
        public int FamilyViewCount;

        /// <summary>
        /// The renderer's own views, stored one after another.
        /// </summary>
        [FieldOffset(80)]
        public ViewInfo* Views;

        [FieldOffset(84)]
        public int ViewCount;
    }

    /// <summary>
    /// FViewInfo, a view with its culling results. Only its size matters here, to step through
    /// <see cref="SceneRenderer.Views"/>.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Size = 6064)]
    struct ViewInfo;
}
