using System.Runtime.InteropServices;
using System.Text;

namespace Wibe.Server;

/// <summary>
/// Системный выбор файла мода (.vpk / .zip) через <c>comdlg32</c>, без WinForms:
/// тот же принцип, что и у <see cref="NativeFolderPicker"/> — не тянуть Desktop Runtime.
/// </summary>
internal static class NativeFilePicker
{
    public static string? Pick(string? initialDir)
    {
        string? selected = null;
        var owner = GetForegroundWindow();
        var thread = new Thread(() =>
        {
            var buffer = new StringBuilder(4096);
            try
            {

                var filter = "Моды Dota 2 (*.vpk;*.zip)\0*.vpk;*.zip\0Пак VPK (*.vpk)\0*.vpk\0Архив ZIP (*.zip)\0*.zip\0Все файлы\0*.*\0\0";
                var spec = new OpenFileName
                {
                    structSize = Marshal.SizeOf<OpenFileName>(),
                    hwndOwner = owner,
                    filter = filter,
                    filterIndex = 1,
                    initialDir = string.IsNullOrWhiteSpace(initialDir) ? null : initialDir,
                    file = buffer,
                    maxFile = buffer.Capacity,
                    title = "Выбери файл мода (.vpk или .zip)",
                    flags = 0x00001000 | 0x00000800 | 0x00000008, // FILEPATH_EXISTS | PATH_EXISTS | NOCHANGEDIR
                };

                if (GetOpenFileName(ref spec))
                {
                    selected = buffer.ToString().TrimEnd('\0');
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or COMException)
            {
                selected = null;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromMinutes(5)))
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(selected) ? null : selected;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int structSize;
        public IntPtr hwndOwner;
        public IntPtr instance;
        [MarshalAs(UnmanagedType.LPWStr)] public string filter;
        [MarshalAs(UnmanagedType.LPWStr)] public string? customFilter;
        public int maxCustomFilter;
        public int filterIndex;
        public StringBuilder? file;
        public int maxFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string? fileTitle;
        public int maxFileTitle;
        [MarshalAs(UnmanagedType.LPWStr)] public string? initialDir;
        [MarshalAs(UnmanagedType.LPWStr)] public string title;
        public int flags;
        public short fileOffset;
        public short fileExtension;
        [MarshalAs(UnmanagedType.LPWStr)] public string? defExt;
        public IntPtr custData;
        public IntPtr hook;
        [MarshalAs(UnmanagedType.LPWStr)] public string? templateName;
        public IntPtr reservedPtr;
        public int reservedInt;
        public int flagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileName(ref OpenFileName spec);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
