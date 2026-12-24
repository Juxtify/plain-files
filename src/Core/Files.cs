using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PlainFiles
{
    /// <summary>One row in the file list.</summary>
    public class FileEntry : INotifyPropertyChanged
    {
        public string FullPath { get; set; }
        public string Name { get; set; }
        public bool IsFolder { get; set; }
        public bool IsDrive { get; set; }
        public bool IsHidden { get; set; }
        public DateTime Modified { get; set; }

        private long size = -1;
        private bool sizePartial;
        private string sizeNote;

        /// <summary>Bytes; -1 while a folder is still being measured.</summary>
        public long Size
        {
            get { return size; }
            set { size = value; Raise("Size"); Raise("SizeText"); }
        }

        public bool SizePartial
        {
            get { return sizePartial; }
            set { sizePartial = value; Raise("SizeText"); }
        }

        public string SizeNote
        {
            get { return sizeNote; }
            set { sizeNote = value; Raise("SizeText"); }
        }

        public string SizeText
        {
            get
            {
                if (sizeNote != null) return sizeNote;
                if (size < 0) return IsFolder ? "Measuring\u2026" : "";
                return (sizePartial ? "At least " : "") + Format.Size(size);
            }
        }

        public string Kind { get { return IsDrive ? "Drive" : FileKinds.Describe(Name, IsFolder); } }
        public string ModifiedText { get { return Modified == DateTime.MinValue ? "" : Format.When(Modified, DateTime.Now); } }
        public string Location { get { return Path.GetDirectoryName(FullPath) ?? ""; } }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }

    public static class Format
    {
        public static string Size(long bytes)
        {
            if (bytes < 1024) return bytes == 1 ? "1 byte" : bytes + " bytes";
            string[] units = { "KB", "MB", "GB", "TB", "PB" };
            double value = bytes;
            int unit = -1;
            do { value /= 1024; unit++; } while (value >= 1023.5 && unit < units.Length - 1);
            return value.ToString(value < 10 ? "0.#" : "0", CultureInfo.CurrentCulture) + " " + units[unit];
        }

        public static string When(DateTime time, DateTime now)
        {
            string clock = time.ToString("t", CultureInfo.CurrentCulture);
            int days = (now.Date - time.Date).Days;
            if (days == 0) return "Today at " + clock;
            if (days == 1) return "Yesterday at " + clock;
            if (days > 1 && days < 7) return time.ToString("dddd", CultureInfo.CurrentCulture) + " at " + clock;
            return time.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);
        }
    }

    public static class FileKinds
    {
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static readonly HashSet<string> Images = Set(".jpg .jpeg .png .gif .bmp .tif .tiff .webp .heic .svg .ico .raw .cr2 .nef");
        public static readonly HashSet<string> Documents = Set(".pdf .doc .docx .odt .rtf .txt .md .xls .xlsx .ods .csv .ppt .pptx .odp .epub");
        public static readonly HashSet<string> Videos = Set(".mp4 .mov .avi .mkv .wmv .webm .m4v .flv .mpg .mpeg");
        public static readonly HashSet<string> Music = Set(".mp3 .wav .flac .m4a .aac .ogg .wma .opus");
        public static readonly HashSet<string> Installers = Set(".exe .msi .msix .appx .msixbundle .appxbundle");
        public static readonly HashSet<string> Archives = Set(".zip .rar .7z .tar .gz .bz2 .xz .iso");

        static FileKinds()
        {
            Add("Word Document", ".doc .docx"); Add("PDF Document", ".pdf"); Add("Text File", ".txt");
            Add("Rich Text Document", ".rtf"); Add("OpenDocument Text", ".odt"); Add("Notes (Markdown)", ".md");
            Add("Excel Spreadsheet", ".xls .xlsx"); Add("Spreadsheet (CSV)", ".csv"); Add("OpenDocument Spreadsheet", ".ods");
            Add("PowerPoint Slideshow", ".ppt .pptx"); Add("E-book", ".epub");
            Add("JPEG Photo", ".jpg .jpeg"); Add("PNG Image", ".png"); Add("GIF Image", ".gif"); Add("Bitmap Image", ".bmp");
            Add("TIFF Image", ".tif .tiff"); Add("WebP Image", ".webp"); Add("iPhone Photo (HEIC)", ".heic");
            Add("Vector Drawing", ".svg"); Add("Icon", ".ico"); Add("Camera Raw Photo", ".raw .cr2 .nef");
            Add("MP4 Video", ".mp4 .m4v"); Add("Video", ".mov .avi .mkv .wmv .webm .flv .mpg .mpeg");
            Add("MP3 Song", ".mp3"); Add("Audio", ".wav .flac .m4a .aac .ogg .wma .opus");
            Add("Setup Installer", ".msi .msix .appx .msixbundle .appxbundle"); Add("Program", ".exe");
            Add("ZIP Folder (compressed)", ".zip"); Add("Compressed Archive", ".rar .7z .tar .gz .bz2 .xz");
            Add("Disc Image", ".iso"); Add("Shortcut", ".lnk"); Add("Web Link", ".url"); Add("Web Page", ".htm .html");
            Add("Script (runs commands)", ".bat .cmd .ps1 .vbs"); Add("System Component", ".dll .sys");
            Add("Settings File", ".ini .cfg .json .xml .yaml .yml .toml"); Add("Log File", ".log");
            Add("Unfinished Download", ".crdownload .part .partial");
        }

        private static HashSet<string> Set(string list)
        {
            return new HashSet<string>(list.Split(' '), StringComparer.OrdinalIgnoreCase);
        }

        private static void Add(string name, string extensions)
        {
            foreach (var e in extensions.Split(' ')) Names[e] = name;
        }

        public static string Describe(string fileName, bool isFolder)
        {
            if (isFolder) return "Folder";
            string ext = Path.GetExtension(fileName);
            if (string.IsNullOrEmpty(ext)) return "File";
            string name;
            // An .exe is only called an installer when its name says so.
            if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && LooksLikeSetup(fileName)) return "Setup Installer";
            if (Names.TryGetValue(ext, out name)) return name;
            return ext.Substring(1).ToUpperInvariant() + " File";
        }

        private static bool LooksLikeSetup(string fileName)
        {
            string n = fileName.ToLowerInvariant();
            return n.Contains("setup") || n.Contains("install");
        }
    }

    /// <summary>Directory reading on top of FindFirstFile: fast, long-path safe, and it can tell junctions from cloud folders.</summary>
    public static class Enumerator
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            public uint Attributes;
            public uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh;
            public uint SizeHigh, SizeLow;
            public uint ReparseTag, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileExW(string name, int level, out FindData data, int search, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool FindNextFileW(IntPtr handle, out FindData data);
        [DllImport("kernel32.dll")]
        private static extern bool FindClose(IntPtr handle);

        public struct Item
        {
            public string FullPath;
            public string Name;
            public bool IsFolder;
            /// <summary>Junction or symbolic link: never follow these while scanning.</summary>
            public bool IsLink;
            public bool IsHidden;
            public bool IsSystem;
            public long Size;
            public DateTime Modified;

            public FileEntry ToEntry()
            {
                var e = new FileEntry();
                e.FullPath = FullPath; e.Name = Name; e.IsFolder = IsFolder; e.IsHidden = IsHidden; e.Modified = Modified;
                e.Size = IsFolder ? -1 : Size;
                return e;
            }
        }

        private static string LongForm(string path)
        {
            if (path.Length < 248 || path.StartsWith(@"\\?\")) return path;
            if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        /// <summary>Lists one folder. Returns false when Windows refuses access.</summary>
        public static bool TryList(string folder, List<Item> into)
        {
            FindData data;
            string pattern = LongForm(folder.TrimEnd('\\') + "\\*");
            IntPtr handle = FindFirstFileExW(pattern, 1, out data, 0, IntPtr.Zero, 2);
            if (handle == new IntPtr(-1))
            {
                int error = Marshal.GetLastWin32Error();
                return error == 2 || error == 18; // empty
            }
            try
            {
                string prefix = folder.TrimEnd('\\') + "\\";
                do
                {
                    if (data.Name == "." || data.Name == "..") continue;
                    var item = new Item();
                    item.Name = data.Name;
                    item.FullPath = prefix + data.Name;
                    item.IsFolder = (data.Attributes & 0x10) != 0;
                    item.IsHidden = (data.Attributes & 0x2) != 0;
                    item.IsSystem = (data.Attributes & 0x4) != 0;
                    // Bit 29 marks "name surrogate" tags. OneDrive folders are reparse points without it.
                    item.IsLink = (data.Attributes & 0x400) != 0 && (data.ReparseTag & 0x20000000) != 0;
                    item.Size = ((long)data.SizeHigh << 32) | data.SizeLow;
                    long ticks = ((long)data.WrittenHigh << 32) | data.WrittenLow;
                    if (ticks > 0 && ticks < 2650467743999999999L) item.Modified = DateTime.FromFileTime(ticks);
                    into.Add(item);
                }
                while (FindNextFileW(handle, out data));
            }
            finally { FindClose(handle); }
            return true;
        }

        /// <summary>Visits every item below the roots, breadth first. Skips links, system items and noisy tool folders.</summary>
        public static void Walk(IEnumerable<string> roots, bool includeHidden, CancellationToken cancel, Func<Item, bool> visit)
        {
            var queue = new Queue<string>(roots);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var items = new List<Item>();
            while (queue.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                string folder = queue.Dequeue();
                if (!seen.Add(folder.TrimEnd('\\'))) continue;
                items.Clear();
                TryList(folder, items);
                foreach (var item in items)
                {
                    if (item.IsSystem) continue;
                    if (item.IsHidden && !includeHidden) continue;
                    if (!visit(item)) return;
                    if (item.IsFolder && !item.IsLink && !IsNoise(item.Name)) queue.Enqueue(item.FullPath);
                }
            }
        }

        private static bool IsNoise(string name)
        {
            return name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                || name.Equals(".git", StringComparison.OrdinalIgnoreCase)
                || name.Equals("AppData", StringComparison.OrdinalIgnoreCase)
                || name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Total size of everything inside a folder, without following links.</summary>
        public static long FolderSize(string folder, CancellationToken cancel, out bool partial)
        {
            long total = 0;
            partial = false;
            var stack = new Stack<string>();
            stack.Push(folder);
            var items = new List<Item>();
            while (stack.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                string current = stack.Pop();
                items.Clear();
                if (!TryList(current, items)) partial = true;
                foreach (var item in items)
                {
                    if (!item.IsFolder) total += item.Size;
                    else if (!item.IsLink) stack.Push(item.FullPath);
                }
            }
            return total;
        }
    }
}
