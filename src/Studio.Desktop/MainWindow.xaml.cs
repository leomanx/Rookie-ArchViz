using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Studio.Core;
using Studio.Contracts;

namespace Studio.Desktop;

public partial class MainWindow : StudioWindow
{
    private string? root;
    private StudioProject? project;
    private WorkflowDraft draft = new();
    private readonly RecentProjectsStore recentStore;
    private readonly JobRunner runner = new();
    private CancellationTokenSource? cancellation;
    private bool transferBusy;
    private bool loadingView = true;
    private bool Busy => transferBusy || cancellation != null;
    private bool BriefDirty => root != null && (BriefInput.Text != draft.Brief || StyleInput.Text != draft.Style);
    private RenderJob? SelectedJob => (History.SelectedItem as HistoryRow)?.Job;

    private sealed record HistoryRow(RenderJob Job, bool Approved)
    {
        public string Summary => $"{Job.CreatedUtc:u}  {Job.Status}{(Approved ? " • approved" : "")}  {Job.ErrorCode}  {Job.Id}";
    }

    public MainWindow() : this(RecentProjectsStore.ForCurrentUser()) { }

    public MainWindow(RecentProjectsStore recentStore)
    {
        this.recentStore = recentStore;
        InitializeComponent();
        loadingView = false;
        RefreshRecent();
        UpdateControls();
        Closing += (_, e) =>
        {
            if (transferBusy) { e.Cancel = true; StatusLabel.Text = "Finishing export/import; close again after it stops."; }
            else if (cancellation != null) { e.Cancel = true; RequestCancellation(); }
            else if (!TrySaveBrief()) e.Cancel = true;
        };
    }

    private static BitmapImage Decode(string path)
    {
        ImageInfo.Read(path);
        var bitmap = new BitmapImage();
        bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(Path.GetFullPath(path)); bitmap.EndInit(); bitmap.Freeze();
        return bitmap;
    }

    // Opening another project first saves the current notes. Failed loads retain the current view.
    public bool OpenProject(string path, string? selectedJobId = null)
    {
        if (!TrySaveBrief()) return false;
        try
        {
            var loaded = ProjectStore.Load(path);
            var loadedDraft = ProjectWorkflow.Load(path);
            var before = Decode(ProjectStore.Resolve(path, loaded.Source.Path));
            var selected = loaded.Jobs.FirstOrDefault(j => j.Id == selectedJobId) ??
                loaded.Jobs.LastOrDefault(j => j.Status == "completed") ?? loaded.Jobs.LastOrDefault();
            var after = selected?.Output == null ? null : Decode(ProjectStore.Resolve(path, selected.Output.Path));
            loadingView = true;
            root = Path.GetFullPath(path); project = loaded; draft = loadedDraft;
            BeforeImage.Source = before; AfterImage.Source = after;
            BriefInput.Text = draft.Brief; StyleInput.Text = draft.Style;
            ProjectLabel.Text = loaded.Name;
            ProjectLabel.ToolTip = loaded.SourceView.ViewKind ?? root;
            ProjectStoragePath.Text = root;
            var storageInfo = CapturePreferences.DescribeLocation(root);
            var inAppData = root.StartsWith(CapturePreferences.ForCurrentUser().SettingsDirectory, StringComparison.OrdinalIgnoreCase);
            ProjectStorageInfo.Text = inAppData
                ? $"Saved in AppData ({storageInfo.Summary}) · Use Save locations… to set a dedicated folder for new projects."
                : $"Saved in this project folder ({storageInfo.Summary}) · Edits, AI renders, boards and presets stay here.";
            ProjectStoragePanel.Visibility = Visibility.Visible;
            var rows = loaded.Jobs.Reverse().Select(j => new HistoryRow(j, j.Id == draft.ApprovedJobId)).ToArray();
            History.ItemsSource = rows;
            History.SelectedItem = rows.FirstOrDefault(r => r.Job.Id == selected?.Id);
            loadingView = false;
            UpdateSelectionLabels();
            UpdateControls();
            StatusLabel.Text = loaded.Jobs.Any(j => j.Status is "running" or "queued") ?
                "Interrupted job found; next run records failure. No automatic retry." :
                "Project verified • source hash intact • local only";
            try { recentStore.Remember(root, loaded.Name); RefreshRecent(); }
            catch { StatusLabel.Text += " • Recent shortcut unavailable; use Open project. Clear list to reset damaged shortcuts."; }
            return true;
        }
        catch
        {
            loadingView = false;
            StatusLabel.Text = "Cannot open project. Check folder, version, workflow, image data and hashes. Current project retained.";
            return false;
        }
    }

