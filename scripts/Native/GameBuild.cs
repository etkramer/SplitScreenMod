namespace Etkramer.SplitScreen.Native;

public static class GameBuild
{
    public static IntPtr Offset(IntPtr epic, IntPtr steam) =>
        GameDefine.Current switch
        {
            GameDefineEpic => epic,
            GameDefineSteam => steam,
            var name => throw new NotSupportedException(
                $"SplitScreen mod: unsupported build '{name}'"
            ),
        };
}
