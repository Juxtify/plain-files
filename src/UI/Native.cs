using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlainFiles
{
    /// <summary>The same icons File Explorer shows, cached by file type.</summary>
    public static class Icons
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfoData
        {
            public IntPtr Icon;
            public int Index;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref FileInfoData info, uint size, uint flags);
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static ImageSource For(string path, bool isFolder, bool isDrive)
        {
            string ext = Path.GetExtension(path);
            // These carry their own icon, so ask about the real file.
            bool own = isDrive || (!isFolder && (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ico", StringComparison.OrdinalIgnoreCase)));
            string key = own ? path : isFolder ? "<folder>" : "*" + ext;
            ImageSource image;
            if (Cache.TryGetValue(key, out image)) return image;

            var info = new FileInfoData();
            uint flags = 0x100; // large icon
            if (!own) flags |= 0x10; // by type, without touching the disk
            SHGetFileInfoW(own ? path : isFolder ? "folder" : "file" + ext, isFolder ? 0x10u : 0x80u, ref info, (uint)Marshal.SizeOf(typeof(FileInfoData)), flags);
            if (info.Icon != IntPtr.Zero)
            {
                image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                DestroyIcon(info.Icon);
            }
            Cache[key] = image;
            return image;
        }
    }

    public static class Native
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        public static void DarkTitleBar(Window window, bool dark)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int value = dark ? 1 : 0;
            DwmSetWindowAttribute(handle, 20, ref value, 4);
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        public static string Downloads()
        {
            IntPtr pointer;
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out pointer) == 0)
            {
                string path = Marshal.PtrToStringUni(pointer);
                Marshal.FreeCoTaskMem(pointer);
                return path;
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ExecuteInfo
        {
            public int Size; public uint Mask; public IntPtr Window;
            public string Verb, File, Parameters, Directory;
            public int Show; public IntPtr Instance, IdList;
            public string Class;
            public IntPtr ClassKey; public uint HotKey; public IntPtr Icon, Process;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool ShellExecuteExW(ref ExecuteInfo info);

        public static void Properties(string path, IntPtr owner)
        {
            var info = new ExecuteInfo();
            info.Size = Marshal.SizeOf(typeof(ExecuteInfo));
            info.Mask = 0x0C; // use the context menu handlers
            info.Window = owner;
            info.Verb = "properties";
            info.File = path;
            info.Show = 5;
            ShellExecuteExW(ref info);
        }

        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr types);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName(out IntPtr name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid riid, out IShellItem item);

        /// <summary>The standard Windows folder picker. Returns null when cancelled.</summary>
        public static string PickFolder(IntPtr owner, string title, string button, string start)
        {
            var dialog = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")));
            try
            {
                dialog.SetOptions(0x20 | 0x40); // folders, real file system only
                dialog.SetTitle(title);
                dialog.SetOkButtonLabel(button);
                Guid iid = typeof(IShellItem).GUID;
                IShellItem item;
                if (start != null && SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out item) >= 0) dialog.SetFolder(item);
                if (dialog.Show(owner) < 0) return null;
                dialog.GetResult(out item);
                IntPtr pointer;
                if (item.GetDisplayName(0x80058000u, out pointer) < 0) return null;
                string path = Marshal.PtrToStringUni(pointer);
                Marshal.FreeCoTaskMem(pointer);
                return path;
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }
    }
}
