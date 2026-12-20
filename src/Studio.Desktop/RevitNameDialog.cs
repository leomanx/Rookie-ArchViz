using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Studio.Core;

namespace Studio.Desktop;

internal sealed class RevitNameDialog : StudioWindow
{
    private readonly CapturePreferences preferences;
    private readonly TextBox label;
    private readonly ComboBox format = new() { ItemsSource = new[] { "Name · stage · number", "Name · stage · date · number" }, SelectedIndex = 0 };
    private readonly TextBox handoffPath = new() { TextWrapping = TextWrapping.Wrap, IsReadOnly = true, Margin = new Thickness(0, 4, 0, 4) };
    private readonly TextBlock handoffInfo = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock preview = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12) };
    private readonly Button send = new() { Content = "Queue for Revit", IsDefault = true };
    private readonly string stage;
    private bool handoffReady;

    public string Label => label.Text.Trim();
    public bool IncludeDate => format.SelectedIndex == 1;

    public RevitNameDialog(Window? owner, string suggestedLabel, string stage, CapturePreferences? preferences = null)
    {
        this.preferences = preferences ?? CapturePreferences.ForCurrentUser();
        this.stage = stage;
        Owner = owner;
        Title = "Name image for Revit";
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        var muted = (Brush?)TryFindResource("StudioMuted") ?? Brushes.Gray;
        handoffInfo.Foreground = muted;

        var panel = new StackPanel { Margin = new Thickness(20) };
        Content = panel;
        label = new TextBox { Text = suggestedLabel[..Math.Min(suggestedLabel.Length, 60)], MaxLength = 60, Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(new Label { Content = "Source view or image title", Target = label });
        panel.Children.Add(label);
        panel.Children.Add(new Label { Content = "Name format", Target = format });
        panel.Children.Add(format);
        panel.Children.Add(preview);

        var handoffHeader = new DockPanel();
        var changeFolder = new Button { Content = "Change folder…", Padding = new Thickness(8, 3, 8, 3) };
        DockPanel.SetDock(changeFolder, Dock.Right);
        handoffHeader.Children.Add(changeFolder);
        handoffHeader.Children.Add(new TextBlock { Text = "Revit handoff folder (image copy saved here)", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(handoffHeader);
        panel.Children.Add(handoffPath);
        panel.Children.Add(handoffInfo);

        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(actions);
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        ActionVisual.Apply(send, "Export", ActionVisual.Export);
        actions.Children.Add(send);
        actions.Children.Add(cancel);

        changeFolder.Click += (_, _) =>
        {
            var picker = new OpenFolderDialog { Title = "Choose where Send to Revit stores image copies" };
            if (Directory.Exists(handoffPath.Text)) picker.InitialDirectory = handoffPath.Text;
            if (picker.ShowDialog(this) != true) return;
            try
            {
                this.preferences.SaveInboxRoot(picker.FolderName);
                LoadHandoff();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                handoffInfo.Text = "Could not change the handoff folder. Choose an existing, writable local folder without folder links.";
            }
        };

        send.Click += (_, _) => DialogResult = true;
        label.TextChanged += (_, _) => Refresh();
        format.SelectionChanged += (_, _) => Refresh();
        LoadHandoff();
    }

    private void LoadHandoff()
    {
        try
        {
            var inbox = preferences.GetInboxDestination();
            handoffPath.Text = inbox.Folder;
            var drive = CapturePreferences.DescribeLocation(inbox.Folder);
            var missingCustom = inbox.IsConfigured && !Directory.Exists(inbox.Folder);
            handoffReady = !missingCustom;
            handoffInfo.Text = missingCustom
                ? $"Configured handoff folder is unavailable ({drive.Summary}). Choose a new folder before queueing."
                : !inbox.IsConfigured
                    ? $"Default AppData folder · {drive.Summary} · Click Change folder… to store copies on another drive."
                    : $"Custom handoff folder · {drive.Summary}";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            handoffPath.Text = "";
            handoffReady = false;
            handoffInfo.Text = "Handoff folder setting is invalid. Click Change folder… to choose a writable local folder.";
        }
        Refresh();
    }

    private void Refresh()
    {
        send.IsEnabled = Label.Length > 0 && handoffReady;
        preview.Text = RevitReturn.NamePreview(Label, stage, IncludeDate, DateTimeOffset.UtcNow);
    }
}
