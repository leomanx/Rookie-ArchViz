using System.Windows;
namespace Studio.Desktop;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 3 && e.Args[0] == "--export-board")
        {
            try { PresentationRenderer.ExportPng(e.Args[1], Studio.Core.Presentation.Load(e.Args[1]), e.Args[2]); Shutdown(0); }
            catch { Shutdown(1); }
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] is "--open-board" or "--open-editor")
        {
            try { StudioWindow board = e.Args[0]=="--open-editor" ? new ImageEditorWindow(e.Args[1]) : new PresentationWindow(e.Args[1]); MainWindow = board; board.Show(); }
            catch { MessageBox.Show("Cannot open board. Check project recipes and image assets."); Shutdown(1); }
            return;
        }
        var window = new MainWindow(); MainWindow = window; window.Show();
        if (e.Args.Length == 1) window.OpenProject(e.Args[0]);
        else if (e.Args.Length > 1) MessageBox.Show("Pass one Studio project directory.");
    }
}
