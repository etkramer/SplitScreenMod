using System.Numerics;
using System.Runtime.InteropServices;

namespace Etkramer.SplitScreen.Native;

/// <summary>
/// The parts of FSceneView the rendering scripts need. Each player has one. The renderer works on
/// its own copies, which are part of a larger FViewInfo but start with the same fields.
/// </summary>
[StructLayout(LayoutKind.Explicit)]
public struct SceneView
{
    /// <summary>The size of the view on screen.</summary>
    [FieldOffset(56)]
    public float Width;

    /// <inheritdoc cref="Width"/>
    [FieldOffset(60)]
    public float Height;

    /// <summary>
    /// Where the view starts in the buffers that all players share, in pixels at full size. Only
    /// set in the renderer's copy; in the game's own view, it's 0.
    /// </summary>
    [FieldOffset(64)]
    public uint RenderTargetX;

    /// <inheritdoc cref="RenderTargetX"/>
    [FieldOffset(68)]
    public uint RenderTargetY;

    /// <summary>
    /// The size of the view in the shared buffers. Only set in the renderer's copy; in the game's
    /// own view, it's the size of the whole screen.
    /// </summary>
    [FieldOffset(72)]
    public uint RenderTargetSizeX;

    /// <inheritdoc cref="RenderTargetSizeX"/>
    [FieldOffset(76)]
    public uint RenderTargetSizeY;

    /// <summary>
    /// Second value on the diagonal of the projection matrix: 1 / tan(vertical FOV / 2).
    /// </summary>
    [FieldOffset(180)]
    public float ProjectionY;

    /// <summary>Scales the distance from which small objects are skipped.</summary>
    [FieldOffset(1636)]
    public float ScreenAreaCullValue;

    /// <summary>
    /// Scales the squared distance up to which detailed buildings are drawn. Its square root scales
    /// the distance at which particles fade out.
    /// </summary>
    [FieldOffset(1640)]
    public float MassiveLodFovScale;

    /// <summary>Gets where the view starts in a shared buffer that is smaller by a factor.</summary>
    public readonly Vector2 GetRenderTargetPosition(uint downsampleFactor) =>
        new(RenderTargetX / downsampleFactor, RenderTargetY / downsampleFactor);

    /// <summary>Gets the size of the view in a shared buffer that is smaller by a factor.</summary>
    public readonly Vector2 GetRenderTargetSize(uint downsampleFactor) =>
        new(RenderTargetSizeX / downsampleFactor, RenderTargetSizeY / downsampleFactor);
}
