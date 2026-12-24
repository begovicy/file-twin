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
    static readonly Brush BackgroundBrush = new SolidColorBrush(Color.FromRgb(16, 19, 24));
    static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(232, 237, 243));
    static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(162, 175, 189));
    static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(137, 214, 203));
    static readonly Brush BorderBrushLight = new SolidColorBrush(Color.FromRgb(55, 65, 77));

    readonly TextBox folder = new() { MinWidth = 240, IsReadOnly = true };
    readonly TextBox filter = new() { MinWidth = 160 };
    readonly ComboBox minimum = new() { Width = 132, SelectedIndex = 0 };
    readonly Button browse = Button("Choose folder");
    readonly Button scan = Button("Scan folder");
    readonly Button cancel = Button("Cancel");
    readonly Button export = Button("Export report");
    readonly TextBlock status = Text("Choose a folder to begin.", 13, Muted);
    readonly TextBlock stats = Text("0", 26, Ink, FontWeights.SemiBold);
    readonly TextBlock inspected = Text("0", 26, Ink, FontWeights.SemiBold);
    readonly TextBlock ioDetail = Text("No content read yet", 11, Muted);
    readonly TextBlock bytes = Text("0 B", 26, Ink, FontWeights.SemiBold);
    readonly TextBlock matched = Text("0 groups", 12, Muted);
    readonly Button matchesTab = Button("Matches");
    readonly Button issuesTab = Button("Scan issues");
    readonly Button copy = Button("Copy paths");
    readonly Button verify = Button("Recheck content");
    readonly ComboBox sort = new() { Width = 162, SelectedIndex = 0 };
    readonly TextBlock review = Text("Not rechecked",12,Muted);
    readonly TextBlock scope = Text("",12,Muted);
    readonly Dictionary<string, VerificationResult> verified = new(StringComparer.Ordinal);
    readonly ProgressBar share = new() { Height=7, Minimum=0, Maximum=100, Foreground=Accent, Margin=new Thickness(0,8,0,8) };
    readonly TextBlock empty = Text("Choose a folder to begin.",14,Muted);
    static readonly Brush Surface = new SolidColorBrush(Color.FromRgb(25,30,37));
    readonly TextBlock selection = Text("Select a group to inspect matching paths.", 14, Muted);
    readonly ListBox groups = new() { SelectionMode = SelectionMode.Single };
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
        Width=1280; Height=920; MinWidth=1040; MinHeight=700;
        Background=BackgroundBrush; Foreground=Ink;
        FontFamily=new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize=14;
        WindowStartupLocation=WindowStartupLocation.CenterScreen; UseLayoutRounding=true;
        var shell=new DockPanel{Margin=new Thickness(28,20,28,22)};Content=shell;
        var header=new DockPanel{Margin=new Thickness(0,0,0,12)};
        var privacy=Text("LOCAL ONLY  /  READ ONLY",11,Accent,FontWeights.SemiBold);privacy.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(privacy,Dock.Right);header.Children.Add(privacy);
        header.Children.Add(Text("File Twin",23,Ink,FontWeights.SemiBold));DockPanel.SetDock(header,Dock.Top);shell.Children.Add(header);
        var heading=new StackPanel{Margin=new Thickness(0,0,0,12)};
        heading.Children.Add(Text("Duplicate file explorer",27,Ink,FontWeights.SemiBold));
        heading.Children.Add(Text("Find identical content across folders. Keep every file untouched.",14,Muted));DockPanel.SetDock(heading,Dock.Top);shell.Children.Add(heading);
        var controls=new Grid();controls.ColumnDefinitions.Add(new ColumnDefinition());
        for(int i=0;i<4;i++)controls.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        folder.MinWidth=180;AutomationName(folder,"Selected directory");controls.Children.Add(folder);AddColumn(controls,browse,1);
        minimum.Width=150;minimum.ItemsSource=new[]{"Nonempty files","At least 1 MiB","At least 10 MiB","All files"};minimum.SelectedIndex=0;AutomationName(minimum,"Minimum file size");AddColumn(controls,minimum,2);
        scan.Background=Accent;scan.Foreground=BackgroundBrush;scan.BorderBrush=Accent;AddColumn(controls,scan,3);AddColumn(controls,cancel,4);
        var input=new StackPanel();input.Children.Add(Text("SCAN LOCATION",11,Muted,FontWeights.SemiBold));controls.Margin=new Thickness(0,9,0,0);input.Children.Add(controls);
        var controlPanel=Panel(input,12);controlPanel.Margin=new Thickness(0,0,0,12);DockPanel.SetDock(controlPanel,Dock.Top);shell.Children.Add(controlPanel);
        DockPanel.SetDock(progress,Dock.Top);shell.Children.Add(progress);
        var metrics=new Grid{Margin=new Thickness(0,0,0,12)};
        for(int i=0;i<3;i++)metrics.ColumnDefinitions.Add(new ColumnDefinition());
        var items=new[]{("Matching groups",stats,"Identical length and SHA-256"),("Files inspected",inspected,"In the selected directory"),("Logical duplicate data",bytes,"Not guaranteed reclaimable space")};
        for(int i=0;i<3;i++){var col=new StackPanel();col.Children.Add(Text(items[i].Item1,12,Muted));items[i].Item2.Margin=new Thickness(0,3,0,3);col.Children.Add(items[i].Item2);col.Children.Add(i==1?ioDetail:Text(items[i].Item3,11,Muted));var card=Panel(col,12);card.Margin=new Thickness(i==0?0:6,0,i==2?0:6,0);Grid.SetColumn(card,i);metrics.Children.Add(card);}
        DockPanel.SetDock(metrics,Dock.Top);shell.Children.Add(metrics);
        var bottom=new DockPanel{Margin=new Thickness(0,14,0,0)};var safety=Text("No files removed / Hard links may share storage",11,Muted);DockPanel.SetDock(safety,Dock.Right);bottom.Children.Add(safety);status.TextWrapping=TextWrapping.Wrap;bottom.Children.Add(status);DockPanel.SetDock(bottom,Dock.Bottom);shell.Children.Add(bottom);
        var work=new DockPanel();var tabs=new DockPanel{Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(export,Dock.Right);tabs.Children.Add(export);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal};matchesTab.Margin=new Thickness(0,0,8,0);buttons.Children.Add(matchesTab);buttons.Children.Add(issuesTab);tabs.Children.Add(buttons);DockPanel.SetDock(tabs,Dock.Top);work.Children.Add(tabs);shell.Children.Add(work);
        var result=new Grid();result.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5,GridUnitType.Star)});result.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});result.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(6,GridUnitType.Star)});
        var left=new DockPanel();var listTitle=new DockPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(matched,Dock.Right);listTitle.Children.Add(matched);listTitle.Children.Add(Text("Matching groups",17,Ink,FontWeights.SemiBold));DockPanel.SetDock(listTitle,Dock.Top);left.Children.Add(listTitle);
        var search=new StackPanel{Margin=new Thickness(0,0,0,10)};
        var sorting=new DockPanel{Margin=new Thickness(0,0,0,8)};sort.ItemsSource=new[]{"Duplicate bytes","File size","Number of copies","Path A–Z"};sort.SelectedIndex=0;AutomationName(sort,"Sort matching groups");DockPanel.SetDock(sort,Dock.Right);sorting.Children.Add(sort);scope.VerticalAlignment=VerticalAlignment.Center;sorting.Children.Add(scope);search.Children.Add(sorting);search.Children.Add(Text("Search file names, paths or hashes",12,Muted));filter.Margin=new Thickness(0,6,0,0);AutomationName(filter,"Filter matching groups");search.Children.Add(filter);DockPanel.SetDock(search,Dock.Top);left.Children.Add(search);
        groups.ItemsSource=visible;groups.ItemTemplate=GroupTemplate();AutomationName(groups,"Duplicate groups");var list=new Grid();list.Children.Add(groups);empty.HorizontalAlignment=HorizontalAlignment.Center;empty.VerticalAlignment=VerticalAlignment.Center;empty.TextWrapping=TextWrapping.Wrap;list.Children.Add(empty);left.Children.Add(list);result.Children.Add(Panel(left,16));
        var right=new DockPanel();var detail=new StackPanel{Margin=new Thickness(0,0,0,12)};detail.Children.Add(Text("Group details",17,Ink,FontWeights.SemiBold));selection.TextWrapping=TextWrapping.Wrap;selection.Margin=new Thickness(0,9,0,12);detail.Children.Add(selection);detail.Children.Add(Text("CONTENT FINGERPRINT",11,Muted,FontWeights.SemiBold));digest.TextWrapping=TextWrapping.Wrap;digest.FontFamily=new FontFamily("Consolas");digest.Margin=new Thickness(0,6,0,0);detail.Children.Add(digest);
        var reviewPanel=new StackPanel{Margin=new Thickness(0,12,0,0)};
        reviewPanel.Children.Add(Text("GROUP REVIEW / CURRENT CONTENT",11,Muted,FontWeights.SemiBold));
        review.TextWrapping=TextWrapping.Wrap;review.Margin=new Thickness(0,6,0,0);reviewPanel.Children.Add(review);
        reviewPanel.Children.Add(share);verify.HorizontalAlignment=HorizontalAlignment.Left;reviewPanel.Children.Add(verify);
        detail.Children.Add(reviewPanel);DockPanel.SetDock(detail,Dock.Top);right.Children.Add(detail);
        var pathTitle=new DockPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(copy,Dock.Right);pathTitle.Children.Add(copy);var title=Text("Matching paths",13,Ink,FontWeights.SemiBold);title.VerticalAlignment=VerticalAlignment.Center;pathTitle.Children.Add(title);DockPanel.SetDock(pathTitle,Dock.Top);right.Children.Add(pathTitle);paths.ItemTemplate=PathTemplate();AutomationName(paths,"Paths in selected group");right.Children.Add(paths);var detailPanel=Panel(right,16);Grid.SetColumn(detailPanel,2);result.Children.Add(detailPanel);
        var issuePanel=Panel(issues,16);issuePanel.Visibility=Visibility.Collapsed;var content=new Grid();content.Children.Add(result);content.Children.Add(issuePanel);work.Children.Add(content);
        void SelectTab(bool issue){result.Visibility=issue?Visibility.Collapsed:Visibility.Visible;issuePanel.Visibility=issue?Visibility.Visible:Visibility.Collapsed;matchesTab.Background=issue?Surface:new SolidColorBrush(Color.FromRgb(37,69,74));issuesTab.Background=issue?new SolidColorBrush(Color.FromRgb(37,69,74)):Surface;}
        matchesTab.Click+=(_,_)=>SelectTab(false);issuesTab.Click+=(_,_)=>SelectTab(true);SelectTab(false);
        copy.Click+=(_,_)=>{if(groups.SelectedItem is DuplicateGroup g){try{Clipboard.SetText(string.Join(Environment.NewLine,g.Paths));status.Text="Relative paths copied.";}catch(Exception){status.Text="Clipboard unavailable.";}}};
        browse.Click += (_, _) => ChooseFolder();
        scan.Click += async (_, _) => await Scan();
        cancel.Click += (_, _) => operation?.Cancel();
        export.Click += (_, _) => Export();
        filter.TextChanged += (_, _) => ApplyFilter();
        sort.SelectionChanged += (_, _) => ApplyFilter();
        verify.Click += async (_, _) => await VerifySelection();
        groups.SelectionChanged += (_, _) => ShowGroup();
        Closing += (_, e) => { if (operation != null) { operation.Cancel(); e.Cancel = true; status.Text = "Cancelling scan; close the window when it finishes."; } };
        UpdateControls();
    }

    static Border Panel(UIElement child,double padding)=>new(){Child=child,Background=Surface,BorderBrush=BorderBrushLight,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(padding)};
    static DataTemplate GroupTemplate(){
        var root=new FrameworkElementFactory(typeof(StackPanel));
        var name=new FrameworkElementFactory(typeof(TextBlock));name.SetBinding(TextBlock.TextProperty,new Binding("Paths[0]"));name.SetValue(TextBlock.FontWeightProperty,FontWeights.SemiBold);name.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);root.AppendChild(name);
        var meta=new FrameworkElementFactory(typeof(TextBlock));meta.SetValue(TextBlock.ForegroundProperty,Muted);meta.SetValue(TextBlock.FontSizeProperty,12.0);meta.SetValue(FrameworkElement.MarginProperty,new Thickness(0,5,0,0));
        var binding=new MultiBinding{StringFormat="{0:N0} matching files  /  {1:N0} bytes each"};binding.Bindings.Add(new Binding("Paths.Length"));binding.Bindings.Add(new Binding("BytesPerFile"));meta.SetBinding(TextBlock.TextProperty,binding);root.AppendChild(meta);
        return new DataTemplate(typeof(DuplicateGroup)){VisualTree=root};
    }
    static DataTemplate PathTemplate(){var t=new FrameworkElementFactory(typeof(TextBlock));t.SetBinding(TextBlock.TextProperty,new Binding());t.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);return new DataTemplate(typeof(string)){VisualTree=t};}
    void SetMetrics(Report? data){ioDetail.Text=data==null?"No content read yet":$"{data.FilesHashed:N0} fully hashed · {FormatBytes(checked(data.SampleBytesRead+data.FullHashBytesRead))} read";stats.Text=(data?.Groups.Count??0).ToString("N0");inspected.Text=(data?.FilesInspected??0).ToString("N0");bytes.Text=FormatBytes(data?.LogicalDuplicateBytes??0);issuesTab.Content=data==null?"Scan issues":$"Scan issues ({data.Problems.Count:N0})";}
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
        report = null; scannedRoot = null; verified.Clear();
        ApplyFilter(); issues.ItemsSource = null; SetMetrics(null);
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
        filter.IsEnabled=sort.IsEnabled=groups.IsEnabled=!running;
        verify.IsEnabled=!running&&scannedRoot!=null&&groups.SelectedItem is DuplicateGroup;
    }

    async Task Scan()
    {
        if (operation != null || string.IsNullOrEmpty(folder.Text)) return;
        var root = folder.Text;
        long min = minimum.SelectedIndex switch { 1 => 1024 * 1024, 2 => 10L * 1024 * 1024, 3 => 0, _ => 1 };
        using var cts = new CancellationTokenSource();
        operation = cts;
        report = null; scannedRoot = null; verified.Clear(); ApplyFilter(); issues.ItemsSource = null;
        SetMetrics(null);
        status.Text = "Checking sizes, sampling large buckets and hashing remaining candidates.";
        UpdateControls();
        try
        {
            report = await Task.Run(() => Scanner.Scan(root, min, cts.Token));
            scannedRoot = root;
            SetMetrics(report);
            issues.ItemsSource = report.Problems.Select(p => $"{p.Path} - {p.Reason}").ToArray();
            status.Text = report.Complete ? "Scan complete. Review matching groups." : $"Partial scan: {report.Problems.Count:N0} issues. Review the Scan issues tab.";
            ApplyFilter();
        }
        catch (OperationCanceledException) { status.Text = "Scan cancelled."; SetMetrics(null); }
        catch (Exception ex) { status.Text = $"Scan failed: {ex.Message}"; SetMetrics(null); }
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
        var previous=groups.SelectedItem as DuplicateGroup;
        visible.Clear();
        if (report != null)
        {
            string query = filter.Text.Trim();
            IEnumerable<DuplicateGroup> ordered=sort.SelectedIndex switch {
                1=>report.Groups.OrderByDescending(g=>g.BytesPerFile).ThenBy(g=>g.Sha256,StringComparer.Ordinal),
                2=>report.Groups.OrderByDescending(g=>g.Paths.Length).ThenBy(g=>g.Sha256,StringComparer.Ordinal),
                3=>report.Groups.OrderBy(g=>g.Paths[0],StringComparer.OrdinalIgnoreCase).ThenBy(g=>g.Sha256,StringComparer.Ordinal),
                _=>report.Groups
            };
            foreach (var group in ordered)
                if (query.Length == 0 || group.Sha256.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    group.Paths.Any(p => p.Contains(query, StringComparison.OrdinalIgnoreCase)))
                    visible.Add(group);
        }
        matched.Text=$"{visible.Count:N0} groups";
        scope.Text=FormatBytes(visible.Sum(g=>checked(g.BytesPerFile*(g.Paths.Length-1L))))+" in view";
        empty.Visibility=visible.Count==0?Visibility.Visible:Visibility.Collapsed;
        empty.Text=report==null?"Choose a folder to begin.":"No groups match this filter.";
        if (visible.Count > 0) groups.SelectedIndex = previous!=null&&visible.Contains(previous)?visible.IndexOf(previous):0;
        else ShowGroup();
    }

    void ShowGroup()
    {
        var group = groups.SelectedItem as DuplicateGroup;
        paths.ItemsSource = group?.Paths; copy.IsEnabled=group!=null;
        selection.Text = group == null ? "Select a group to inspect matching paths." :
            $"{group.Paths.Length:N0} paths, {FormatBytes(group.BytesPerFile)} per file";
        digest.Text = group == null ? "" : "SHA-256: " + group.Sha256;
        long logical=group==null?0:checked(group.BytesPerFile*(group.Paths.Length-1L));
        share.Value=report?.LogicalDuplicateBytes>0?100.0*logical/report.LogicalDuplicateBytes:0;
        share.ToolTip="Share of logical duplicate bytes in scan, not reclaimable storage.";
        review.Text=group==null?"Select a group.":FormatBytes(logical)+" logical duplicate data · Not rechecked";
        if(group!=null&&verified.TryGetValue(group.Sha256,out var result)){
            review.Text=FormatBytes(logical)+" logical duplicate data · "+(result.AllMatch?"All paths matched at recheck.":$"{result.Items.Count(x=>!x.Matches)} path(s) did not match.");
            paths.ItemsSource=result.Items.Select(x=>(x.Matches?"MATCH  ":"REVIEW  ")+x.Path+" — "+x.Reason).ToArray();
        }
        verify.IsEnabled=operation==null&&scannedRoot!=null&&group!=null;
    }

    async Task VerifySelection()
    {
        if(operation!=null||scannedRoot==null||groups.SelectedItem is not DuplicateGroup group)return;
        string root=scannedRoot;
        using var cts=new CancellationTokenSource();operation=cts;
        verified.Remove(group.Sha256);ShowGroup();UpdateControls();status.Text="Rechecking selected paths against the scan fingerprint…";
        try{
            var result=await Task.Run(()=>GroupVerifier.Check(root,group,cts.Token));
            verified[group.Sha256]=result;
            status.Text=result.AllMatch?"All selected paths matched at recheck. No files modified.":"One or more paths changed or could not be verified. Rescan before organizing.";
        }
        catch(OperationCanceledException){status.Text="Recheck cancelled.";}
        catch(Exception ex){status.Text="Recheck failed: "+ex.Message;}
        finally{operation=null;ShowGroup();UpdateControls();}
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
            Directory.CreateDirectory(Path.Combine(root,"projects"));
            Directory.CreateDirectory(Path.Combine(root,"downloads"));
            var random=new Random(41);
            foreach(var sample in new[]{("projects/render-final.mp4","backup/render-final.mp4",18400000),("downloads/lecture.pdf","backup/lecture-copy.pdf",2700000),("photos/DSC_0241.jpg","backup/DSC_0241.jpg",3200000),("projects/recording.wav","backup/recording.wav",7600000)})
            {var payload=new byte[sample.Item3];random.NextBytes(payload);File.WriteAllBytes(Path.Combine(root,sample.Item1),payload);File.WriteAllBytes(Path.Combine(root,sample.Item2),payload);}
            folder.Text = root;
            await Scan();
            if (report == null || !report.Complete || visible.Count != 6 || report.FilesInspected != 13)
                throw new InvalidOperationException("Unexpected UI scan result.");
            filter.Text = "notes";
            if (visible.Count != 1 || paths.Items.Count != 2) throw new InvalidOperationException("Filter failed.");
            filter.Text = "not-present";
            if (visible.Count != 0 || paths.Items.Count != 0) throw new InvalidOperationException("Empty filter failed.");
            filter.Text = "";
            sort.SelectedIndex=2;
            if(visible.Count!=6)throw new InvalidOperationException("Sort failed.");
            sort.SelectedIndex=0;
            filter.Text="notes";
            await VerifySelection();
            if(!verified.Values.Single().AllMatch)throw new InvalidOperationException("Initial recheck failed.");
            File.WriteAllText(Path.Combine(root,"backup","notes-copy.txt"),"Changed notes");
            await VerifySelection();
            if(verified.Values.Single().AllMatch||verified.Values.Single().Items.Count(x=>!x.Matches)!=1)
                throw new InvalidOperationException("Changed file was not detected.");
            File.WriteAllText(Path.Combine(root,"backup","notes-copy.txt"),"Example notes");
            await VerifySelection();
            if(!verified.Values.Single().AllMatch)throw new InvalidOperationException("Restored content was not verified.");
            filter.Text="";
            groups.SelectedIndex=0;
            await VerifySelection();
            string exportPath = Path.Combine(tmp, "report.html");
            Program.SaveReport(report, root, exportPath, true);
            if (!File.ReadAllText(exportPath).Contains("holiday-copy.jpg")) throw new InvalidOperationException("Export failed.");
            // Render the real running UI; redact only the temporary absolute path by displaying a sample label.
            folder.Text = "Sample archive (generated files)";
            UpdateLayout();
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            var content = (FrameworkElement)Content;
            int width = (int)Math.Ceiling(content.ActualWidth + 56);
            int height = (int)Math.Ceiling(content.ActualHeight + 42);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(BackgroundBrush, null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                    null, new Rect(28, 20, content.ActualWidth, content.ActualHeight));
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
