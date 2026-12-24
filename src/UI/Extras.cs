using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PlainFiles
{
    // Drag and drop, zip, your own pinned folders, Recycle Bin and help.
    public partial class MainController
    {
        // ---------- Zip ----------

        private static bool IsZip(FileEntry entry)
        {
            return !entry.IsFolder && entry.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Runs slow zip work off the UI thread, then records it for Undo.</summary>
        private async void ZipWork(string working, string done, string made, Action work)
        {
            if (busy) return;
            busy = true;
            zipping = true;
            preview.Clear("");
            status.Text = working;
            string problem = null;
            try { await Task.Run(work); }
            catch (InvalidDataException e) { problem = e.Message.Contains("zip tries") ? e.Message : "This zip is damaged or needs a password, so it couldn't be unpacked."; }
            catch (IOException e) { problem = e.Message; }
            catch (UnauthorizedAccessException) { problem = "Windows doesn't allow changes here."; }
            catch (NotSupportedException) { problem = "This zip contains a file name Windows can't use."; }
            catch (ArgumentException) { problem = "This zip contains a file name or date Windows can't use."; }
            busy = false;
            zipping = false;

            if (problem == null)
            {
                var result = new OpResult();
                var item = new Done();
                item.Result = made;
                result.Items.Add(item);
                undo.RememberCreated(done, result);
                status.Text = done + " finished: \"" + Path.GetFileName(made) + "\".  Ctrl+Z undoes it.";
            }
            else
            {
                status.Text = "";
                // A partly unpacked folder is new, so it can safely go to the Recycle Bin.
                if (Directory.Exists(made)) ShellOps.Recycle(new[] { made });
                Dialogs.Tell(Window, "That didn't work", problem);
            }
            pendingSelect = Path.GetFileName(made);
            Refresh();
            UpdateActions();
        }
        private bool zipping;

        private void Compress()
        {
            var paths = ChosenPaths();
            if (!InRealFolder || paths.Count == 0) return;
            string name = paths.Count == 1
                ? (Directory.Exists(paths[0]) ? Path.GetFileName(paths[0]) : Path.GetFileNameWithoutExtension(paths[0]))
                : "Compressed files";
            string made = Path.Combine(place.Path, ShellOps.FreeName(place.Path, name + ".zip", false, null));
            ZipWork("Zipping\u2026", "Zip", made, () => Zip.Create(paths, made));
        }

        private void Unzip()
        {
            var chosen = Selected();
            if (chosen.Count != 1 || !IsZip(chosen[0])) return;
            var entry = chosen[0];
            string made = Path.Combine(entry.Location, ShellOps.FreeName(entry.Location, Path.GetFileNameWithoutExtension(entry.Name), true, null));
            ZipWork("Unzipping\u2026", "Unzip", made, () => Zip.Extract(entry.FullPath, made));
        }

        // ---------- Your own pinned folders ----------

        private static string PinsFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Plain Files", "pins.txt"); }
        }

        private static List<string> LoadPins()
        {
            try { return File.Exists(PinsFile) ? File.ReadAllLines(PinsFile).Where(l => l.Trim().Length > 0).ToList() : new List<string>(); }
            catch (IOException) { return new List<string>(); }
            catch (UnauthorizedAccessException) { return new List<string>(); }
        }

        private bool IsPinned(string path)
        {
            return LoadPins().Concat(pinned.Select(p => p.Value)).Any(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        }

        private void SetPin(string path, bool pin)
        {
            var pins = LoadPins();
            pins.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (pin) pins.Add(path);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PinsFile));
                File.WriteAllLines(PinsFile, pins.ToArray());
                status.Text = pin ? "Pinned to Quick Access." : "Removed from Quick Access. The folder itself is untouched.";
            }
            catch (IOException) { status.Text = "Couldn't save your pinned folders."; }
            catch (UnauthorizedAccessException) { status.Text = "Couldn't save your pinned folders."; }
            BuildSidebar();
            UpdateSidebarSelection();
        }

        private void AddOwnPins()
        {
            foreach (var path in LoadPins())
            {
                if (!Directory.Exists(path)) continue;
                var image = new Image();
                image.Source = Icons.For(path, true, false);
                image.Width = image.Height = 24;
                var leaf = Path.GetFileName(path.TrimEnd('\\'));
                var button = SideButton(image, leaf.Length > 0 ? leaf : path, new Place(ViewKind.Folder, path), 32);
                button.ToolTip = path + "\nRight-click to unpin";
                var menu = new ContextMenu();
                string mine = path;
                MenuEntry(menu, "Unpin from Quick Access", "", true, () => SetPin(mine, false));
                button.ContextMenu = menu;
                DropTarget(button, path);
            }
        }

        // ---------- Recycle Bin and help ----------

        private void AddRecycleBin()
        {
            var row = new DockPanel();
            var icon = Glyph("\uE74D", 16);
            icon.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(icon);
            var label = new TextBlock();
            label.Text = "Recycle Bin";
            row.Children.Add(label);
            var button = new Button();
            button.Content = row;
            button.MinHeight = 30;
            button.Focusable = false;
            // It opens in File Explorer rather than being a view in this app.
            button.ToolTip = "See deleted files (opens in File Explorer)";
            button.SetResourceReference(FrameworkElement.StyleProperty, "SideItem");
            System.Windows.Automation.AutomationProperties.SetName(button, "Recycle Bin");
            button.Click += (s, e) => Process.Start("explorer.exe", "shell:RecycleBinFolder");
            sidebar.Children.Add(button);
        }

        private void ShowHelp()
        {
            Dialogs.Tell(Window, "Help",
                "Double-click opens a file or folder. Click once to preview it.\n\n" +
                "Drag files onto a folder to move them. Hold Ctrl while dropping to copy instead.\n\n" +
                "Right-click for more: Zip, Pin to Quick Access, Properties.\n\n" +
                "Ctrl+C  copy      Ctrl+X  cut      Ctrl+V  paste\n" +
                "Ctrl+Z  undo      F2  rename      Delete  to Recycle Bin\n" +
                "Backspace  up one folder      Ctrl+F  search\n" +
                "Ctrl+Shift+N  new folder      F5  refresh");
        }

        // ---------- Drag and drop ----------

        private Point dragStart;
        private bool dragReady;
        private FileEntry clickedInGroup;

        private FileEntry RowAt(object source)
        {
            var element = source as DependencyObject;
            var item = element == null ? null : ItemsControl.ContainerFromElement(list, element) as ListViewItem;
            return item == null ? null : (FileEntry)item.Content;
        }

        private void WireDragDrop()
        {
            list.PreviewMouseLeftButtonDown += (s, e) =>
            {
                var row = RowAt(e.OriginalSource);
                dragReady = row != null && !row.IsDrive;
                clickedInGroup = null;
                dragStart = e.GetPosition(list);
                // Keep a multi-selection intact so the whole group can be dragged.
                if (dragReady && e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None
                    && list.SelectedItems.Count > 1 && list.SelectedItems.Contains(row))
                {
                    clickedInGroup = row;
                    list.Focus();
                    e.Handled = true;
                }
            };
            list.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (clickedInGroup != null) list.SelectedItem = clickedInGroup;
                clickedInGroup = null;
                dragReady = false;
            };
            list.PreviewMouseMove += (s, e) =>
            {
                if (!dragReady || e.LeftButton != MouseButtonState.Pressed || busy) return;
                var now = e.GetPosition(list);
                if (Math.Abs(now.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
                    && Math.Abs(now.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                dragReady = false;
                clickedInGroup = null;
                var paths = ChosenPaths();
                if (paths.Count == 0) return;
                DragDrop.DoDragDrop(list, new DataObject(DataFormats.FileDrop, paths.ToArray()), DragDropEffects.Copy | DragDropEffects.Move);
            };

            list.AllowDrop = true;
            DragEventHandler over = (s, e) => Hover(e, TargetInList(e));
            list.DragEnter += over;
            list.DragOver += over;
            list.Drop += (s, e) => Dropped(e, TargetInList(e));
        }

        private string TargetInList(DragEventArgs e)
        {
            var row = RowAt(e.OriginalSource);
            if (row != null && row.IsFolder) return row.FullPath;
            return InRealFolder ? place.Path : null;
        }

        private void DropTarget(Button button, string folder)
        {
            button.AllowDrop = true;
            DragEventHandler over = (s, e) => Hover(e, folder);
            button.DragEnter += over;
            button.DragOver += over;
            button.Drop += (s, e) => Dropped(e, folder);
        }

        /// <summary>Same drive moves, another drive copies, as in Explorer. Ctrl copies, Shift moves.</summary>
        private static DragDropEffects EffectFor(DragEventArgs e, string target, out string[] paths)
        {
            paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (target == null || paths == null || paths.Length == 0) return DragDropEffects.None;
            if (paths.Any(p => ShellOps.IsSameOrInside(target, p))) return DragDropEffects.None;
            bool move = string.Equals(Path.GetPathRoot(paths[0]), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase);
            if ((e.KeyStates & DragDropKeyStates.ControlKey) != 0) move = false;
            else if ((e.KeyStates & DragDropKeyStates.ShiftKey) != 0) move = true;
            // Dropping something back where it already is does nothing.
            if (move && paths.All(p => string.Equals(Path.GetDirectoryName(p), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                return DragDropEffects.None;
            var wanted = move ? DragDropEffects.Move : DragDropEffects.Copy;
            return (e.AllowedEffects & wanted) != 0 ? wanted : DragDropEffects.None;
        }

        private void Hover(DragEventArgs e, string target)
        {
            string[] paths;
            e.Effects = EffectFor(e, target, out paths);
            e.Handled = true;
            if (e.Effects != DragDropEffects.None)
            {
                var leaf = Path.GetFileName(target.TrimEnd('\\'));
                status.Text = (e.Effects == DragDropEffects.Move ? "Move " : "Copy ") + Count(paths.Length) + " to " + (leaf.Length > 0 ? leaf : target);
            }
        }

        private void Dropped(DragEventArgs e, string target)
        {
            string[] paths;
            var effect = EffectFor(e, target, out paths);
            e.Handled = true;
            // We do the moving ourselves, so tell the source there is nothing left for it to delete.
            e.Effects = effect == DragDropEffects.Move ? DragDropEffects.None : effect;
            if (effect == DragDropEffects.None) return;
            var list_ = paths.ToList();
            bool move = effect == DragDropEffects.Move;
            // Let the drag finish before Windows shows any progress window.
            Window.Dispatcher.BeginInvoke(new Action(() => Transfer(list_, target, move)));
        }
    }
}
