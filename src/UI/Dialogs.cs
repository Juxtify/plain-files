using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace PlainFiles
{
    public static class Dialogs
    {
        private static Window Shell(Window owner, string title, double width)
        {
            var window = new Window();
            window.Title = title;
            window.Owner = owner.IsVisible ? owner : null;
            window.Width = width;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            window.FontFamily = owner.FontFamily;
            window.FontSize = owner.FontSize;
            window.SetResourceReference(Control.BackgroundProperty, "Pane");
            window.SetResourceReference(Control.ForegroundProperty, "Text");
            window.SourceInitialized += (s, e) => Native.DarkTitleBar(window, Theme.Dark);
            return window;
        }

        private static Button MakeButton(string text)
        {
            var button = new Button();
            button.Content = text;
            button.Margin = new Thickness(8, 0, 0, 0);
            button.SetResourceReference(FrameworkElement.StyleProperty, "Push");
            return button;
        }

        private static StackPanel Buttons(Window window, string ok, string cancel, out Button okButton)
        {
            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Right;
            row.Margin = new Thickness(0, 16, 0, 0);
            okButton = MakeButton(ok);
            okButton.IsDefault = true;
            okButton.Click += (s, e) => window.DialogResult = true;
            row.Children.Add(okButton);
            if (cancel != null)
            {
                var button = MakeButton(cancel);
                button.IsCancel = true;
                row.Children.Add(button);
            }
            return row;
        }

        private static TextBlock Label(string text)
        {
            var block = new TextBlock();
            block.Text = text;
            block.TextWrapping = TextWrapping.Wrap;
            return block;
        }

        public static void Tell(Window owner, string title, string message)
        {
            var window = Shell(owner, title, 420);
            var panel = new StackPanel();
            panel.Margin = new Thickness(18);
            panel.Children.Add(Label(message));
            Button ok;
            panel.Children.Add(Buttons(window, "OK", null, out ok));
            ok.IsCancel = true;
            window.Content = panel;
            window.ShowDialog();
        }

        /// <summary>Asks for a file or folder name. Returns null when cancelled.</summary>
        public static string AskName(Window owner, string title, string prompt, string initial, bool selectStemOnly, string okText)
        {
            var window = Shell(owner, title, 440);
            var panel = new StackPanel();
            panel.Margin = new Thickness(18);
            panel.Children.Add(Label(prompt));
            var box = new TextBox();
            box.Text = initial;
            box.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(box);
            var warning = Label("");
            warning.Margin = new Thickness(0, 6, 0, 0);
            warning.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            panel.Children.Add(warning);
            Button ok;
            panel.Children.Add(Buttons(window, okText, "Cancel", out ok));

            Action validate = () =>
            {
                string name = box.Text.Trim();
                bool bad = name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;
                ok.IsEnabled = name.Length > 0 && name != "." && name != ".." && !bad;
                if (bad) warning.Text = "Names can't use these characters:  \\ / : * ? \" < > |";
                else if (selectStemOnly && !string.Equals(Path.GetExtension(name), Path.GetExtension(initial), StringComparison.OrdinalIgnoreCase))
                    warning.Text = "Changing the ending \"" + Path.GetExtension(initial) + "\" may stop this file from opening.";
                else warning.Text = "";
            };
            box.TextChanged += (s, e) => validate();
            window.Loaded += (s, e) =>
            {
                box.Focus();
                int stem = selectStemOnly ? Path.GetFileNameWithoutExtension(initial).Length : initial.Length;
                box.Select(0, stem > 0 ? stem : initial.Length);
                validate();
            };
            window.Content = panel;
            return window.ShowDialog() == true ? box.Text.Trim() : null;
        }

        /// <summary>Shows exactly what Tidy Up would move. Returns the ticked groups, or null when cancelled.</summary>
        public static Window TidyWindow(Window owner, string folder, List<TidyGroup> groups, List<TidyGroup> chosen)
        {
            var window = Shell(owner, "Tidy Up Folder", 500);
            var panel = new StackPanel();
            panel.Margin = new Thickness(18);
            panel.Children.Add(Label("Here is how \"" + Path.GetFileName(folder.TrimEnd('\\')) + "\" would be sorted. Nothing moves until you press Move, and you can undo it afterwards (Ctrl+Z)."));

            var list = new StackPanel();
            var boxes = new List<CheckBox>();
            foreach (var group in groups)
            {
                var box = new CheckBox();
                box.IsChecked = true;
                box.Tag = group;
                box.Margin = new Thickness(0, 10, 0, 3);
                box.FontWeight = FontWeights.SemiBold;
                box.Content = group.Files.Count + (group.Files.Count == 1 ? " file" : " files") + "  \u2192  " + group.FolderName;
                boxes.Add(box);
                list.Children.Add(box);
                for (int i = 0; i < group.Files.Count && i < 100; i++)
                {
                    var line = Label(Path.GetFileName(group.Files[i]));
                    line.TextWrapping = TextWrapping.NoWrap;
                    line.TextTrimming = TextTrimming.CharacterEllipsis;
                    line.Margin = new Thickness(22, 1, 0, 1);
                    line.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                    list.Children.Add(line);
                }
                if (group.Files.Count > 100)
                {
                    var more = Label("and " + (group.Files.Count - 100) + " more");
                    more.Margin = new Thickness(22, 1, 0, 1);
                    list.Children.Add(more);
                }
            }
            var scroll = new ScrollViewer();
            scroll.Content = list;
            scroll.MaxHeight = 360;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(scroll);

            Button ok;
            panel.Children.Add(Buttons(window, "Move files", "Cancel", out ok));
            // Moving files should take a deliberate click, not a stray Enter.
            ok.IsDefault = false;
            Action count = () =>
            {
                chosen.Clear();
                int files = 0;
                foreach (var box in boxes)
                    if (box.IsChecked == true) { chosen.Add((TidyGroup)box.Tag); files += ((TidyGroup)box.Tag).Files.Count; }
                ok.Content = "Move " + files + (files == 1 ? " file" : " files");
                ok.IsEnabled = files > 0;
            };
            foreach (var box in boxes) { box.Checked += (s, e) => count(); box.Unchecked += (s, e) => count(); }
            count();
            window.Content = panel;
            return window;
        }
    }
}
