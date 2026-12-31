namespace Etkramer.SplitScreen.Native;

public static unsafe class GameBuild
{
    /// <summary>
    /// Picks the offset for the running version of the game, since native code sits at different
    /// addresses on Steam and Epic.
    /// </summary>
    public static nint Offset(nint epic, nint steam) =>
        GameDefine.Current switch
        {
            GameDefineEpic => epic,
            GameDefineSteam => steam,
            var name => throw new NotSupportedException(
                $"SplitScreen mod: unsupported build '{name}'"
            ),
        };

    /// <summary>
    /// Overwrites the game's code at an offset from <see cref="Offset"/>. Meant for changing single
    /// instructions in the middle of a native function, which a detour can't do.
    /// </summary>
    public static void Patch(nint offset, params ReadOnlySpan<byte> bytes)
    {
        var address = MemUtil.GetIntPointer(offset);
        var size = (nuint)bytes.Length;

        const uint executeReadWrite = 0x40;
        if (!PInvoke.VirtualProtect(address, size, executeReadWrite, out var oldProtect))
        {
            Debug.LogWarning($"Patch at 0x{offset:X}: VirtualProtect failed");
            return;
        }

        bytes.CopyTo(new Span<byte>((void*)address, bytes.Length));
        PInvoke.VirtualProtect(address, size, oldProtect, out _);
    }

    /// <summary>Makes a 5-byte call instruction at an offset call another function.</summary>
    public static void PatchCall(nint offset, nint target)
    {
        var relative = (int)(target - (MemUtil.GetIntPointer(offset) + 5));
        Patch(offset, [0xE8, .. BitConverter.GetBytes(relative)]);
    }
}
