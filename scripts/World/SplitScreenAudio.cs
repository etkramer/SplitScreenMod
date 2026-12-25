using System.Numerics;
using System.Runtime.InteropServices;
using BmSDK;
using BmSDK.Engine;
using Etkramer.SplitScreen.Native;

namespace Etkramer.SplitScreen.World;

// The game gives Wwise a single listener (Wwise listener 0), at a player's body facing
// where their camera looks. Each player's view updates it in turn, so it ends up on the
// last player (P2 with 2 players), and sounds far from them, like P1's punches and
// gunshots, go silent. Wwise supports up to 8 listeners, so this puts listeners 1-3 on
// the other players the same way, and lets every sound the game's listener can hear be
// heard by theirs too. Wwise uses the loudest listener for each sound. The game also
// skips creating sounds that are out of range of its listener, so that range check
// counts the other players' listeners too.
[Script]
public sealed class SplitScreenAudio : Script
{
    // Wwise's own listener functions, which the game exports by name
    private const string SetActiveListenersExport =
        "?SetActiveListeners@SoundEngine@AK@@YA?AW4AKRESULT@@IK@Z";
    private const string SetListenerPositionExport =
        "?SetListenerPosition@SoundEngine@AK@@YA?AW4AKRESULT@@ABUAkListenerPosition@@K@Z";

    // The game's Unreal-to-Wwise conversion: (-X, Z, Y) scaled by 0.01
    private const float WwiseScale = 0.01f;

    private const int MaxPlayers = 4;

    // Where unused listeners are parked, far out of earshot of everything
    private static readonly Vector3 ParkedLocation = new(0f, 0f, 10_000_000f);

    [StructLayout(LayoutKind.Sequential)]
    private struct AkListenerPosition
    {
        public Vector3 Front;
        public Vector3 Top;
        public Vector3 Position;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetActiveListenersDelegate(uint gameObject, uint listenerMask);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetListenerPositionDelegate(ref AkListenerPosition position, uint index);

    // The game's own range check (AkAudioDevice::CheckListenerProximity), run before it
    // creates a sound source: is this position within this radius of one of its listeners?
    // It only knows its own listener, so sounds near the other players were never created
    // at all.
    private static readonly IntPtr CheckListenerProximityOffset = GameBuild.Offset(
        epic: 0x7AD460,
        steam: 0x7BB410
    );

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate int CheckListenerProximityDelegate(
        IntPtr self,
        IntPtr position,
        float proximity,
        int listenerFlags,
        int anyListener,
        int activeListenersOnly
    );

    private static CheckListenerProximityDelegate? s_checkListenerProximityBase;
    private static CheckListenerProximityDelegate? s_checkListenerProximityDetour;

    // Where the extra listeners are, in game units, and how many are in use
    private static readonly Vector3[] s_extraLocations = new Vector3[MaxPlayers];
    private static int s_extraCount;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procName);

    private static SetActiveListenersDelegate? s_setActiveListenersBase;
    private static SetActiveListenersDelegate? s_setActiveListenersDetour;
    private static SetListenerPositionDelegate? s_setListenerPosition;

    // Listeners added to every sound that the game's listener can hear
    private static uint s_extraListeners;

    // Extra listeners that have been placed on a player since they were last parked
    private static uint s_placedListeners;

    public override void Main()
    {
        var module = GetModuleHandleW(null);
        var setActive = GetProcAddress(module, SetActiveListenersExport);
        var setPosition = GetProcAddress(module, SetListenerPositionExport);
        if (module == IntPtr.Zero || setActive == IntPtr.Zero || setPosition == IntPtr.Zero)
        {
            Debug.LogWarning("SplitScreenAudio: Wwise listener functions not found, skipping");
            return;
        }

        s_setListenerPosition = Marshal.GetDelegateForFunctionPointer<SetListenerPositionDelegate>(
            setPosition
        );
        s_setActiveListenersDetour = SetActiveListenersDetour;
        s_setActiveListenersBase = DetourUtil.NewDetour<SetActiveListenersDelegate>(
            (IntPtr)((nint)setActive - (nint)module),
            s_setActiveListenersDetour
        );

        s_checkListenerProximityDetour = CheckListenerProximityDetour;
        s_checkListenerProximityBase = DetourUtil.NewDetour<CheckListenerProximityDelegate>(
            CheckListenerProximityOffset,
            s_checkListenerProximityDetour
        );

        Debug.Log("SplitScreenAudio: listener hooks active");
        base.Main();
    }

