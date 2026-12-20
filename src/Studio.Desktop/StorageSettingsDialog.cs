using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Studio.Core;

namespace Studio.Desktop;

public sealed class StorageSettingsDialog : StudioWindow
{
    private readonly CapturePreferences preferences;
    private readonly string? currentProjectRoot;
    private readonly TextBox capturePath = ReadOnlyBox();
    private readonly TextBlock captureInfo = MutedNote();
    private readonly CheckBox splitByDate = new() { Content = "Create a subfolder by date (yyyy-MM-dd) for new captures", Margin = new Thickness(0, 6, 0, 4) };
    private readonly TextBlock capturePreview = MutedNote();
    private readonly Button openCaptureButton = new() { Content = "Open folder", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBox inboxPath = ReadOnlyBox();
    private readonly TextBlock inboxInfo = MutedNote();
    private readonly Button openInboxButton = new() { Content = "Open folder", Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private bool syncing;

    public StorageSettingsDialog(Window? owner, CapturePreferences preferences, string? currentProjectRoot = null)
    {
        this.preferences = preferences;
        this.currentProjectRoot = currentProjectRoot;
        Owner = owner;
        Title = "ArchViz Studio • Storage locations";
        Width = 680;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 760;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;

        var surface = (Brush?)TryFindResource("StudioSurface") ?? Brushes.DimGray;
        var muted = (Brush?)TryFindResource("StudioMuted") ?? Brushes.Gray;
        var accent = (Brush?)TryFindResource("ProjectAccent") ?? Brushes.DeepSkyBlue;

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var panel = new StackPanel { Margin = new Thickness(20) };
        scroll.Content = panel;
        Content = scroll;

        panel.Children.Add(new TextBlock { Text = "STORAGE LOCATIONS", FontSize = 18, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "See where projects, edits, AI renders and Revit handoffs are saved, and direct new captures and handoff copies to another drive.",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14)
        });

        if (!string.IsNullOrWhiteSpace(currentProjectRoot))
        {
            var projectSection = Section("CURRENT OPEN PROJECT", accent, surface);
            var projectBox = ReadOnlyBox();
            projectBox.Text = currentProjectRoot;
            projectSection.Children.Add(projectBox);
            projectSection.Children.Add(new TextBlock
            {
                Text = CapturePreferences.DescribeLocation(currentProjectRoot).Summary +
                    " · Source image, tone edits, AI renders, boards, comments and presets for this project save inside this folder.",
                Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6)
            });
            var openProject = new Button { Content = "Open project folder", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 10, 5) };
            openProject.Click += (_, _) => OpenInExplorer(currentProjectRoot);
            projectSection.Children.Add(openProject);
            panel.Children.Add(WrapSection(projectSection, surface));
        }

