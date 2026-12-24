using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace FileTwin.Desktop;

public sealed class MainWindow : Window
{
    static readonly Brush BackgroundBrush = new SolidColorBrush(Color.FromRgb(246, 247, 248));
    static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(33, 42, 47));
    static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(85, 98, 105));
    static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(28, 94, 100));
    static readonly Brush BorderBrushLight = new SolidColorBrush(Color.FromRgb(211, 217, 220));

    readonly TextBox folder = new() { MinWidth = 240, IsReadOnly = true };
    readonly TextBox filter = new() { MinWidth = 160 };
    readonly ComboBox minimum = new() { Width = 132, SelectedIndex = 0 };
    readonly Button browse = Button("Choose folder");
    readonly Button scan = Button("Scan folder");
    readonly Button cancel = Button("Cancel");
    readonly Button export = Button("Export report");
    readonly TextBlock status = Text("Choose a folder to begin.", 13, Muted);
    readonly TextBlock stats = Text("No scan yet", 18, Ink);
    readonly TextBlock selection = Text("Select a group to inspect matching paths.", 14, Muted);
    readonly ListView groups = new() { SelectionMode = SelectionMode.Single };
    readonly ListBox paths = new();
    readonly ListBox issues = new();
    readonly TextBlock digest = Text("", 12, Muted);
    readonly ProgressBar progress = new() { Height = 4, Visibility = Visibility.Collapsed };
    readonly ObservableCollection<DuplicateGroup> visible = new();
    CancellationTokenSource? operation;
    Report? report;
    string? scannedRoot;

    public MainWindow()
    {
        Title = "File Twin";
        Width = 1160;
        Height = 760;
        MinWidth = 800;
        MinHeight = 570;
        Background = BackgroundBrush;
        Foreground = Ink;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        var shell = new DockPanel { Margin = new Thickness(22) };
        Content = shell;

        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 15) };
        heading.Children.Add(Text("File Twin", 27, Ink, FontWeights.SemiBold));
        heading.Children.Add(Text("Find matching files. Review them without modifying your archive.", 14, Muted));
        DockPanel.SetDock(heading, Dock.Top); shell.Children.Add(heading);

        var controls = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        controls.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 4; i++) controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        folder.Padding = new Thickness(9, 7, 9, 7);
        folder.VerticalContentAlignment = VerticalAlignment.Center;
        AutomationName(folder, "Selected directory");
        controls.Children.Add(folder);
        AddColumn(controls, browse, 1);
        minimum.ItemsSource = new[] { "Nonempty files", "At least 1 MiB", "At least 10 MiB", "All files" };
        minimum.SelectedIndex = 0;
        AutomationName(minimum, "Minimum file size");
        AddColumn(controls, minimum, 2);
        scan.Background = Accent; scan.Foreground = Brushes.White;
        AddColumn(controls, scan, 3); AddColumn(controls, cancel, 4);
        DockPanel.SetDock(controls, Dock.Top); shell.Children.Add(controls);

        DockPanel.SetDock(progress, Dock.Top); shell.Children.Add(progress);
        var statsPanel = new DockPanel { Margin = new Thickness(0, 12, 0, 12) };
        DockPanel.SetDock(export, Dock.Right); statsPanel.Children.Add(export);
        stats.VerticalAlignment = VerticalAlignment.Center;
        statsPanel.Children.Add(stats);
        DockPanel.SetDock(statsPanel, Dock.Top); shell.Children.Add(statsPanel);

        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        status.TextWrapping = TextWrapping.Wrap;
        bottom.Children.Add(status);
        var caveat = Text("Matching size and SHA-256, not a disk-space guarantee. Hard links may share storage. No files are removed.", 12, Muted);
        caveat.TextWrapping = TextWrapping.Wrap; caveat.Margin = new Thickness(0, 5, 0, 0);
        bottom.Children.Add(caveat);
        DockPanel.SetDock(bottom, Dock.Bottom); shell.Children.Add(bottom);

        var tabs = new TabControl { Background = Brushes.White, BorderBrush = BorderBrushLight };
        shell.Children.Add(tabs);
        var result = new Grid { Margin = new Thickness(12) };
        result.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        result.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        result.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        tabs.Items.Add(new TabItem { Header = "Matching groups", Content = result });
        tabs.Items.Add(new TabItem { Header = "Scan issues", Content = issues });

        var left = new DockPanel();
        var searchPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
        searchPanel.Children.Add(Text("Filter paths or SHA-256", 12, Muted));
        filter.Padding = new Thickness(8, 5, 8, 5);
        AutomationName(filter, "Filter matching groups");
        searchPanel.Children.Add(filter);
        DockPanel.SetDock(searchPanel, Dock.Top); left.Children.Add(searchPanel);
        var gridView = new GridView();
        gridView.Columns.Add(new GridViewColumn { Header = "Files", Width = 63, DisplayMemberBinding = new Binding("Paths.Length") });
        gridView.Columns.Add(new GridViewColumn { Header = "Size each (bytes)", Width = 130, DisplayMemberBinding = new Binding("BytesPerFile") { StringFormat = "N0" } });
        gridView.Columns.Add(new GridViewColumn { Header = "Example path", Width = 222, DisplayMemberBinding = new Binding("Paths[0]") });
        groups.View = gridView; groups.ItemsSource = visible;
        VirtualizingPanel.SetIsVirtualizing(groups, true);
        AutomationName(groups, "Duplicate groups");
        left.Children.Add(groups); result.Children.Add(left);

        var right = new DockPanel();
        var detail = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        detail.Children.Add(Text("Matching paths", 16, Ink, FontWeights.SemiBold));
        selection.TextWrapping = TextWrapping.Wrap; selection.Margin = new Thickness(0, 4, 0, 5);
        detail.Children.Add(selection);
        digest.TextWrapping = TextWrapping.Wrap; detail.Children.Add(digest);
        DockPanel.SetDock(detail, Dock.Top); right.Children.Add(detail);
        AutomationName(paths, "Paths in selected group");
        ScrollViewer.SetHorizontalScrollBarVisibility(paths, ScrollBarVisibility.Auto);
        right.Children.Add(paths); Grid.SetColumn(right, 2); result.Children.Add(right);

        browse.Click += (_, _) => ChooseFolder();
        scan.Click += async (_, _) => await Scan();
        cancel.Click += (_, _) => operation?.Cancel();
        export.Click += (_, _) => Export();
        filter.TextChanged += (_, _) => ApplyFilter();
        groups.SelectionChanged += (_, _) => ShowGroup();
        Closing += (_, e) => { if (operation != null) { operation.Cancel(); e.Cancel = true; status.Text = "Cancelling scan; close the window when it finishes."; } };
        UpdateControls();
    }

    static void AutomationName(DependencyObject target, string value) =>
        System.Windows.Automation.AutomationProperties.SetName(target, value);

    static TextBlock Text(string value, double size, Brush brush, FontWeight? weight = null) =>
        new() { Text = value, FontSize = size, Foreground = brush, FontWeight = weight ?? FontWeights.Normal };

    static Button Button(string label) => new() { Content = label, Padding = new Thickness(13, 7, 13, 7), MinHeight = 34 };

    static void AddColumn(Grid parent, FrameworkElement child, int column)
    {
        child.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(child, column); parent.Children.Add(child);
    }

    void ChooseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to scan" };
        if (dialog.ShowDialog(this) != true) return;
        folder.Text = dialog.FolderName;
        report = null; scannedRoot = null;
        ApplyFilter(); issues.ItemsSource = null; stats.Text = "Ready to scan";
        status.Text = "Only the selected folder and its ordinary subfolders will be read.";
        UpdateControls();
    }

    void UpdateControls()
    {
        bool running = operation != null;
        browse.IsEnabled = minimum.IsEnabled = !running;
        scan.IsEnabled = !running && folder.Text.Length > 0;
        cancel.IsEnabled = running;
        export.IsEnabled = !running && report != null;
        progress.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        progress.IsIndeterminate = running;
    }

    async Task Scan()
    {
        if (operation != null || string.IsNullOrEmpty(folder.Text)) return;
        var root = folder.Text;
        long min = minimum.SelectedIndex switch { 1 => 1024 * 1024, 2 => 10L * 1024 * 1024, 3 => 0, _ => 1 };
        using var cts = new CancellationTokenSource();
        operation = cts;
        report = null; scannedRoot = null; ApplyFilter(); issues.ItemsSource = null;
        stats.Text = "Scanning...";
        status.Text = "Reading file sizes and hashing matching-size candidates.";
        UpdateControls();
        try
        {
            report = await Task.Run(() => Scanner.Scan(root, min, cts.Token));
            scannedRoot = root;
            stats.Text = $"{report.Groups.Count:N0} groups    |    {report.FilesInspected:N0} files inspected    |    {FormatBytes(report.LogicalDuplicateBytes)} logical duplicates";
            issues.ItemsSource = report.Problems.Select(p => $"{p.Path} - {p.Reason}").ToArray();
            status.Text = report.Complete ? "Scan complete. Review matching groups." : $"Partial scan: {report.Problems.Count:N0} issues. Review the Scan issues tab.";
            ApplyFilter();
        }
        catch (OperationCanceledException) { status.Text = "Scan cancelled."; stats.Text = "No result"; }
        catch (Exception ex) { status.Text = $"Scan failed: {ex.Message}"; stats.Text = "No result"; }
        finally { operation = null; UpdateControls(); }
    }

    static string FormatBytes(long size)
    {
        double v = size;
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];
        int index = 0;
        while (v >= 1024 && index < units.Length - 1) { v /= 1024; index++; }
        return $"{v:0.##} {units[index]}";
    }

    void ApplyFilter()
    {
        visible.Clear();
        if (report != null)
        {
            string query = filter.Text.Trim();
            foreach (var group in report.Groups)
                if (query.Length == 0 || group.Sha256.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    group.Paths.Any(p => p.Contains(query, StringComparison.OrdinalIgnoreCase)))
                    visible.Add(group);
        }
        if (visible.Count > 0) groups.SelectedIndex = 0;
        else ShowGroup();
    }

    void ShowGroup()
    {
        var group = groups.SelectedItem as DuplicateGroup;
        paths.ItemsSource = group?.Paths;
        selection.Text = group == null ? "Select a group to inspect matching paths." :
            $"{group.Paths.Length:N0} paths, {FormatBytes(group.BytesPerFile)} per file";
        digest.Text = group == null ? "" : "SHA-256: " + group.Sha256;
    }

    void Export()
    {
        if (report == null || scannedRoot == null) return;
        var dialog = new SaveFileDialog { Title = "Export scan report", Filter = "HTML report|*.html|JSON report|*.json", FileName = "file-twin-report", OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Program.SaveReport(report, scannedRoot, dialog.FileName, dialog.FilterIndex == 1);
            status.Text = "Report exported. Review private filenames before sharing.";
        }
        catch (Exception ex) { status.Text = $"Export failed: {ex.Message}"; }
    }

    public async Task SelfTest(string screenshot)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "file-twin-ui-" + Guid.NewGuid().ToString("N"));
        string root = Path.Combine(tmp, "Sample archive");
        Directory.CreateDirectory(root);
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "photos"));
            Directory.CreateDirectory(Path.Combine(root, "backup"));
            File.WriteAllBytes(Path.Combine(root, "photos", "holiday.jpg"), new byte[240_000]);
            File.WriteAllBytes(Path.Combine(root, "backup", "holiday-copy.jpg"), new byte[240_000]);
            File.WriteAllText(Path.Combine(root, "notes.txt"), "Example notes");
            File.WriteAllText(Path.Combine(root, "backup", "notes-copy.txt"), "Example notes");
            File.WriteAllText(Path.Combine(root, "unique.txt"), "Unique example");
            folder.Text = root;
            await Scan();
            if (report == null || !report.Complete || visible.Count != 2 || report.FilesInspected != 5)
                throw new InvalidOperationException("Unexpected UI scan result.");
            filter.Text = "notes";
            if (visible.Count != 1 || paths.Items.Count != 2) throw new InvalidOperationException("Filter failed.");
            filter.Text = "not-present";
            if (visible.Count != 0 || paths.Items.Count != 0) throw new InvalidOperationException("Empty filter failed.");
            filter.Text = "";
            string exportPath = Path.Combine(tmp, "report.html");
            Program.SaveReport(report, root, exportPath, true);
            if (!File.ReadAllText(exportPath).Contains("holiday-copy.jpg")) throw new InvalidOperationException("Export failed.");
            // Render the real running UI; redact only the temporary absolute path by displaying a sample label.
            folder.Text = "Sample archive (generated files)";
            UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            var content = (FrameworkElement)Content;
            int width = (int)Math.Ceiling(content.ActualWidth + 44);
            int height = (int)Math.Ceiling(content.ActualHeight + 44);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(BackgroundBrush, null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                    null, new Rect(22, 22, content.ActualWidth, content.ActualHeight));
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Open(screenshot, FileMode.Create, FileAccess.Write);
            encoder.Save(stream);
        }
        finally { Directory.Delete(tmp, true); }
    }
}
