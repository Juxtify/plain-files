using System;
using System.Collections.Generic;
using System.IO;

namespace PlainFiles
{
    public class UndoAction
    {
        public string Description;
        public Func<string> Revert; // returns a problem to show, or null
    }

    /// <summary>Remembers changes made while the app is open.</summary>
    public class UndoStack
    {
        private readonly LinkedList<UndoAction> actions = new LinkedList<UndoAction>();

        public bool CanUndo { get { return actions.Count > 0; } }
        public string NextDescription { get { return CanUndo ? actions.Last.Value.Description : null; } }

        public void Push(string description, Func<string> revert)
        {
            var action = new UndoAction();
            action.Description = description;
            action.Revert = revert;
            actions.AddLast(action);
            while (actions.Count > 50) actions.RemoveFirst();
        }

        public string Undo(out string description)
        {
            description = null;
            if (!CanUndo) return "There is nothing to undo.";
            var action = actions.Last.Value;
            actions.RemoveLast();
            description = action.Description;
            return action.Revert();
        }

        private static string Problem(OpResult result, int expected)
        {
            if (result.Error != null) return result.Error;
            if (result.Items.Count < expected) return "Some items could not be put back.";
            return null;
        }

        public void RememberDelete(OpResult result)
        {
            var recycled = result.Items.FindAll(d => d.ResultItem != null);
            if (recycled.Count == 0) return;
            Push("Delete " + Describe(recycled.ConvertAll(d => d.Source)), () => Problem(ShellOps.Restore(recycled), recycled.Count));
        }

        /// <summary>For moves and renames. Folders created for the move are removed again if left empty.</summary>
        public void RememberMove(string verb, OpResult result, IList<string> createdFolders)
        {
            var back = new List<KeyValuePair<string, string>>();
            foreach (var d in result.Items)
                if (d.Result != null) back.Add(new KeyValuePair<string, string>(d.Result, d.Source));
            if (back.Count == 0) return;
            var sources = result.Items.ConvertAll(d => d.Source);
            Push(verb + " " + Describe(sources), () =>
            {
                var present = back.FindAll(p => File.Exists(p.Key) || Directory.Exists(p.Key));
                var problem = present.Count < back.Count ? "Some items are no longer where they were moved to." : null;
                if (present.Count > 0)
                {
                    foreach (var p in present) Directory.CreateDirectory(Path.GetDirectoryName(p.Value));
                    problem = Problem(ShellOps.MoveExact(present), present.Count) ?? problem;
                }
                if (createdFolders != null) RemoveEmpty(createdFolders);
                return problem;
            });
        }

        /// <summary>Undoing a copy or a new folder sends what was made to the Recycle Bin.</summary>
        public void RememberCreated(string verb, OpResult result)
        {
            var made = new List<string>();
            foreach (var d in result.Items) if (d.Result != null) made.Add(d.Result);
            if (made.Count == 0) return;
            Push(verb + " " + Describe(made), () =>
            {
                var present = made.FindAll(p => File.Exists(p) || Directory.Exists(p));
                return present.Count == 0 ? null : Problem(ShellOps.Recycle(present), present.Count);
            });
        }

        private static void RemoveEmpty(IList<string> folders)
        {
            foreach (var folder in folders)
            {
                try
                {
                    // Non-recursive: fails rather than removing anything that is inside.
                    if (Directory.Exists(folder)) Directory.Delete(folder, false);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static string Describe(IList<string> paths)
        {
            return paths.Count == 1 ? "\"" + Path.GetFileName(paths[0]) + "\"" : paths.Count + " items";
        }
    }

    public class TidyGroup
    {
        public string FolderName;
        public List<string> Files = new List<string>();
    }

    public static class Tidy
    {
        /// <summary>Folders where rearranging files could break Windows or programs.</summary>
        public static string WhyNot(string folder)
        {
            if (folder == null) return "Open a real folder first, such as Downloads or Desktop.";
            string full = folder.TrimEnd('\\');
            if (full.Length <= 2) return "Tidy Up does not work on a whole drive.";
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (ShellOps.IsSameOrInside(profile, full)) return "This folder holds your whole account. Open Downloads or Desktop instead.";
            var protectedRoots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Path.Combine(profile, "AppData")
            };
            foreach (var root in protectedRoots)
                if (!string.IsNullOrEmpty(root) && ShellOps.IsSameOrInside(full, root))
                    return "Programs keep their own files here, so Tidy Up leaves it alone.";
            return null;
        }

        public static string CategoryOf(string fileName)
        {
            string ext = Path.GetExtension(fileName);
            if (FileKinds.Images.Contains(ext)) return "Images";
            if (FileKinds.Documents.Contains(ext)) return "Documents";
            if (FileKinds.Videos.Contains(ext)) return "Videos";
            if (FileKinds.Music.Contains(ext)) return "Music";
            if (FileKinds.Installers.Contains(ext)) return "Installers";
            if (FileKinds.Archives.Contains(ext)) return "Archives";
            return null;
        }

        /// <summary>Looks only at loose files directly in the folder. Changes nothing.</summary>
        public static List<TidyGroup> Plan(string folder)
        {
            var items = new List<Enumerator.Item>();
            Enumerator.TryList(folder, items);
            var groups = new SortedDictionary<string, TidyGroup>();
            foreach (var item in items)
            {
                if (item.IsFolder || item.IsHidden || item.IsSystem) continue;
                string category = CategoryOf(item.Name);
                if (category == null) continue;
                TidyGroup group;
                if (!groups.TryGetValue(category, out group))
                {
                    group = new TidyGroup();
                    group.FolderName = category;
                    groups[category] = group;
                }
                group.Files.Add(item.FullPath);
            }
            return new List<TidyGroup>(groups.Values);
        }

        public static OpResult Apply(string folder, IList<TidyGroup> groups, List<string> createdFolders)
        {
            var moves = new List<KeyValuePair<string, string>>();
            var problem = (string)null;
            foreach (var group in groups)
            {
                string target = Path.Combine(folder, group.FolderName);
                if (File.Exists(target))
                {
                    problem = "A file called \"" + group.FolderName + "\" is in the way, so those files were left.";
                    continue;
                }
                if (!Directory.Exists(target))
                {
                    Directory.CreateDirectory(target);
                    createdFolders.Add(target);
                }
                foreach (var file in group.Files)
                    if (File.Exists(file))
                        moves.Add(new KeyValuePair<string, string>(file, Path.Combine(target, Path.GetFileName(file))));
            }
            var result = moves.Count > 0 ? ShellOps.MoveExact(moves) : new OpResult();
            if (result.Error == null) result.Error = problem;
            return result;
        }
    }
}