    private static unsafe int CheckListenerProximityDetour(
        IntPtr self,
        IntPtr position,
        float proximity,
        int listenerFlags,
        int anyListener,
        int activeListenersOnly
    )
    {
        var result = s_checkListenerProximityBase!(
            self,
            position,
            proximity,
            listenerFlags,
            anyListener,
            activeListenersOnly
        );

        // Without anyListener, it asks whether the position is near all of them
        if (result != 0 || anyListener == 0 || s_extraCount == 0 || position == IntPtr.Zero)
        {
            return result;
        }

        // Also in range if it's close enough to one of the other players' listeners
        var location = *(Vector3*)position;
        var proximitySquared = proximity * proximity;
        for (var i = 0; i < s_extraCount; i++)
        {
            if (Vector3.DistanceSquared(location, s_extraLocations[i]) <= proximitySquared)
            {
                return 1;
            }
        }

        return result;
    }

    private static int SetActiveListenersDetour(uint gameObject, uint listenerMask)
    {
        if ((listenerMask & 1) != 0)
        {
            listenerMask |= s_extraListeners;
        }

        return s_setActiveListenersBase!(gameObject, listenerMask);
    }

    public override void OnTick()
    {
        base.OnTick();

        if (s_setListenerPosition == null)
        {
            return;
        }

        var players = Game.GetEngine().GamePlayers;
        var count = Math.Min(players.Count, MaxPlayers);

        // Listener 1 for P1, 2 for P2, 3 for P3 (the game's own listener has the last
        // player). Only sounds registered from now on get them, which is fine since the
        // players are added at the main menu.
        s_extraListeners = count > 1 ? ((1u << count) - 1) & ~1u : 0;
        s_extraCount = 0;

        for (var i = 1; i < MaxPlayers; i++)
        {
            var bit = 1u << i;
            if (
                i < count
                && players[i - 1]?.Actor is PlayerController pc
                && pc.PlayerCamera != null
            )
            {
                var pov = pc.PlayerCamera.CameraCache.POV;
                var location = pc.Pawn != null ? pc.Pawn.Location : pov.Location;
                SetListener(i, location, pov.Rotation);
                s_extraLocations[i - 1] = location;
                s_extraCount = i;
                s_placedListeners |= bit;
            }
            else if ((s_placedListeners & bit) != 0)
            {
                // Player removed: move their listener out of earshot so sounds that
                // still list it don't play from where they were
                SetListener(i, ParkedLocation, default);
                s_placedListeners &= ~bit;
            }
        }
    }

    private static void SetListener(int index, Vector3 location, Rotator rotation)
    {
        // Unreal's rotation matrix: X axis is forward, Z axis is up
        var pitch = rotation.Pitch * MathF.PI / 180f;
        var yaw = rotation.Yaw * MathF.PI / 180f;
        var roll = rotation.Roll * MathF.PI / 180f;
        var (sp, cp) = MathF.SinCos(pitch);
        var (sy, cy) = MathF.SinCos(yaw);
        var (sr, cr) = MathF.SinCos(roll);

        var front = new Vector3(cp * cy, cp * sy, sp);
        var top = new Vector3(-(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp);

        var position = new AkListenerPosition
        {
            Front = ToWwise(front),
            Top = ToWwise(top),
            Position = ToWwise(location),
        };
        s_setListenerPosition!(ref position, (uint)index);
    }

    private static Vector3 ToWwise(Vector3 v) =>
        new(-v.X * WwiseScale, v.Z * WwiseScale, v.Y * WwiseScale);
}
