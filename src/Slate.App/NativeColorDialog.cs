using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Slate.App;

internal static class NativeColorDialog
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ChooseColorData
    {
        public uint Size;
        public IntPtr Owner;
        public IntPtr Instance;
        public uint Color;
        public IntPtr CustomColors;
        public uint Flags;
        public IntPtr UserData;
        public IntPtr Hook;
        public IntPtr TemplateName;
    }
    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChooseColor(ref ChooseColorData data);
    private static readonly int[] customColors = Enumerable.Repeat(0xFFFFFF, 16).ToArray();

    public static string? Show(Window owner, string initial)
    {
        var memory = Marshal.AllocHGlobal(customColors.Length * sizeof(int));
        try
        {
            Marshal.Copy(customColors, 0, memory, customColors.Length);
            var rgb = Convert.ToUInt32(initial[1..], 16);
            var data = new ChooseColorData
            {
                Size = (uint)Marshal.SizeOf<ChooseColorData>(), Owner = new WindowInteropHelper(owner).Handle,
                Color = ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF),
                CustomColors = memory, Flags = 0x1 | 0x2 | 0x100
            };
            if (!ChooseColor(ref data)) return null;
            Marshal.Copy(memory, customColors, 0, customColors.Length);
            return $"#{data.Color & 0xFF:X2}{(data.Color >> 8) & 0xFF:X2}{(data.Color >> 16) & 0xFF:X2}";
        }
        finally { Marshal.FreeHGlobal(memory); }
    }
}
