using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PlainFiles
{
    // Toolbar, sidebar, breadcrumbs, events and the file actions.
    public partial class MainController
    {
        private Button backButton, forwardButton, upButton, newFolderButton, renameButton, copyButton, pasteButton,
            moveButton, unzipButton, deleteButton, undoButton, tidyButton, previewButton, hiddenButton, themeButton;
        private readonly List<KeyValuePair<Button, Place>> sideButtons = new List<KeyValuePair<Button, Place>>();

        // ---------- Building blocks ----------

        private static TextBlock Glyph(string code, double size)
        {
            var glyph = new TextBlock();
            glyph.Text = code;
            glyph.FontFamily = new FontFamily("Segoe MDL2 Assets");
            glyph.FontSize = size;
            glyph.VerticalAlignment = VerticalAlignment.Center;
            return glyph;
        }

        private static Button ToolButton(Panel panel, string glyph, string text, string tip, Action click)
        {
            var button = new Button();
            var content = new StackPanel();
            content.Orientation = Orientation.Horizontal;
            content.Children.Add(Glyph(glyph, 15));
            if (text != null)
            {
                var label = new TextBlock();
                label.Text = text;
                label.Margin = new Thickness(7, 0, 0, 0);
                content.Children.Add(label);
            }
            button.Content = content;
            button.ToolTip = tip;
            button.Focusable = false;
            button.Margin = new Thickness(1);
            button.SetResourceReference(FrameworkElement.StyleProperty, "Flat");
            ToolTipService.SetShowOnDisabled(button, true);
            System.Windows.Automation.AutomationProperties.SetName(button, text ?? tip);
            button.Click += (s, e) => click();
            panel.Children.Add(button);
            return button;
        }

        private static void Divider(Panel panel)
        {
            var line = new Border();
            line.Width = 1;
            line.Margin = new Thickness(6, 5, 6, 5);
            line.SetResourceReference(Border.BackgroundProperty, "Line");
            panel.Children.Add(line);
        }

        private void BuildToolbar()
        {
            var nav = Find<StackPanel>("NavButtons");
            backButton = ToolButton(nav, "\uE72B", null, "Back (Alt+Left)", Back);
            forwardButton = ToolButton(nav, "\uE72A", null, "Forward (Alt+Right)", Forward);
            upButton = ToolButton(nav, "\uE74A", "Up", "Up one folder (Backspace)", Up);

            var actions = Find<WrapPanel>("Actions");
            newFolderButton = ToolButton(actions, "\uE8F4", "New Folder", "Ctrl+Shift+N", NewFolder);
            renameButton = ToolButton(actions, "\uE8AC", "Rename", "F2", Rename);
            Divider(actions);
            copyButton = ToolButton(actions, "\uE8C8", "Copy", "Ctrl+C", () => Clip(false));
            pasteButton = ToolButton(actions, "\uE77F", "Paste", "Ctrl+V", Paste);
            moveButton = ToolButton(actions, "\uE8DE", "Move To\u2026", "Choose a folder to move into", MoveTo);
            unzipButton = ToolButton(actions, "\uE8B7", "Unzip", "Unpack this zip into a new folder", Unzip);
            Divider(actions);
            deleteButton = ToolButton(actions, "\uE74D", "Delete", "Move to the Recycle Bin (Delete)", Delete);
            undoButton = ToolButton(actions, "\uE7A7", "Undo", "Ctrl+Z", Undo);
            Divider(actions);
            tidyButton = ToolButton(actions, "\uE8CB", "Tidy Up Folder", "Sort loose files into subfolders. You see a preview first.", TidyUp);

            var views = Find<StackPanel>("ViewButtons");
            previewButton = ToolButton(views, "\uE8A1", "Preview", "Show or hide the preview pane (Alt+P)", () => SetPreview(!showPreview));
            hiddenButton = ToolButton(views, "\uE7B3", "Hidden", "Show or hide hidden files", () =>
            {
                showHidden = !showHidden;
                SetPressed(hiddenButton, showHidden);
                Refresh();
            });
            ToolButton(views, "\uE897", "Help", "How to do things", ShowHelp);
            themeButton = ToolButton(views, "\uE793", Theme.Dark ? "Light" : "Dark", "Switch between light and dark", () =>
            {
                Theme.Apply(!Theme.Dark);
                Theme.Save();
                Native.DarkTitleBar(Window, Theme.Dark);
                ((TextBlock)((StackPanel)themeButton.Content).Children[1]).Text = Theme.Dark ? "Light" : "Dark";
            });
        }

        private static void SetPressed(Button button, bool pressed)
        {
            if (pressed) button.SetResourceReference(Control.BackgroundProperty, "Selected");
            else button.ClearValue(Control.BackgroundProperty);
        }

        private void SetPreview(bool show)
        {
            if (!show && previewColumn.ActualWidth > 0) previewWidth = previewColumn.ActualWidth;
            showPreview = show;
            previewColumn.Width = new GridLength(show ? previewWidth : 0);
            previewColumn.MinWidth = show ? 220 : 0;
            previewHost.Visibility = previewSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            SetPressed(previewButton, show);
            UpdatePreview();
        }
        private double previewWidth = 290;

        private void UpdatePreview()
        {
            if (!showPreview) { preview.Clear(""); return; }
            var chosen = Selected();
            if (chosen.Count == 1) preview.Show(chosen[0]);
            else preview.Clear(chosen.Count == 0 ? "Click a file to see it here." : chosen.Count + " items selected");
        }

        // ---------- Sidebar ----------

        private void Heading(string text)
        {
            var block = new TextBlock();
            block.Text = text;
            block.FontSize = 12;
            block.FontWeight = FontWeights.SemiBold;
            block.Margin = new Thickness(10, 14, 0, 4);
            block.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            sidebar.Children.Add(block);
        }

        private Button SideButton(FrameworkElement icon, string text, Place target, double height)
        {
            var row = new DockPanel();
            icon.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(icon);
            var label = new TextBlock();
            label.Text = text;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(label);
            var button = new Button();
            button.Content = row;
            button.MinHeight = height;
            button.Focusable = false;
            button.SetResourceReference(FrameworkElement.StyleProperty, "SideItem");
            System.Windows.Automation.AutomationProperties.SetName(button, text);
            button.Click += (s, e) =>
            {
                // Clicking a place always leaves a search.
                search.Text = "";
                Go(target, true);
            };
            sidebar.Children.Add(button);
            sideButtons.Add(new KeyValuePair<Button, Place>(button, target));
            return button;
        }

        private void BuildSidebar()
        {
            sidebar.Children.Clear();
            sideButtons.Clear();
            Heading("Quick Access");
            foreach (var p in pinned)
            {
                var image = new Image();
                image.Source = Icons.For(p.Value, true, false);
                // The shell has a special icon for each of these, so ask for the real one.
                image.Source = Icons.For(p.Value, true, true);
                image.Width = image.Height = 24;
                DropTarget(SideButton(image, p.Key, new Place(ViewKind.Folder, p.Value), 32), p.Value);
            }
            AddOwnPins();

            Heading("Smart Categories");
            SideButton(Glyph("\uE823", 16), "Recent Files", new Place(ViewKind.Recent, null), 30);
            SideButton(Glyph("\uEB9F", 16), "Images & Photos", new Place(ViewKind.Images, null), 30);
            SideButton(Glyph("\uE8A5", 16), "PDFs & Docs", new Place(ViewKind.Documents, null), 30);
            SideButton(Glyph("\uE896", 16), "Installers", new Place(ViewKind.Installers, null), 30);
            SideButton(Glyph("\uE9D9", 16), "Large Files (>100 MB)", new Place(ViewKind.Large, null), 30);

            Heading("Drives");
            SideButton(Glyph("\uE7F4", 16), "This PC", new Place(ViewKind.ThisPc, null), 30);
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady) continue;
                long total = drive.TotalSize, free = drive.AvailableFreeSpace;
                double used = total > 0 ? 1.0 - (double)free / total : 0;
                var panel = new StackPanel();
                panel.Width = 170;
                var name = new TextBlock();
                name.Text = DriveName(drive);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                panel.Children.Add(name);
                var bar = new Grid();
                bar.Height = 7;
                bar.Margin = new Thickness(0, 4, 0, 3);
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(used, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - used, GridUnitType.Star) });
                var back = new Border();
                back.SetResourceReference(Border.BackgroundProperty, "Line");
                Grid.SetColumnSpan(back, 2);
                bar.Children.Add(back);
                var fill = new Border();
                fill.SetResourceReference(Border.BackgroundProperty, used > 0.9 ? "Warn" : "Accent");
                bar.Children.Add(fill);
                panel.Children.Add(bar);
                var note = new TextBlock();
                note.Text = Format.Size(free) + " free of " + Format.Size(total);
                note.FontSize = 12;
                note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                panel.Children.Add(note);

                var button = new Button();
                button.Content = panel;
                button.Focusable = false;
                button.SetResourceReference(FrameworkElement.StyleProperty, "SideItem");
                var target = new Place(ViewKind.Folder, drive.RootDirectory.FullName);
                button.Click += (s, e) => { search.Text = ""; Go(target, true); };
                sidebar.Children.Add(button);
                sideButtons.Add(new KeyValuePair<Button, Place>(button, target));
                DropTarget(button, target.Path);
            }
            AddRecycleBin();
        }

        private void UpdateSidebarSelection()
        {
            foreach (var pair in sideButtons) SetPressed(pair.Key, pair.Value.Same(place));
        }

        // ---------- Breadcrumbs and banner ----------

        private static string TitleOf(ViewKind kind)
        {
            if (kind == ViewKind.Recent) return "Recent Files";
            if (kind == ViewKind.Images) return "Images & Photos";
            if (kind == ViewKind.Documents) return "PDFs & Docs";
            if (kind == ViewKind.Installers) return "Installers";
            if (kind == ViewKind.Large) return "Large Files";
            return "This PC";
        }

        private void Crumb(string text, Place target)
        {
            if (crumbs.Children.Count > 0)
            {
                var arrow = Glyph("\uE76C", 9);
                arrow.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                crumbs.Children.Add(arrow);
            }
            var button = new Button();
            button.Content = text;
            button.Focusable = false;
            button.Padding = new Thickness(7, 3, 7, 3);
            button.Margin = new Thickness(0, 1, 0, 1);
            button.SetResourceReference(FrameworkElement.StyleProperty, "Flat");
            button.Click += (s, e) => { search.Text = ""; Go(target, true); };
            if (target.Kind == ViewKind.Folder) DropTarget(button, target.Path);
            crumbs.Children.Add(button);
        }

        private void UpdateBreadcrumbs()
        {
            HidePathBox();
            crumbs.Children.Clear();
            Crumb("This PC", new Place(ViewKind.ThisPc, null));
            if (place.Kind == ViewKind.Folder)
            {
                // Your own folders read as "This PC > Documents > School".
                var known = pinned.Where(p => ShellOps.IsSameOrInside(place.Path, p.Value)).OrderByDescending(p => p.Value.Length).ToList();
                string at, rest;
                if (known.Count > 0)
                {
                    at = known[0].Value.TrimEnd('\\');
                    Crumb(known[0].Key, new Place(ViewKind.Folder, known[0].Value));
                }
                else
                {
                    var root = Path.GetPathRoot(place.Path);
                    at = root.TrimEnd('\\');
                    Crumb(at, new Place(ViewKind.Folder, root));
                }
                rest = place.Path.Length > at.Length ? place.Path.Substring(at.Length) : "";
                foreach (var part in rest.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    at = at + "\\" + part;
                    Crumb(part, new Place(ViewKind.Folder, at));
                }
            }
            else if (place.Kind != ViewKind.ThisPc) Crumb(TitleOf(place.Kind), place);
            copyPath.IsEnabled = place.Kind == ViewKind.Folder;
            Window.Title = (place.Kind == ViewKind.Folder ? Path.GetFileName(place.Path.TrimEnd('\\')) : TitleOf(place.Kind)) + " - Plain Files";
            crumbScroll.UpdateLayout();
            crumbScroll.ScrollToRightEnd();
        }

        private void ShowPathBox()
        {
            pathBox.Text = place.Kind == ViewKind.Folder ? place.Path : "";
            pathBox.Visibility = Visibility.Visible;
            crumbScroll.Visibility = Visibility.Hidden;
            pathBox.Focus();
            pathBox.SelectAll();
        }

        private void HidePathBox()
        {
            pathBox.Visibility = Visibility.Collapsed;
            crumbScroll.Visibility = Visibility.Visible;
        }

        private void UpdateBanner()
        {
            bannerButtons.Children.Clear();
            string text = null;
            if (resultsFromPc)
                text = isLoading ? "Searching your whole PC. Results appear as they are found." : "Results from your whole PC.";
            else if (place.Kind == ViewKind.Recent)
            {
                text = "Files changed in your personal folders.";
                SetPressed(ToolButton(bannerButtons, "\uE787", "Today", "Changed today", () => { todayOnly = true; UpdateBanner(); Refresh(); }), todayOnly);
                SetPressed(ToolButton(bannerButtons, "\uE8BF", "This Week", "Changed in the last 7 days", () => { todayOnly = false; UpdateBanner(); Refresh(); }), !todayOnly);
            }
            else if (place.Kind == ViewKind.Large) text = "Files over 100 MB in your personal folders, biggest first.";
            else if (place.Kind != ViewKind.Folder && place.Kind != ViewKind.ThisPc)
                text = "Gathered from Desktop, Downloads, Documents, Pictures, Videos and Music. The files stay where they are.";
            bannerText.Text = text ?? "";
            banner.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            UpdateActions();
        }

        private bool InRealFolder { get { return place.Kind == ViewKind.Folder && !resultsFromPc; } }

        private void UpdateActions()
        {
            var chosen = Selected();
            bool items = chosen.Count > 0 && !chosen.Any(c => c.IsDrive);
            backButton.IsEnabled = backward.Count > 0;
            forwardButton.IsEnabled = forward.Count > 0;
            upButton.IsEnabled = place.Kind != ViewKind.ThisPc;
            newFolderButton.IsEnabled = pasteButton.IsEnabled = InRealFolder;
            tidyButton.IsEnabled = InRealFolder && Tidy.WhyNot(place.Path) == null;
            tidyButton.ToolTip = InRealFolder ? Tidy.WhyNot(place.Path) ?? "Sort loose files into subfolders. You see a preview first." : "Open a folder first, such as Downloads.";
            renameButton.IsEnabled = items && chosen.Count == 1;
            copyButton.IsEnabled = moveButton.IsEnabled = deleteButton.IsEnabled = items;
            unzipButton.Visibility = chosen.Count == 1 && IsZip(chosen[0]) ? Visibility.Visible : Visibility.Collapsed;
            undoButton.IsEnabled = undo.CanUndo;
            undoButton.ToolTip = undo.CanUndo ? "Undo: " + undo.NextDescription + " (Ctrl+Z)" : "Nothing to undo yet (Ctrl+Z)";
        }

        // ---------- Actions ----------

        /// <summary>Runs one disk change, then refreshes. Ignores a second request while one is running.</summary>
        private void Change(Action work)
        {
            if (busy) return;
            busy = true;
            // Let go of anything being previewed or measured before touching files.
            preview.Clear("");
            measuring.Cancel();
            try { work(); }
            catch (IOException e) { Dialogs.Tell(Window, "That didn't work", e.Message); }
            catch (UnauthorizedAccessException) { Dialogs.Tell(Window, "That didn't work", "Windows doesn't allow changes here."); }
            finally
            {
                busy = false;
                folderSizes.Clear();
                Refresh();
                UpdatePreview();
                UpdateActions();
            }
        }

        private bool Report(OpResult result, string done)
        {
            if (result.Error != null) { Dialogs.Tell(Window, "That didn't work", result.Error); return false; }
            status.Text = result.Items.Count == 0 ? "Nothing was changed." : done;
            return true;
        }

        private static string Count(int n) { return n == 1 ? "1 item" : n + " items"; }

        private void NewFolder()
        {
            if (!InRealFolder) return;
            string folder = place.Path;
            string name = Dialogs.AskName(Window, "New Folder", "Name for the new folder:", ShellOps.FreeName(folder, "New folder", true, null), false, "Create");
            if (name == null) return;
            if (File.Exists(Path.Combine(folder, name)) || Directory.Exists(Path.Combine(folder, name)))
            {
                Dialogs.Tell(Window, "That name is taken", "There is already something called \"" + name + "\" here.");
                return;
            }
            Change(() =>
            {
                var result = ShellOps.NewFolder(folder, name);
                undo.RememberCreated("New folder", result);
                Report(result, "Created the folder \"" + name + "\".");
            });
        }

        private void Rename()
        {
            var chosen = Selected();
            if (chosen.Count != 1 || chosen[0].IsDrive) return;
            var entry = chosen[0];
            string name = Dialogs.AskName(Window, "Rename", "New name for \"" + entry.Name + "\":", entry.Name, !entry.IsFolder, "Rename");
            if (name == null || name == entry.Name) return;
            string target = Path.Combine(entry.Location, name);
            if (!name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase) && (File.Exists(target) || Directory.Exists(target)))
            {
                Dialogs.Tell(Window, "That name is taken", "There is already something called \"" + name + "\" here.");
                return;
            }
            Change(() =>
            {
                var result = ShellOps.Rename(entry.FullPath, name);
                undo.RememberMove("Rename", result, null);
                Report(result, "Renamed to \"" + name + "\".");
            });
        }

        private List<string> ChosenPaths()
        {
            return Selected().Where(e => !e.IsDrive).Select(e => e.FullPath).ToList();
        }

        private void Clip(bool cut)
        {
            var paths = ChosenPaths();
            if (paths.Count == 0) return;
            var files = new StringCollection();
            files.AddRange(paths.ToArray());
            var data = new DataObject();
            data.SetFileDropList(files);
            // The same hint File Explorer uses to tell Cut from Copy.
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
            try
            {
                Clipboard.SetDataObject(data, true);
                status.Text = (cut ? "Cut " : "Copied ") + Count(paths.Count) + ". Open a folder and press Ctrl+V to paste.";
            }
            catch (System.Runtime.InteropServices.COMException) { status.Text = "The clipboard is busy. Try again."; }
        }

        private void Paste()
        {
            if (!InRealFolder) return;
            List<string> paths;
            bool move = false;
            try
            {
                if (!Clipboard.ContainsFileDropList()) { status.Text = "There are no copied files to paste."; return; }
                paths = Clipboard.GetFileDropList().Cast<string>().Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
                var effect = Clipboard.GetData("Preferred DropEffect") as MemoryStream;
                if (effect != null) move = (effect.ReadByte() & 2) != 0;
            }
            catch (System.Runtime.InteropServices.COMException) { status.Text = "The clipboard is busy. Try again."; return; }
            if (paths.Count == 0) return;
            Transfer(paths, place.Path, move);
            if (move) Clipboard.Clear();
        }

        private void MoveTo()
        {
            var paths = ChosenPaths();
            if (paths.Count == 0) return;
            string target = Native.PickFolder(ShellOps.Owner, "Move " + Count(paths.Count) + " to which folder?", "Move here",
                InRealFolder ? place.Path : home);
            if (target != null) Transfer(paths, target, true);
        }

        private void Transfer(List<string> paths, string target, bool move)
        {
            Change(() =>
            {
                var result = ShellOps.Transfer(paths, target, move);
                if (move) undo.RememberMove("Move", result, null);
                else undo.RememberCreated("Copy", result);
                Report(result, (move ? "Moved " : "Copied ") + Count(result.Items.Count) + " to " + target + ".  Ctrl+Z undoes it.");
            });
        }

        private void Delete()
        {
            var paths = ChosenPaths();
            if (paths.Count == 0) return;
            int index = list.SelectedIndex;
            Change(() =>
            {
                list.SelectedItems.Clear();
                var result = ShellOps.Recycle(paths);
                undo.RememberDelete(result);
                int kept = result.Items.Count(d => d.ResultItem != null);
                Report(result, kept == result.Items.Count
                    ? "Moved " + Count(kept) + " to the Recycle Bin.  Ctrl+Z brings " + (kept == 1 ? "it" : "them") + " back."
                    : "Deleted " + Count(result.Items.Count) + ". Some were too big for the Recycle Bin and can't be undone.");
            });
        }

        private void Undo()
        {
            if (!undo.CanUndo) { status.Text = "There is nothing to undo."; return; }
            Change(() =>
            {
                string what;
                string problem = undo.Undo(out what);
                if (problem != null) Dialogs.Tell(Window, "Undo", problem);
                else status.Text = "Undone: " + what + ".";
            });
        }

        public Window BuildTidyWindow()
        {
            return Dialogs.TidyWindow(Window, place.Path, Tidy.Plan(place.Path), new List<TidyGroup>());
        }

        private void TidyUp()
        {
            if (!InRealFolder) return;
            string folder = place.Path;
            string why = Tidy.WhyNot(folder);
            if (why != null) { Dialogs.Tell(Window, "Tidy Up", why); return; }
            var plan = Tidy.Plan(folder);
            if (plan.Count == 0) { Dialogs.Tell(Window, "Tidy Up", "There are no loose files here that need sorting."); return; }
            var chosen = new List<TidyGroup>();
            if (Dialogs.TidyWindow(Window, folder, plan, chosen).ShowDialog() != true) return;
            Change(() =>
            {
                var created = new List<string>();
                var result = Tidy.Apply(folder, chosen, created);
                undo.RememberMove("Tidy Up of", result, created);
                Report(result, "Tidied " + Count(result.Items.Count) + ".  Ctrl+Z puts everything back.");
            });
        }

        private void Open(FileEntry entry)
        {
            if (entry.IsFolder) { search.Text = ""; Go(new Place(ViewKind.Folder, entry.FullPath), true); return; }
            try
            {
                var start = new ProcessStartInfo(entry.FullPath);
                start.UseShellExecute = true;
                start.WorkingDirectory = entry.Location;
                Process.Start(start);
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                if (e.NativeErrorCode != 1223) Dialogs.Tell(Window, "Couldn't open it", e.Message);
            }
        }

        private void CopyText(string text)
        {
            try { Clipboard.SetText(text); status.Text = "Copied: " + text; }
            catch (System.Runtime.InteropServices.COMException) { status.Text = "The clipboard is busy. Try again."; }
        }

        // ---------- Events ----------

        private void MenuEntry(ContextMenu menu, string text, string keys, bool enabled, Action click)
        {
            var item = new MenuItem();
            item.Header = text;
            item.InputGestureText = keys;
            item.IsEnabled = enabled;
            item.Click += (s, e) => click();
            menu.Items.Add(item);
        }

        private ContextMenu BuildMenu()
        {
            var menu = new ContextMenu();
            var chosen = Selected();
            if (chosen.Count == 0)
            {
                MenuEntry(menu, "New Folder", "Ctrl+Shift+N", InRealFolder, NewFolder);
                MenuEntry(menu, "Paste", "Ctrl+V", InRealFolder, Paste);
                if (InRealFolder && !IsPinned(place.Path)) MenuEntry(menu, "Pin this folder to Quick Access", "", true, () => SetPin(place.Path, true));
                MenuEntry(menu, "Refresh", "F5", true, Refresh);
                return menu;
            }
            var first = chosen[0];
            bool items = !chosen.Any(c => c.IsDrive);
            MenuEntry(menu, "Open", "Enter", true, () => Open(first));
            if (!InRealFolder && items)
                MenuEntry(menu, "Go to its folder", "", true, () =>
                {
                    search.Text = "";
                    Go(new Place(ViewKind.Folder, first.Location), true);
                    pendingSelect = first.Name;
                });
            MenuEntry(menu, "Cut", "Ctrl+X", items, () => Clip(true));
            MenuEntry(menu, "Copy", "Ctrl+C", items, () => Clip(false));
            MenuEntry(menu, "Rename", "F2", items && chosen.Count == 1, Rename);
            MenuEntry(menu, "Move To\u2026", "", items, MoveTo);
            MenuEntry(menu, "Delete (to Recycle Bin)", "Del", items, Delete);
            if (items && InRealFolder) MenuEntry(menu, "Compress to ZIP", "", true, Compress);
            if (chosen.Count == 1 && IsZip(first)) MenuEntry(menu, "Unzip", "", true, Unzip);
            if (chosen.Count == 1 && first.IsFolder && items && !IsPinned(first.FullPath)) MenuEntry(menu, "Pin to Quick Access", "", true, () => SetPin(first.FullPath, true));
            MenuEntry(menu, "Copy path as text", "", true, () => CopyText(first.FullPath));
            MenuEntry(menu, "Properties", "", chosen.Count == 1, () => Native.Properties(first.FullPath, ShellOps.Owner));
            return menu;
        }
        private string pendingSelect;

        private void WireEvents()
        {
            searchDelay.Interval = TimeSpan.FromMilliseconds(350);
            searchDelay.Tick += (s, e) => { searchDelay.Stop(); SearchPc(); };
            changeDelay.Interval = TimeSpan.FromMilliseconds(700);
            changeDelay.Tick += (s, e) =>
            {
                changeDelay.Stop();
                if (!busy && !resultsFromPc) { folderSizes.Clear(); Load(); }
            };

            search.TextChanged += (s, e) => SearchChanged();
            searchClear.Click += (s, e) => { search.Text = ""; search.Focus(); };
            entirePc.Checked += (s, e) => { SearchChanged(); search.Focus(); };
            entirePc.Unchecked += (s, e) => SearchChanged();
            copyPath.Click += (s, e) => CopyText(place.Path);

            list.SelectionChanged += (s, e) => { UpdateCounts(); UpdateActions(); UpdatePreview(); };
            rowsWatch();
            list.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var header = e.OriginalSource as GridViewColumnHeader;
                if (header == null || header.Tag == null || place.Kind == ViewKind.ThisPc) return;
                string key = (string)header.Tag;
                sortDown = sortBy == key ? !sortDown : key == "Size" || key == "Modified";
                sortBy = key;
                ShowRows();
            }));
            list.MouseDoubleClick += (s, e) =>
            {
                var item = ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) as ListViewItem;
                if (item != null && e.ChangedButton == MouseButton.Left) Open((FileEntry)item.Content);
            };
            list.PreviewMouseDown += (s, e) =>
            {
                // Clicking blank space clears the selection, as in Explorer.
                var source = e.OriginalSource as DependencyObject;
                if (source is ScrollViewer) list.SelectedItems.Clear();
            };
            WireDragDrop();
            list.ContextMenu = new ContextMenu();
            list.ContextMenuOpening += (s, e) =>
            {
                e.Handled = true;
                var menu = BuildMenu();
                menu.PlacementTarget = list;
                menu.Placement = e.CursorLeft < 0 ? PlacementMode.Center : PlacementMode.MousePoint;
                menu.IsOpen = true;
            };

            crumbs.MouseLeftButtonDown += (s, e) => ShowPathBox();
            pathBox.LostKeyboardFocus += (s, e) => HidePathBox();
            pathBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { HidePathBox(); list.Focus(); e.Handled = true; }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                string typed = Environment.ExpandEnvironmentVariables(pathBox.Text.Trim().Trim('"'));
                if (typed.Length > 2 && Path.IsPathRooted(typed) && Directory.Exists(typed))
                {
                    search.Text = "";
                    Go(new Place(ViewKind.Folder, Path.GetFullPath(typed)), true);
                    list.Focus();
                }
                else status.Text = "That folder wasn't found.";
            };

            Window.PreviewKeyDown += OnKey;
            Window.PreviewMouseDown += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.XButton1) Back();
                if (e.ChangedButton == MouseButton.XButton2) Forward();
            };
            Window.Closing += (s, e) =>
            {
                if (!zipping) return;
                e.Cancel = true;
                status.Text = "Still zipping or unzipping. You can close the app when it finishes.";
            };
            Window.Closed += (s, e) =>
            {
                loading.Cancel();
                searching.Cancel();
                measuring.Cancel();
                if (watcher != null) watcher.Dispose();
                preview.Clear("");
            };
        }

        /// <summary>Selects the file asked for by "Go to its folder" once the list has loaded.</summary>
        private void rowsWatch()
        {
            System.ComponentModel.DependencyPropertyDescriptor
                .FromProperty(ItemsControl.ItemsSourceProperty, typeof(ListView))
                .AddValueChanged(list, (s, e) =>
                {
                    if (pendingSelect == null || isLoading) return;
                    string name = pendingSelect;
                    pendingSelect = null;
                    Window.Dispatcher.BeginInvoke(new Action(() => SelectByName(name)));
                });
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            bool ctrl = mods == ModifierKeys.Control, alt = mods == ModifierKeys.Alt, plain = mods == ModifierKeys.None;

            if (ctrl && (key == Key.F || key == Key.E)) { search.Focus(); search.SelectAll(); }
            else if ((ctrl && key == Key.L) || (alt && key == Key.D)) ShowPathBox();
            else if (key == Key.F5) Refresh();
            else if (alt && key == Key.Left) Back();
            else if (alt && key == Key.Right) Forward();
            else if (alt && key == Key.Up) Up();
            else if (alt && key == Key.P) SetPreview(!showPreview);
            else if (search.IsKeyboardFocusWithin && key == Key.Escape) { search.Text = ""; list.Focus(); }
            else if (search.IsKeyboardFocusWithin && (key == Key.Down || key == Key.Enter) && rows.Count > 0)
            {
                list.SelectedIndex = 0;
                list.UpdateLayout();
                var first = list.ItemContainerGenerator.ContainerFromIndex(0) as ListViewItem;
                if (first != null) first.Focus();
            }
            // While typing in a box, the keys below belong to the box.
            else if (Keyboard.FocusedElement is TextBox) return;
            else if (ctrl && key == Key.C) Clip(false);
            else if (ctrl && key == Key.X) Clip(true);
            else if (ctrl && key == Key.V) Paste();
            else if (ctrl && key == Key.Z) Undo();
            else if (ctrl && key == Key.A) list.SelectAll();
            else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.N) NewFolder();
            else if (plain && key == Key.F2) Rename();
            else if (key == Key.Delete) Delete(); // Shift+Delete recycles too: nothing is destroyed by accident.
            else if (plain && key == Key.Back) Up();
            else if (plain && key == Key.Enter && list.SelectedItem != null && list.IsKeyboardFocusWithin) Open((FileEntry)list.SelectedItem);
            else return;
            e.Handled = true;
        }
    }
}
