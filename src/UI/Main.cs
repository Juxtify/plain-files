using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace PlainFiles
{
    public enum ViewKind { ThisPc, Folder, Recent, Images, Documents, Installers, Large }

    public class Place
    {
        public ViewKind Kind;
        public string Path;
        public Place(ViewKind kind, string path) { Kind = kind; Path = path; }
        public bool Same(Place other)
        {
            return other != null && Kind == other.Kind && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Holds an icon next to the entry so the core stays free of WPF.</summary>
    public class IconConverter : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture)
        {
            var entry = value as FileEntry;
            return entry == null ? null : Icons.For(entry.FullPath, entry.IsFolder, entry.IsDrive);
        }
        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) { return null; }
    }

    public partial class MainController
    {
        public readonly Window Window;

        private readonly ListView list;
        private readonly TextBox search, pathBox;
        private readonly CheckBox entirePc;
        private readonly StackPanel crumbs, sidebar, bannerButtons;
        private readonly ScrollViewer crumbScroll;
        private readonly TextBlock status, count, empty, bannerText, searchHint;
        private readonly Border banner, previewHost;
        private readonly ColumnDefinition previewColumn;
        private readonly GridSplitter previewSplitter;
        private readonly Button searchClear, copyPath;
        private readonly PreviewPane preview = new PreviewPane();
        private readonly UndoStack undo = new UndoStack();

        private Place place;
        private readonly Stack<Place> backward = new Stack<Place>(), forward = new Stack<Place>();
        private List<FileEntry> loaded = new List<FileEntry>();   // everything in the current view
        private ObservableCollection<FileEntry> rows = new ObservableCollection<FileEntry>();
        private CancellationTokenSource loading = new CancellationTokenSource();
        private CancellationTokenSource searching = new CancellationTokenSource();
        private CancellationTokenSource measuring = new CancellationTokenSource();
        private readonly Dictionary<string, KeyValuePair<long, bool>> folderSizes = new Dictionary<string, KeyValuePair<long, bool>>(StringComparer.OrdinalIgnoreCase);
        private bool showHidden, todayOnly, showPreview = true, busy, isLoading, resultsFromPc;
        private string sortBy = "Name";
        private bool sortDown;
        private readonly DispatcherTimer searchDelay = new DispatcherTimer();
        private readonly DispatcherTimer changeDelay = new DispatcherTimer();
        private FileSystemWatcher watcher;
        private GridViewColumn locationColumn;

        private readonly string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        private readonly List<KeyValuePair<string, string>> pinned = new List<KeyValuePair<string, string>>();

        public MainController(string startFolder)
        {
            Window = Program.LoadXaml<Window>("MainWindow.xaml");
            list = Find<ListView>("FileList");
            search = Find<TextBox>("Search");
            pathBox = Find<TextBox>("PathBox");
            entirePc = Find<CheckBox>("EntirePc");
            crumbs = Find<StackPanel>("Crumbs");
            crumbScroll = Find<ScrollViewer>("CrumbScroll");
            sidebar = Find<StackPanel>("Sidebar");
            status = Find<TextBlock>("StatusText");
            count = Find<TextBlock>("CountText");
            empty = Find<TextBlock>("EmptyText");
            banner = Find<Border>("Banner");
            bannerText = Find<TextBlock>("BannerText");
            bannerButtons = Find<StackPanel>("BannerButtons");
            searchHint = Find<TextBlock>("SearchHint");
            searchClear = Find<Button>("SearchClear");
            copyPath = Find<Button>("CopyPath");
            previewHost = Find<Border>("PreviewHost");
            previewColumn = (ColumnDefinition)Window.FindName("PreviewColumn");
            previewSplitter = Find<GridSplitter>("PreviewSplitter");
            previewHost.Child = preview;

            AddPinned("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddPinned("Downloads", Native.Downloads());
            AddPinned("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddPinned("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            AddPinned("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            AddPinned("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));

            BuildList();
            BuildToolbar();
            BuildSidebar();
            WireEvents();
            SetPreview(true);

            string start = startFolder ?? (pinned.Count > 1 ? pinned[1].Value : home);
            Go(new Place(ViewKind.Folder, start), false);

            Window.SourceInitialized += (s, e) =>
            {
                ShellOps.Owner = new WindowInteropHelper(Window).Handle;
                Native.DarkTitleBar(Window, Theme.Dark);
            };
            Window.Loaded += (s, e) => list.Focus();
        }

        private T Find<T>(string name) where T : class { return Window.FindName(name) as T; }

        private void AddPinned(string label, string path)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) pinned.Add(new KeyValuePair<string, string>(label, path));
        }

        // ---------- File list ----------

        private void BuildList()
        {
            Window.Resources["EntryIcon"] = new IconConverter();
            var view = new GridView();
            view.AllowsColumnReorder = false;

            var nameTemplate = (DataTemplate)System.Windows.Markup.XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:p='clr-namespace:PlainFiles;assembly=PlainFiles'>" +
                "<DataTemplate.Resources><p:IconConverter x:Key='icon' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'/></DataTemplate.Resources>" +
                "<DockPanel><Image Source='{Binding Converter={StaticResource icon}}' Width='20' Height='20' Margin='2,0,8,0' RenderOptions.BitmapScalingMode='HighQuality'/>" +
                "<TextBlock Text='{Binding Name}' VerticalAlignment='Center' TextTrimming='CharacterEllipsis' ToolTip='{Binding FullPath}'/></DockPanel></DataTemplate>");

            view.Columns.Add(Column("Name", "Name", 300, nameTemplate));
            view.Columns.Add(Column("What It Is", "Kind", 165, Cell("Kind", "Left")));
            view.Columns.Add(Column("Modified", "Modified", 165, Cell("ModifiedText", "Left")));
            view.Columns.Add(Column("Size", "Size", 100, Cell("SizeText", "Right")));
            locationColumn = Column("Where", "Location", 300, Cell("Location", "Left"));
            list.View = view;
            list.ItemsSource = rows;
            // Name takes whatever room the other columns leave, so Size stays on screen.
            list.SizeChanged += (s, e) =>
            {
                double others = view.Columns.Skip(1).Where(c => c != locationColumn).Sum(c => c.Width);
                view.Columns[0].Width = Math.Max(190, list.ActualWidth - others - 24);
            };
        }

        private static DataTemplate Cell(string property, string align)
        {
            return (DataTemplate)System.Windows.Markup.XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                "<TextBlock Text='{Binding " + property + "}' HorizontalAlignment='" + align + "' TextTrimming='CharacterEllipsis' Margin='2,0,6,0' Foreground='{DynamicResource Muted}'/></DataTemplate>");
        }

        private static GridViewColumn Column(string title, string key, double width, DataTemplate template)
        {
            var column = new GridViewColumn();
            var header = new GridViewColumnHeader();
            header.Content = title;
            header.Tag = key;
            column.Header = header;
            column.Width = width;
            column.CellTemplate = template;
            return column;
        }

        private IEnumerable<FileEntry> Sorted(IEnumerable<FileEntry> items)
        {
            Func<FileEntry, object> key;
            switch (sortBy)
            {
                case "Kind": key = e => e.Kind; break;
                case "Modified": key = e => e.Modified; break;
                case "Size": key = e => e.Size; break;
                case "Location": key = e => e.Location; break;
                default: key = null; break;
            }
            var folders = items.OrderByDescending(e => e.IsFolder);
            if (key == null)
                return sortDown ? folders.ThenByDescending(e => e.Name, NaturalOrder.Instance) : folders.ThenBy(e => e.Name, NaturalOrder.Instance);
            var sorted = sortDown ? folders.ThenByDescending(key) : folders.ThenBy(key);
            return sorted.ThenBy(e => e.Name, NaturalOrder.Instance);
        }

        private void ShowRows()
        {
            var selected = new HashSet<string>(Selected().Select(e => e.FullPath), StringComparer.OrdinalIgnoreCase);
            IEnumerable<FileEntry> items = loaded;
            string text = search.Text.Trim();
            if (text.Length > 0 && !resultsFromPc)
                items = items.Where(e => e.Name.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0);
            rows = new ObservableCollection<FileEntry>(place.Kind == ViewKind.ThisPc ? items : Sorted(items));
            list.ItemsSource = rows;
            foreach (var row in rows)
                if (selected.Contains(row.FullPath)) list.SelectedItems.Add(row);
            UpdateCounts();
        }

        private void UpdateCounts()
        {
            var chosen = Selected();
            string text = rows.Count == 1 ? "1 item" : rows.Count + " items";
            if (chosen.Count > 0)
            {
                text = chosen.Count + " selected of " + text;
                long bytes = chosen.Where(e => e.Size > 0 && !e.IsDrive).Sum(e => e.Size);
                if (bytes > 0) text += "  (" + Format.Size(bytes) + ")";
            }
            count.Text = text;

            if (rows.Count > 0) empty.Text = "";
            else if (isLoading) empty.Text = resultsFromPc ? "Searching your PC\u2026" : "Looking\u2026";
            else if (search.Text.Trim().Length > 0)
                empty.Text = resultsFromPc ? "Nothing on this PC has that in its name." : "No names here contain that.\nTick \"Search entire PC\" to look everywhere.";
            else empty.Text = place.Kind == ViewKind.Folder ? "This folder is empty." : "Nothing found.";
        }

        private List<FileEntry> Selected() { return list.SelectedItems.Cast<FileEntry>().ToList(); }

        public void SelectByName(string name)
        {
            var row = rows.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (row != null) { list.SelectedItem = row; list.ScrollIntoView(row); }
        }

        public void SetSearch(string text) { search.Text = text; }

        // ---------- Navigation ----------

        private void Go(Place next, bool remember)
        {
            if (remember && place != null && !place.Same(next)) { backward.Push(place); forward.Clear(); }
            bool moved = place == null || !place.Same(next);
            place = next;
            if (moved)
            {
                folderSizes.Clear();
                search.Text = "";
                status.Text = "";
                sortBy = next.Kind == ViewKind.Large ? "Size" : next.Kind == ViewKind.Folder || next.Kind == ViewKind.ThisPc ? "Name" : "Modified";
                sortDown = next.Kind != ViewKind.Folder && next.Kind != ViewKind.ThisPc;
                list.SelectedItems.Clear();
                preview.Clear("Click a file to see it here.");
            }
            var view = (GridView)list.View;
            bool wantLocation = next.Kind != ViewKind.Folder && next.Kind != ViewKind.ThisPc;
            if (wantLocation && !view.Columns.Contains(locationColumn)) view.Columns.Add(locationColumn);
            if (!wantLocation) view.Columns.Remove(locationColumn);
            UpdateBreadcrumbs();
            UpdateSidebarSelection();
            UpdateBanner();
            Watch();
            Load();
        }

        private void Back() { if (backward.Count > 0) { forward.Push(place); Go(backward.Pop(), false); } }
        private void Forward() { if (forward.Count > 0) { backward.Push(place); Go(forward.Pop(), false); } }

        private void Up()
        {
            if (place.Kind == ViewKind.ThisPc) return;
            var parent = place.Kind == ViewKind.Folder ? Directory.GetParent(place.Path) : null;
            var from = place.Path;
            Go(parent == null ? new Place(ViewKind.ThisPc, null) : new Place(ViewKind.Folder, parent.FullName), true);
            var row = rows.FirstOrDefault(r => r.FullPath.Equals(from, StringComparison.OrdinalIgnoreCase));
            if (row != null) list.SelectedItem = row;
        }

        private void Refresh()
        {
            folderSizes.Clear();
            BuildSidebar();
            UpdateSidebarSelection();
            if (resultsFromPc) SearchPc(); else Load();
        }

        private string[] UserFolders()
        {
            return pinned.Select(p => p.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private async void Load()
        {
            loading.Cancel();
            searching.Cancel();
            measuring.Cancel();
            loading = new CancellationTokenSource();
            var cancel = loading.Token;
            var target = place;
            bool hidden = showHidden, today = todayOnly;
            var roots = UserFolders();
            resultsFromPc = false;
            isLoading = true;

            // A refresh of the same view keeps the old rows until the new ones arrive.
            if (loaded.Count > 0 && !string.Equals(loadedKey, PlaceKey(target), StringComparison.OrdinalIgnoreCase)) loaded = new List<FileEntry>();
            ShowRows();

            string problem = null;
            List<FileEntry> found;
            try
            {
                found = await Task.Run(() => Collect(target, roots, hidden, today, cancel, out problem), cancel);
            }
            catch (OperationCanceledException) { return; }
            if (cancel.IsCancellationRequested) return;

            isLoading = false;
            loaded = found;
            loadedKey = PlaceKey(target);
            ShowRows();
            if (problem != null) { empty.Text = problem; status.Text = problem; }
            MeasureFolders();
        }

        private string loadedKey;
        private static string PlaceKey(Place p) { return p.Kind + "|" + p.Path; }

        private static List<FileEntry> Collect(Place target, string[] roots, bool hidden, bool todayOnly, CancellationToken cancel, out string problem)
        {
            problem = null;
            var result = new List<FileEntry>();
            if (target.Kind == ViewKind.ThisPc)
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady) continue;
                    var e = new FileEntry();
                    e.FullPath = drive.RootDirectory.FullName;
                    e.Name = DriveName(drive);
                    e.IsFolder = true;
                    e.IsDrive = true;
                    e.SizeNote = Format.Size(drive.AvailableFreeSpace) + " free of " + Format.Size(drive.TotalSize);
                    result.Add(e);
                }
                return result;
            }
            if (target.Kind == ViewKind.Folder)
            {
                var items = new List<Enumerator.Item>();
                if (!Directory.Exists(target.Path)) problem = "This folder isn't there any more.";
                else if (!Enumerator.TryList(target.Path, items)) problem = "Windows doesn't allow you to look inside this folder.";
                foreach (var item in items)
                    if (hidden || !(item.IsHidden || item.IsSystem)) result.Add(item.ToEntry());
                return result;
            }

            DateTime since = todayOnly ? DateTime.Today : DateTime.Today.AddDays(-6);
            Enumerator.Walk(roots, hidden, cancel, item =>
            {
                if (item.IsFolder) return true;
                bool match = false;
                string ext = Path.GetExtension(item.Name);
                if (target.Kind == ViewKind.Recent) match = item.Modified >= since;
                else if (target.Kind == ViewKind.Images) match = FileKinds.Images.Contains(ext);
                else if (target.Kind == ViewKind.Documents) match = FileKinds.Documents.Contains(ext);
                else if (target.Kind == ViewKind.Installers) match = FileKinds.Installers.Contains(ext);
                else if (target.Kind == ViewKind.Large) match = item.Size > 100L * 1024 * 1024;
                if (match) result.Add(item.ToEntry());
                return result.Count < 20000;
            });
            if (result.Count >= 20000) problem = "Showing the first 20,000 matches.";
            return result;
        }

        private static string DriveName(DriveInfo drive)
        {
            string label = "";
            try { label = drive.VolumeLabel; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (label.Length == 0) label = drive.DriveType == DriveType.Removable ? "USB Drive" : drive.DriveType == DriveType.Network ? "Network Drive" : "Local Disk";
            return label + " (" + drive.Name.TrimEnd('\\') + ")";
        }

        private async void MeasureFolders()
        {
            measuring.Cancel();
            measuring = new CancellationTokenSource();
            var cancel = measuring.Token;
            if (place.Kind != ViewKind.Folder && !resultsFromPc) return;
            var folders = loaded.Where(e => e.IsFolder && !e.IsDrive).ToList();
            var waiting = new List<FileEntry>();
            foreach (var f in folders)
            {
                KeyValuePair<long, bool> known;
                if (folderSizes.TryGetValue(f.FullPath, out known)) { f.SizePartial = known.Value; f.Size = known.Key; }
                else waiting.Add(f);
            }
            var dispatcher = Window.Dispatcher;
            try
            {
                await Task.Run(() =>
                {
                    var options = new ParallelOptions();
                    options.MaxDegreeOfParallelism = 3;
                    options.CancellationToken = cancel;
                    Parallel.ForEach(waiting, options, folder =>
                    {
                        var attributes = (FileAttributes)0;
                        try { attributes = File.GetAttributes(folder.FullPath); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                        catch (ArgumentException) { }
                        bool partial = false;
                        long size = 0;
                        bool link = (attributes & FileAttributes.ReparsePoint) != 0 && IsJunction(folder.FullPath);
                        if (!link) size = Enumerator.FolderSize(folder.FullPath, cancel, out partial);
                        dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (cancel.IsCancellationRequested) return;
                            if (link) { folder.SizeNote = "Shortcut folder"; return; }
                            folderSizes[folder.FullPath] = new KeyValuePair<long, bool>(size, partial);
                            folder.SizePartial = partial;
                            folder.Size = size;
                        }), DispatcherPriority.Background);
                    });
                }, cancel);
            }
            catch (OperationCanceledException) { return; }
            if (!cancel.IsCancellationRequested && sortBy == "Size") await dispatcher.BeginInvoke(new Action(ShowRows), DispatcherPriority.ContextIdle);
        }

        private static bool IsJunction(string path)
        {
            var parent = Path.GetDirectoryName(path);
            if (parent == null) return false;
            var items = new List<Enumerator.Item>();
            Enumerator.TryList(parent, items);
            return items.Any(i => i.IsLink && i.FullPath.Equals(path, StringComparison.OrdinalIgnoreCase));
        }

        // ---------- Search ----------

        private void SearchChanged()
        {
            searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            searchClear.Visibility = search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            searchDelay.Stop();
            bool wholePc = entirePc.IsChecked == true && search.Text.Trim().Length >= 2;
            if (wholePc) searchDelay.Start();
            else if (resultsFromPc) { loaded = new List<FileEntry>(); Load(); UpdateBanner(); }
            else ShowRows();
        }

        private async void SearchPc()
        {
            searching.Cancel();
            loading.Cancel();
            measuring.Cancel();
            searching = new CancellationTokenSource();
            var cancel = searching.Token;
            string text = search.Text.Trim();
            bool hidden = showHidden;
            resultsFromPc = true;
            isLoading = true;
            loaded = new List<FileEntry>();
            loadedKey = null;
            var view = (GridView)list.View;
            if (!view.Columns.Contains(locationColumn)) view.Columns.Add(locationColumn);
            UpdateBanner();
            ShowRows();

            // Your own folders first, so the likely answers show up soonest.
            var roots = new List<string>(UserFolders());
            roots.Add(home);
            roots.AddRange(DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType != DriveType.Network).Select(d => d.RootDirectory.FullName));
            var dispatcher = Window.Dispatcher;
            var found = loaded;
            int total = 0;
            try
            {
                await Task.Run(() =>
                {
                    var batch = new List<FileEntry>();
                    var clock = Stopwatch.StartNew();
                    Action flush = () =>
                    {
                        var send = batch;
                        batch = new List<FileEntry>();
                        clock.Restart();
                        dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (cancel.IsCancellationRequested) return;
                            found.AddRange(send);
                            foreach (var e in send) rows.Add(e);
                            UpdateCounts();
                        }), DispatcherPriority.Background);
                    };
                    Enumerator.Walk(roots, hidden, cancel, item =>
                    {
                        if (item.Name.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0)
                        {
                            var entry = item.ToEntry();
                            if (entry.IsFolder) entry.SizeNote = "";
                            batch.Add(entry);
                            total++;
                        }
                        if (batch.Count > 0 && (batch.Count >= 100 || clock.ElapsedMilliseconds > 300)) flush();
                        return total < 5000;
                    });
                    flush();
                }, cancel);
            }
            catch (OperationCanceledException) { return; }
            await dispatcher.BeginInvoke(new Action(() =>
            {
                if (cancel.IsCancellationRequested) return;
                isLoading = false;
                status.Text = total >= 5000 ? "Stopped at 5,000 matches. Type more letters to narrow it down." : "Search finished.";
                ShowRows();
                UpdateBanner();
            }), DispatcherPriority.Background);
        }

        // ---------- Watching for changes made elsewhere ----------

        private void Watch()
        {
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            if (place.Kind != ViewKind.Folder || !Directory.Exists(place.Path)) return;
            try
            {
                var w = new FileSystemWatcher(place.Path);
                w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite;
                FileSystemEventHandler changed = (s, e) => Window.Dispatcher.BeginInvoke(new Action(() => { if (s == watcher) changeDelay.Start(); }));
                w.Created += changed;
                w.Deleted += changed;
                w.Changed += changed;
                w.Renamed += (s, e) => changed(s, e);
                watcher = w;
                w.EnableRaisingEvents = true;
            }
            catch (ArgumentException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Sorts "file 2" before "file 10", like Explorer.</summary>
    public class NaturalOrder : IComparer<string>
    {
        public static readonly NaturalOrder Instance = new NaturalOrder();
        [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int StrCmpLogicalW(string a, string b);
        public int Compare(string a, string b) { return StrCmpLogicalW(a, b); }
    }
}