        var captureSection = Section("DEFAULT PROJECT & REVIT CAPTURE FOLDER", accent, surface);
        captureSection.Children.Add(new TextBlock
        {
            Text = "Used as the default location for Revit captures and as the starting folder when importing or opening projects.",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6)
        });
        captureSection.Children.Add(capturePath);
        captureSection.Children.Add(captureInfo);
        captureSection.Children.Add(splitByDate);
        captureSection.Children.Add(capturePreview);
        var captureActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var chooseCapture = new Button { Content = "Choose folder…", Padding = new Thickness(10, 5, 10, 5) };
        captureActions.Children.Add(chooseCapture);
        captureActions.Children.Add(openCaptureButton);
        captureSection.Children.Add(captureActions);
        panel.Children.Add(WrapSection(captureSection, surface));

        var inboxSection = Section("REVIT HANDOFF COPIES (SEND TO REVIT)", accent, surface);
        inboxSection.Children.Add(new TextBlock
        {
            Text = "When you send an AI result, refined draft or board back to Revit, Studio keeps an image copy and its receipt here after import. Previous handoff folders remain readable.",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6)
        });
        inboxSection.Children.Add(inboxPath);
        inboxSection.Children.Add(inboxInfo);
        var inboxActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var chooseInbox = new Button { Content = "Choose folder…", Padding = new Thickness(10, 5, 10, 5) };
        inboxActions.Children.Add(chooseInbox);
        inboxActions.Children.Add(openInboxButton);
        inboxSection.Children.Add(inboxActions);
        panel.Children.Add(WrapSection(inboxSection, surface));

        var appSection = Section("APP PREFERENCES & CREDENTIALS", accent, surface);
        var appBox = ReadOnlyBox();
        appBox.Text = preferences.SettingsDirectory;
        appSection.Children.Add(appBox);
        appSection.Children.Add(new TextBlock
        {
            Text = "Stores configuration, recent project shortcuts and your encrypted OpenRouter API key. The default Revit handoff folder is also under this location until you choose another drive.",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
        });
        panel.Children.Add(WrapSection(appSection, surface));

        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var close = new Button { Content = "Close", IsCancel = true, Padding = new Thickness(16, 6, 16, 6) };
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(status);
        panel.Children.Add(footer);

        chooseCapture.Click += (_, _) =>
        {
            var picker = new OpenFolderDialog { Title = "Choose default folder for projects and Revit captures" };
            if (Directory.Exists(capturePath.Text)) picker.InitialDirectory = capturePath.Text;
            if (picker.ShowDialog(this) != true) return;
            try
            {
                preferences.SaveRoot(picker.FolderName, splitByDate.IsChecked == true);
                RefreshAll();
                status.Text = "Default project/capture folder updated. Existing projects stay where they were saved.";
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                status.Text = "Could not save this folder. Choose an existing, writable local folder without folder links.";
            }
        };

        splitByDate.Checked += (_, _) => ToggleSplitByDate();
        splitByDate.Unchecked += (_, _) => ToggleSplitByDate();

        chooseInbox.Click += (_, _) =>
        {
            var picker = new OpenFolderDialog { Title = "Choose where Send to Revit stores image copies" };
            if (Directory.Exists(inboxPath.Text)) picker.InitialDirectory = inboxPath.Text;
            if (picker.ShowDialog(this) != true) return;
            try
            {
                preferences.SaveInboxRoot(picker.FolderName);
                RefreshAll();
                status.Text = "Revit handoff folder updated. Existing handoffs stay readable.";
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                status.Text = "Could not change the handoff folder. Choose an existing, writable local folder without folder links.";
            }
        };

        openCaptureButton.Click += (_, _) => OpenInExplorer(capturePath.Text);
        openInboxButton.Click += (_, _) => OpenInExplorer(inboxPath.Text);

        RefreshAll();
    }

    private void ToggleSplitByDate()
    {
        if (syncing) return;
        try
        {
            var current = preferences.GetDestination(useDocument: false);
            if (!current.IsConfigured)
            {
                status.Text = "Choose a default capture folder first before enabling date subfolders.";
                RefreshAll();
                return;
            }
            preferences.SaveRoot(current.Folder, splitByDate.IsChecked == true);
            RefreshAll();
            status.Text = splitByDate.IsChecked == true
                ? "New captures will be grouped into yyyy-MM-dd subfolders."
                : "New captures will be saved directly in the default folder.";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            status.Text = "Could not update date-subfolder setting. Choose a valid folder to repair settings.";
            RefreshAll();
        }
    }

    private void RefreshAll()
    {
        syncing = true;
        try
        {
            try
            {
                var destination = preferences.GetDestination(useDocument: false);
                capturePath.Text = destination.Folder;
                splitByDate.IsChecked = destination.SplitByDate;
                splitByDate.IsEnabled = destination.IsConfigured && Directory.Exists(destination.Folder);
                var drive = CapturePreferences.DescribeLocation(destination.Folder);
                var exists = Directory.Exists(destination.Folder);
                captureInfo.Text = !destination.IsConfigured
                    ? $"Default AppData fallback · {drive.Summary} · Choose a dedicated folder to avoid filling your system drive."
                    : !exists
                        ? $"Configured folder is unavailable · {drive.Summary} · Choose a new folder."
                        : drive.IsSystemDrive
                            ? $"Custom folder on system drive · {drive.Summary}"
                            : $"Custom folder · {drive.Summary}";
                capturePreview.Text = "New captures today: " + CapturePreferences.DestinationFolder(destination, DateOnly.FromDateTime(DateTime.Now));
                openCaptureButton.IsEnabled = exists;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                capturePath.Text = "";
                splitByDate.IsEnabled = false;
                captureInfo.Text = "Saved capture settings are invalid or unreadable. Choose a folder to repair them.";
                capturePreview.Text = "";
                openCaptureButton.IsEnabled = false;
            }

            try
            {
                var inbox = preferences.GetInboxDestination();
                inboxPath.Text = inbox.Folder;
                var drive = CapturePreferences.DescribeLocation(inbox.Folder);
                var exists = Directory.Exists(inbox.Folder);
                inboxInfo.Text = !inbox.IsConfigured
                    ? $"Default AppData fallback · {drive.Summary} · Move to another drive if you send many large boards/renders."
                    : !exists
                        ? $"Configured handoff folder is unavailable · {drive.Summary} · Choose a new folder."
                        : drive.IsSystemDrive
                            ? $"Custom folder on system drive · {drive.Summary}"
                            : $"Custom folder · {drive.Summary}";
                openInboxButton.IsEnabled = exists;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                inboxPath.Text = "";
                inboxInfo.Text = "Saved handoff settings are invalid or unreadable. Choose a folder to repair them.";
                openInboxButton.IsEnabled = false;
            }
        }
        finally { syncing = false; }
    }

    private void OpenInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            status.Text = "Folder does not exist yet.";
            return;
        }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { status.Text = "Could not open folder in Explorer."; }
    }

    private static StackPanel Section(string title, Brush accent, Brush surface)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = title, Foreground = accent, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        return stack;
    }

    private static Border WrapSection(StackPanel content, Brush surface) =>
        new() { Background = surface, CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 10), Child = content };

    private static TextBox ReadOnlyBox() =>
        new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };

    private static TextBlock MutedNote() =>
        new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 3, 0, 0) };
}
