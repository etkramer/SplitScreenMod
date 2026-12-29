using System.Runtime.InteropServices;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.Rendering;

/// <summary>
/// Draws less detail in split-screen, for slower PCs. By default, the game gives every view the
/// detail of a full-screen one, although objects are smaller in it.
/// Only active with <see cref="SplitScreenConfig.UseOptimizations"/>, since objects pop in closer
/// to the player.
/// </summary>
/// <remarks>
/// Buildings switch to their simple version closer to the player, at about the same size on screen
/// as in solo play. Details that belong to a building, like snow on its roof, disappear with the
/// switch. Particles also fade out closer to the player.
/// The game applies the new limit when <see cref="SplitScreenCulling"/> runs its
/// culling for each view.
/// </remarks>
[Script]
public sealed unsafe class SplitScreenOptimizations : Script
{
    /// <summary>
    /// Tangent of half the vertical FOV at which the game doesn't extend the building distance: 70
    /// degrees wide in 4:3.
    /// </summary>
    const float DefaultFovTangent = 0.52515566f;

    static BeginRenderingViewFamilyDelegate? s_beginRenderingViewFamilyBase;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate IntPtr BeginRenderingViewFamilyDelegate(IntPtr canvas, ViewFamily* family);

    public override void Main()
    {
        if (!SplitScreen.Config.UseOptimizations)
        {
            return;
        }

        s_beginRenderingViewFamilyBase = DetourUtil.NewDetour<BeginRenderingViewFamilyDelegate>(
            GameBuild.Offset(epic: 0x5B3E60, steam: 0x5B2370),
            BeginRenderingViewFamilyDetour
        );
    }

    /// <summary>
    /// Replaces the building distance of every view just before the game renders them.
    /// </summary>
    /// <remarks>
    /// The FSceneView constructor has already set it, but ignores the size of the view. Solo play has
    /// a single view and keeps the game's own value.
    /// </remarks>
    static IntPtr BeginRenderingViewFamilyDetour(IntPtr canvas, ViewFamily* family)
    {
        if (family->ViewCount > 1)
        {
            for (var i = 0; i < family->ViewCount; i++)
            {
                var view = family->Views[i];
                view->MassiveLodFovScale = GetBuildingScale(view);
            }
        }

        return s_beginRenderingViewFamilyBase!(canvas, family);
    }

    /// <summary>
    /// Gets the <see cref="SceneView.MassiveLodFovScale"/> that fits the size of a view.
    /// </summary>
    /// <remarks>
    /// The FSceneView constructor only uses the zoom of the camera, so that buildings keep their
    /// detail when a player zooms in on them. This also uses the size of the view: with four
    /// players, objects are half as big as in solo play, so buildings switch at half the distance.
    /// </remarks>
    static float GetBuildingScale(SceneView* view)
    {
        var width = view->Width / view->ScreenWidth;
        var height = view->Height / view->ScreenHeight;

        // Wide views keep the vertical FOV of solo play and tall ones the horizontal FOV, so the
        // side that covers less of the window decides the size of objects
        var size = MathF.Min(width, height);

        // From the FSceneView constructor, but scaled to the view: its minimum is 1, not the size.
        // Using the height also keeps the larger vertical FOV of tall views from counting as zoom
        var scale = MathF.Max(view->ProjectionY * height * DefaultFovTangent, size);

        // Squared because the game compares squared distances
        return scale * scale;
    }

    /// <summary>
    /// The start of FSceneViewFamily, which holds the views of all players in a frame.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    struct ViewFamily
    {
        public SceneView** Views;
        public int ViewCount;
    }

    /// <summary>
    /// The parts of FSceneView that decide how far objects are drawn.
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    struct SceneView
    {
        [FieldOffset(56)]
        public float Width;

        [FieldOffset(60)]
        public float Height;

        [FieldOffset(72)]
        public int ScreenWidth;

        [FieldOffset(76)]
        public int ScreenHeight;

        /// <summary>
        /// Second value on the diagonal of the projection matrix: 1 / tan(vertical FOV / 2).
        /// </summary>
        [FieldOffset(180)]
        public float ProjectionY;

        /// <summary>
        /// Scales the squared distance up to which detailed buildings are drawn. Its square root
        /// scales the distance at which particles fade out.
        /// </summary>
        [FieldOffset(1640)]
        public float MassiveLodFovScale;
    }
}
