using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;
using Studio.Core;

namespace RevitBridge;

internal sealed class CaptureStorageDialog : Window
{
    private readonly CapturePreferences preferences;
    private readonly string? fingerprint;
    private readonly CheckBox documentOnly = new() { Content = "Use this folder for the current Revit project" };
    private readonly CheckBox dated = new() { Content = "Create a subfolder by date (yyyy-MM-dd)" };
    private readonly TextBox folder = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 5) };
    private readonly TextBlock preview = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private bool chosen;

    internal CaptureStorageDialog(IntPtr owner, CapturePreferences preferences, string? fingerprint, string? documentTitle)
    {
        this.preferences = preferences;
        this.fingerprint = fingerprint;
        new WindowInteropHelper(this).Owner = owner;
        Title = "ArchViz Studio · Capture storage";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(18) };
        Content = panel;
        panel.Children.Add(new TextBlock { Text = documentTitle == null ? "Default capture folder" : "Storage for " + documentTitle, TextWrapping = TextWrapping.Wrap });
        documentOnly.IsEnabled = fingerprint != null;
        documentOnly.IsChecked = fingerprint != null;
        panel.Children.Add(documentOnly);
        panel.Children.Add(dated);
        panel.Children.Add(folder);
        panel.Children.Add(preview);
        panel.Children.Add(new TextBlock
        {
            Text = "Revit handoff copies", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 7, 0, 3)
        });
        var inbox = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(inbox);
        var inboxInfo = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 4) };
        panel.Children.Add(inboxInfo);
        var changeInbox = new Button { Content = "Change handoff folder…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 12) };
        panel.Children.Add(changeInbox);
        LoadInbox();

        void LoadInbox()
        {
            try
            {
                var handoff = preferences.GetInboxDestination();
                inbox.Text = handoff.Folder;
                var drive = CapturePreferences.DescribeLocation(handoff.Folder);
                inboxInfo.Text = !handoff.IsConfigured
                    ? $"Default AppData folder ({drive.Summary}). Choose another folder to keep handoff copies off your system drive."
                    : Directory.Exists(handoff.Folder)
                        ? $"Custom handoff folder ({drive.Summary})."
                        : $"Configured handoff folder is unavailable ({drive.Summary}). Choose a new folder.";
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                inbox.Text = "";
                inboxInfo.Text = "Handoff location needs repair. Choose a writable local folder.";
            }
        }

        changeInbox.Click += (_, _) =>
        {
            var picker = new OpenFolderDialog { Title = "Choose where Send to Revit stores image copies" };
            if (Directory.Exists(inbox.Text)) picker.InitialDirectory = inbox.Text;
            if (picker.ShowDialog(this) != true) return;
            try
            {
                preferences.SaveInboxRoot(picker.FolderName);
                LoadInbox();
                status.Text = "New handoffs will go to this folder. Existing handoffs stay where they were saved.";
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            { status.Text = "Could not change the handoff folder. Choose a writable local location."; }
        };
        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        panel.Children.Add(actions);
        var browse = new Button { Content = "Choose folder…", Padding = new Thickness(10, 4, 10, 4) };
        var save = new Button { Content = "Save location", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
        actions.Children.Add(browse); actions.Children.Add(save); actions.Children.Add(cancel);
        panel.Children.Add(status);

        void Refresh()
        {
            if (folder.Text.Length == 0)
            {
                preview.Text = "Choose a destination to see the full save path.";
                save.IsEnabled = false;
                return;
            }
            var destination = new CaptureDestination(folder.Text, dated.IsChecked == true, chosen);
            var drive = CapturePreferences.DescribeLocation(folder.Text);
            preview.Text = "New captures today:\n" + CapturePreferences.DestinationFolder(destination, DateOnly.FromDateTime(DateTime.Now)) +
                $"\n{drive.Summary} · Each capture gets a separate project folder.";
            save.IsEnabled = chosen;
        }

        void LoadScope()
        {
            try
            {
                var destination = preferences.GetDestination(fingerprint, documentOnly.IsChecked == true);
                chosen = destination.IsConfigured && Directory.Exists(destination.Folder);
                folder.Text = chosen ? destination.Folder : "";
                dated.IsChecked = destination.SplitByDate;
                status.Text = destination.IsConfigured && !chosen ? "The saved folder is unavailable. Choose a location." : "";
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                chosen = false;
                folder.Clear();
                status.Text = "Choose a folder to repair the saved location.";
            }
            Refresh();
        }
        documentOnly.Checked += (_, _) => LoadScope();
        documentOnly.Unchecked += (_, _) => LoadScope();
        dated.Checked += (_, _) => Refresh();
        dated.Unchecked += (_, _) => Refresh();
        browse.Click += (_, _) =>
        {
            var picker = new OpenFolderDialog { Title = "Choose a local capture folder" };
            if (Directory.Exists(folder.Text)) picker.InitialDirectory = folder.Text;
            if (picker.ShowDialog(this) != true) return;
            folder.Text = picker.FolderName;
            chosen = true;
            try { Refresh(); }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                chosen = false;
                folder.Clear();
                Refresh();
                status.Text = "Choose an existing local folder without folder links.";
            }
        };
        save.Click += (_, _) =>
        {
            try
            {
                preferences.SaveRoot(folder.Text, dated.IsChecked == true, documentOnly.IsChecked == true ? fingerprint : null);
                DialogResult = true;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            { status.Text = "Could not save this location. Choose a writable local folder."; }
        };
        LoadScope();
    }
}