    private void UpdateControls()
    {
        ImportButton.IsEnabled = OpenButton.IsEnabled = UnpackButton.IsEnabled = !Busy;
        WorkflowPanel.IsEnabled = History.IsEnabled = project != null && !Busy;
        PackButton.IsEnabled = RenderButton.IsEnabled = project != null && !Busy;
        ProjectFolderButton.IsEnabled = project != null && !Busy;
        EditorButton.IsEnabled = project != null && !Busy;
        BoardButton.IsEnabled = project != null && !Busy;
        AiButton.IsEnabled = project != null && !Busy;
        RetryButton.IsEnabled = !Busy && project?.Jobs.LastOrDefault()?.Status is "failed" or "cancelled";
        ApproveButton.IsEnabled = ReviewButton.IsEnabled = SelectedJob?.Status == "completed" && !Busy;
        CancelButton.IsEnabled = cancellation is { IsCancellationRequested: false };
        RecentInput.IsEnabled = ClearRecentButton.IsEnabled = !Busy;
        OpenRecentButton.IsEnabled = !Busy && RecentInput.Items.Count > 0;
    }

    private void RefreshRecent()
    {
        try { RecentInput.ItemsSource = recentStore.Load(); RecentInput.SelectedIndex = 0; }
        catch { StatusLabel.Text = "Recent list could not be read. Open a project directly, or Clear list to reset shortcuts."; }
        OpenRecentButton.IsEnabled = !Busy && RecentInput.Items.Count > 0;
    }

    private void OpenRecentClick(object sender, RoutedEventArgs e)
    { if (!Busy && RecentInput.SelectedItem is RecentProject recent) OpenProject(recent.ProjectPath); }

    private void ClearRecentClick(object sender, RoutedEventArgs e)
    {
        try { recentStore.Clear(); RefreshRecent(); StatusLabel.Text = "Recent shortcuts cleared. Project files remain in their folders."; }
        catch { StatusLabel.Text = "Recent list could not be cleared. Check local settings permissions."; }
    }

    private void UpdateSelectionLabels()
    {
        var job = SelectedJob;
        AfterLabel.Text = job == null ? "After • run a mock preview" : job.Status == "completed" ?
            $"Mock preview • {job.Id[..8]} • unchanged image" : $"{job.Status} • no output • {job.ErrorCode}";
        WorkflowLabel.Text = BriefDirty ? "Unsaved brief • saves on switch, normal close, Run, Approve or Export" :
            job != null && draft.ApprovedJobId == job.Id ? "Selected mock preview approved • ready to export" :
            "Draft • brief is planning metadata; mock output is unchanged";
    }

    private void BriefChanged(object sender, TextChangedEventArgs e)
    { if (!loadingView) UpdateSelectionLabels(); }

