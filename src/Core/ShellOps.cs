using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace PlainFiles
{
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName, int result, IShellItem created);
        [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName, int result, IShellItem created);
        [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName, int result, IShellItem created);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem created);
        [PreserveSig] int PreNewItem(uint flags, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        [PreserveSig] int PostNewItem(uint flags, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName, [MarshalAs(UnmanagedType.LPWStr)] string template, uint attributes, int result, IShellItem created);
        [PreserveSig] int UpdateProgress(uint total, uint soFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileOperation
    {
        [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOperationFlags(uint flags);
        [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        [PreserveSig] int SetProgressDialog(IntPtr dialog);
        [PreserveSig] int SetProperties(IntPtr properties);
        [PreserveSig] int SetOwnerWindow(IntPtr owner);
        [PreserveSig] int ApplyPropertiesToItem(IShellItem item);
        [PreserveSig] int ApplyPropertiesToItems(IntPtr items);
        [PreserveSig] int RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName, IFileOperationProgressSink sink);
        [PreserveSig] int RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        [PreserveSig] int MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName, IFileOperationProgressSink sink);
        [PreserveSig] int MoveItems(IntPtr items, IShellItem destination);
        [PreserveSig] int CopyItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName, IFileOperationProgressSink sink);
        [PreserveSig] int CopyItems(IntPtr items, IShellItem destination);
        [PreserveSig] int DeleteItem(IShellItem item, IFileOperationProgressSink sink);
        [PreserveSig] int DeleteItems(IntPtr items);
        [PreserveSig] int NewItem(IShellItem destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, IFileOperationProgressSink sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    /// <summary>One item the Shell actually finished.</summary>
    public class Done
    {
        public string Source;
        public string Result;
        /// <summary>For deletions: the item inside the Recycle Bin. Null means it was removed for good.</summary>
        public IShellItem ResultItem;
    }

    public class OpResult
    {
        public List<Done> Items = new List<Done>();
        public bool Aborted;
        public string Error;
    }

    /// <summary>All changes to the disk go through the Windows Shell (IFileOperation). Call from an STA thread.</summary>
    public static class ShellOps
    {
        public static IntPtr Owner = IntPtr.Zero;

        private const uint RenameOnCollision = 0x0008;
        private const uint AllowUndo = 0x0040;
        private const uint NoConfirmMkdir = 0x0200;
        private const uint WantNukeWarning = 0x4000;
        private const uint RecycleOnDelete = 0x00080000;
        private const uint AddUndoRecord = 0x20000000;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr bc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        private static IShellItem ItemFor(string path)
        {
            Guid iid = typeof(IShellItem).GUID;
            IShellItem item;
            int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
            if (hr < 0) throw new IOException("Windows could not find \"" + path + "\".");
            return item;
        }

        private static string PathOf(IShellItem item)
        {
            if (item == null) return null;
            IntPtr pointer;
            if (item.GetDisplayName(0x80058000u /* file system path */, out pointer) < 0) return null;
            try { return Marshal.PtrToStringUni(pointer); }
            finally { Marshal.FreeCoTaskMem(pointer); }
        }

        private class Sink : IFileOperationProgressSink
        {
            public readonly OpResult Result = new OpResult();
            public HashSet<string> Wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            private void Record(IShellItem source, int hr, IShellItem created, bool keep)
            {
                string from = PathOf(source);
                if (hr < 0 || from == null || !Wanted.Contains(from)) return;
                var done = new Done();
                done.Source = from;
                done.Result = PathOf(created);
                if (keep) done.ResultItem = created;
                Result.Items.Add(done);
            }

            public int StartOperations() { return 0; }
            public int FinishOperations(int result) { return 0; }
            public int PreRenameItem(uint f, IShellItem i, string n) { return 0; }
            public int PostRenameItem(uint f, IShellItem i, string n, int hr, IShellItem c) { if (c != null) Record(i, hr, c, false); return 0; }
            public int PreMoveItem(uint f, IShellItem i, IShellItem d, string n) { return 0; }
            public int PostMoveItem(uint f, IShellItem i, IShellItem d, string n, int hr, IShellItem c) { if (c != null) Record(i, hr, c, false); return 0; }
            public int PreCopyItem(uint f, IShellItem i, IShellItem d, string n) { return 0; }
            public int PostCopyItem(uint f, IShellItem i, IShellItem d, string n, int hr, IShellItem c) { if (c != null) Record(i, hr, c, false); return 0; }
            public int PreDeleteItem(uint f, IShellItem i) { return 0; }
            public int PostDeleteItem(uint f, IShellItem i, int hr, IShellItem c) { Record(i, hr, c, true); return 0; }
            public int PreNewItem(uint f, IShellItem d, string n) { return 0; }
            public int PostNewItem(uint f, IShellItem d, string n, string t, uint a, int hr, IShellItem c)
            {
                if (hr >= 0 && c != null) { var done = new Done(); done.Result = PathOf(c); Result.Items.Add(done); }
                return 0;
            }
            public int UpdateProgress(uint total, uint soFar) { return 0; }
            public int ResetTimer() { return 0; }
            public int PauseTimer() { return 0; }
            public int ResumeTimer() { return 0; }
        }

        private static OpResult Run(uint flags, Action<IFileOperation, Sink> queue)
        {
            var sink = new Sink();
            object instance = null;
            try
            {
                instance = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
                var op = (IFileOperation)instance;
                op.SetOperationFlags(flags);
                if (Owner != IntPtr.Zero) op.SetOwnerWindow(Owner);
                uint cookie;
                op.Advise(sink, out cookie);
                queue(op, sink);
                int hr = op.PerformOperations();
                bool aborted;
                op.GetAnyOperationsAborted(out aborted);
                sink.Result.Aborted = aborted;
                if (hr < 0 && sink.Result.Items.Count == 0 && !aborted)
                    sink.Result.Error = "Windows could not finish that (error 0x" + hr.ToString("X8") + ").";
                op.Unadvise(cookie);
            }
            catch (IOException e) { sink.Result.Error = e.Message; }
            catch (COMException e) { sink.Result.Error = e.Message; }
            finally { if (instance != null) Marshal.ReleaseComObject(instance); }
            return sink.Result;
        }

        private static void Check(int hr, string path)
        {
            if (hr < 0) throw new IOException("Windows will not allow that for \"" + Path.GetFileName(path) + "\".");
        }

        /// <summary>Sends items to the Recycle Bin. Windows warns first if something is too big to be recycled.</summary>
        public static OpResult Recycle(IEnumerable<string> paths)
        {
            return Run(AllowUndo | RecycleOnDelete | WantNukeWarning | AddUndoRecord, (op, sink) =>
            {
                foreach (var path in paths)
                {
                    sink.Wanted.Add(path);
                    Check(op.DeleteItem(ItemFor(path), null), path);
                }
            });
        }

        /// <summary>A name that is not taken yet: "Report (2).docx".</summary>
        public static string FreeName(string folder, string name, bool isFolder, HashSet<string> alsoTaken)
        {
            string stem = isFolder ? name : Path.GetFileNameWithoutExtension(name);
            string ext = isFolder ? "" : Path.GetExtension(name);
            if (stem.Length == 0) { stem = name; ext = ""; }
            string candidate = name;
            for (int n = 2; ; n++)
            {
                string full = Path.Combine(folder, candidate);
                if (!File.Exists(full) && !Directory.Exists(full) && (alsoTaken == null || !alsoTaken.Contains(full))) break;
                candidate = stem + " (" + n + ")" + ext;
            }
            if (alsoTaken != null) alsoTaken.Add(Path.Combine(folder, candidate));
            return candidate;
        }

        public static bool IsSameOrInside(string path, string folder)
        {
            string a = path.TrimEnd('\\'), b = folder.TrimEnd('\\');
            return a.Equals(b, StringComparison.OrdinalIgnoreCase) || a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Moves or copies into a folder. Nothing is ever overwritten; clashes get a numbered name.</summary>
        public static OpResult Transfer(IEnumerable<string> paths, string destination, bool move)
        {
            return Run(AllowUndo | RenameOnCollision | NoConfirmMkdir | AddUndoRecord, (op, sink) =>
            {
                var target = ItemFor(destination);
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in paths)
                {
                    bool isFolder = Directory.Exists(path);
                    if (isFolder && IsSameOrInside(destination, path))
                        throw new IOException("A folder can't be put inside itself.");
                    if (move && string.Equals(Path.GetDirectoryName(path), destination.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        continue;
                    string name = FreeName(destination, Path.GetFileName(path), isFolder, taken);
                    sink.Wanted.Add(path);
                    Check(move ? op.MoveItem(ItemFor(path), target, name, null) : op.CopyItem(ItemFor(path), target, name, null), path);
                }
            });
        }

        /// <summary>Moves each source to an exact full path (used by Tidy Up and Undo).</summary>
        public static OpResult MoveExact(IList<KeyValuePair<string, string>> fromTo)
        {
            return Run(AllowUndo | RenameOnCollision | NoConfirmMkdir, (op, sink) =>
            {
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in fromTo)
                {
                    string folder = Path.GetDirectoryName(pair.Value);
                    string name = FreeName(folder, Path.GetFileName(pair.Value), Directory.Exists(pair.Key), taken);
                    sink.Wanted.Add(pair.Key);
                    Check(op.MoveItem(ItemFor(pair.Key), ItemFor(folder), name, null), pair.Key);
                }
            });
        }

        public static OpResult Rename(string path, string newName)
        {
            return Run(AllowUndo | AddUndoRecord, (op, sink) =>
            {
                sink.Wanted.Add(path);
                Check(op.RenameItem(ItemFor(path), newName, null), path);
            });
        }

        public static OpResult NewFolder(string parent, string name)
        {
            return Run(AllowUndo | NoConfirmMkdir, (op, sink) =>
            {
                Check(op.NewItem(ItemFor(parent), 0x10, name, null, null), name);
            });
        }

        /// <summary>Puts recycled items back where they came from.</summary>
        public static OpResult Restore(IList<Done> deleted)
        {
            return Run(AllowUndo | RenameOnCollision | NoConfirmMkdir, (op, sink) =>
            {
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var done in deleted)
                {
                    string folder = Path.GetDirectoryName(done.Source);
                    Directory.CreateDirectory(folder);
                    string name = FreeName(folder, Path.GetFileName(done.Source), false, taken);
                    string inBin = PathOf(done.ResultItem);
                    if (inBin != null) sink.Wanted.Add(inBin);
                    Check(op.MoveItem(done.ResultItem, ItemFor(folder), name, null), done.Source);
                }
            });
        }
    }
}