    private void HistoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loadingView || root == null) return;
        try
        {
            var output = SelectedJob?.Output;
            AfterImage.Source = output == null ? null : Decode(ProjectStore.Resolve(root, output.Path));
            UpdateSelectionLabels(); UpdateControls();
        }
        catch
        {
            AfterImage.Source = null;
            ApproveButton.IsEnabled = ReviewButton.IsEnabled = false;
            StatusLabel.Text = "Selected output cannot be read. Reopen the project to verify its files.";
        }
    }

    private static string? TryGetDefaultProjectFolder()
    {
        try
        {
            var destination = CapturePreferences.ForCurrentUser().GetDestination(useDocument: false);
            return destination.IsConfigured && Directory.Exists(destination.Folder) ? destination.Folder : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private void OpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Open Studio project folder" };
        if (TryGetDefaultProjectFolder() is { } defaultFolder) dialog.InitialDirectory = defaultFolder;
        if (dialog.ShowDialog() == true) OpenProject(dialog.FolderName);
    }

    private void StorageClick(object sender, RoutedEventArgs e)
    {
        new StorageSettingsDialog(this, CapturePreferences.ForCurrentUser(), root).ShowDialog();
    }

    private void ProjectFolderClick(object sender, RoutedEventArgs e)
    {
        if(root==null || Busy) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(root) { UseShellExecute=true }); }
        catch { StatusLabel.Text="Project folder could not be opened."; }
    }

    private void EditorClick(object sender, RoutedEventArgs e)
    {
        if (root == null || Busy || !TrySaveBrief()) return;
        try { new ImageEditorWindow(root) { Owner = this }.ShowDialog(); }
        catch { StatusLabel.Text = "Editor could not open. Check project image and edit recipe."; }
    }

    private void BoardClick(object sender, RoutedEventArgs e)
    {
        if (root == null || Busy || !TrySaveBrief()) return;
        try { new PresentationWindow(root) { Owner = this }.ShowDialog(); }
        catch { StatusLabel.Text = "Board could not open. Check project, presentation recipe and image assets."; }
    }
    private void ApiTokenClick(object sender, RoutedEventArgs e)
    {
        var panel = new ApiTokenPanel(StudioKey.ForCurrentUser) { Margin = new Thickness(20) };
        new StudioWindow
        {
            Owner = this, Title = "OpenRouter API token", Content = panel, Width = 450,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        }.ShowDialog();
    }

    private void AiClick(object sender, RoutedEventArgs e)
    {
        if (root == null || Busy || !TrySaveBrief()) return;
        try { new AiWindow(root, path => OpenProject(path)) { Owner = this }.ShowDialog(); }
        catch { StatusLabel.Text = "AI workspace could not open. Check project history and images."; }
    }

    private bool TrySaveBrief()
    {
        if (!BriefDirty) return true;
        try
        {
            ProjectWorkflow.SaveBrief(root!, BriefInput.Text, StyleInput.Text);
            draft = ProjectWorkflow.Load(root!);
            var selection = SelectedJob?.Id;
            loadingView = true;
            var rows = project!.Jobs.Reverse().Select(j => new HistoryRow(j, j.Id == draft.ApprovedJobId)).ToArray();
            History.ItemsSource = rows;
            History.SelectedItem = rows.FirstOrDefault(r => r.Job.Id == selection);
            loadingView = false;
            UpdateSelectionLabels();
            return true;
        }
        catch
        {
            StatusLabel.Text = "Brief not saved. Enter a style (1–100 characters) and brief up to 8,000 characters; check project lock and permissions. Your notes remain here.";
            return false;
        }
    }

    private void SaveBriefClick(object sender, RoutedEventArgs e)
    {
        var selection = SelectedJob?.Id;
        if (TrySaveBrief() && root != null && OpenProject(root, selection)) StatusLabel.Text = "Brief saved locally";
    }

    private void ApproveClick(object sender, RoutedEventArgs e)
    {
        if (root == null || SelectedJob?.Status != "completed" || !TrySaveBrief()) return;
        var selection = SelectedJob.Id;
        try { ProjectWorkflow.Approve(root, selection); OpenProject(root, selection); }
        catch { StatusLabel.Text = "Approval failed; finish/recover a preview and check project permissions."; }
    }

    private async void ReviewClick(object sender, RoutedEventArgs e)
    {
        if (root == null || Busy || SelectedJob?.Status != "completed") return;
        var dialog = new SaveFileDialog { Filter = "Self-contained review|*.html", DefaultExt = ".html", FileName = "Studio-review.html" };
        if (dialog.ShowDialog() != true || !TrySaveBrief()) return;
        var source = root; var selection = SelectedJob.Id;
        await Transfer(() => ProjectReview.Export(source, dialog.FileName, selection), null, dialog.FileName);
    }

    private async void PackClick(object sender, RoutedEventArgs e)
    {
        if (root == null || Busy) return;
        var dialog = new SaveFileDialog { Filter = "Studio project archive|*.avproject", DefaultExt = ".avproject", FileName = "Studio-project.avproject" };
        if (dialog.ShowDialog() != true || !TrySaveBrief()) return;
        var source = root;
        await Transfer(() => ProjectArchive.Export(source, dialog.FileName), null, dialog.FileName);
    }

    private async void UnpackClick(object sender, RoutedEventArgs e)
    {
        if (Busy || !TrySaveBrief()) return;
        var file = new OpenFileDialog { Filter = "Studio project archive|*.avproject", Multiselect = false };
        if (file.ShowDialog() != true) return;
        var folder = new OpenFolderDialog { Title = "Choose parent folder for imported project" };
        if (TryGetDefaultProjectFolder() is { } defaultFolder) folder.InitialDirectory = defaultFolder;
        if (folder.ShowDialog() != true) return;
        var destination = Path.Combine(folder.FolderName, "Studio-" + Guid.NewGuid().ToString("N"));
        await Transfer(() => ProjectArchive.Import(file.FileName, destination), destination, destination);
    }

    private async Task Transfer(Action transfer, string? imported, string destination)
    {
        transferBusy = true; UpdateControls();
        StatusLabel.Text = "Preparing verified export/import…";
        try
        {
            await Task.Run(transfer);
            if (imported == null || OpenProject(imported)) StatusLabel.Text = "Saved: " + destination;
        }
        catch { StatusLabel.Text = "Export/import failed. Choose a new file/folder; check integrity, size, permissions and project lock. Interrupted jobs need recovery before archive export."; }
        finally { transferBusy = false; UpdateControls(); }
    }

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        if (!TrySaveBrief()) return;
        var file = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg", Multiselect = false };
        if (file.ShowDialog() != true) return;
        var folder = new OpenFolderDialog { Title = "Choose parent folder for a NEW portable project" };
        if (TryGetDefaultProjectFolder() is { } defaultFolder) folder.InitialDirectory = defaultFolder;
        if (folder.ShowDialog() != true) return;
        try
        {
            Decode(file.FileName);
            var path = Path.Combine(folder.FolderName, "Studio-" + Guid.NewGuid().ToString("N"));
            ProjectStore.Create(path, file.FileName, Path.GetFileNameWithoutExtension(file.FileName));
            OpenProject(path);
        }
        catch { StatusLabel.Text = "Import failed. Use a valid PNG/JPEG up to 64 MiB and 40 megapixels, and a writable parent folder."; }
    }

    private async void RenderClick(object sender, RoutedEventArgs e) => await Run(null);
    private async void RetryClick(object sender, RoutedEventArgs e) => await Run(project?.Jobs.LastOrDefault()?.Id);
    private void CancelClick(object sender, RoutedEventArgs e) => RequestCancellation();

    private async void RequestCancellation()
    {
        if (cancellation is not { IsCancellationRequested: false } active) return;
        CancelButton.IsEnabled = false;
        StatusLabel.Text = "Cancelling worker…";
        await active.CancelAsync();
    }

    private async Task Run(string? retry)
    {
        if (root == null || Busy || !TrySaveBrief()) return;
        var projectRoot = root;
        var worker = Path.Combine(AppContext.BaseDirectory, "worker", "Studio.Worker.dll");
        cancellation = new();
        var token = cancellation.Token;
        UpdateControls();
        StatusLabel.Text = "Mock worker running in a separate process…";
        try
        {
            var job = await Task.Run(() => runner.RunAsync(projectRoot, worker, token, retry));
            if (OpenProject(projectRoot, job.Id)) StatusLabel.Text = $"Mock job {job.Status} {job.ErrorCode} • saved automatically";
        }
        catch (OperationCanceledException) { StatusLabel.Text = "Worker cancelled."; }
        catch { StatusLabel.Text = "Job could not be saved or project is busy. Check permissions, hashes and project lock."; }
        finally { cancellation.Dispose(); cancellation = null; UpdateControls(); }
    }
}
