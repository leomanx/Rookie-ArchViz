using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Studio.Desktop;

// Implicit Window styles do not automatically apply to custom Window subclasses.
// Apply the shared style to the actual top-level window, including its outer client area.
public class StudioWindow : Window
{
    public StudioWindow()
    {
        SetResourceReference(StyleProperty, typeof(Window));
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Studio.Desktop;component/Assets/Studio.png"));
        SourceInitialized += (_, _) =>
        {
            if (!OperatingSystem.IsWindows()) return;
            try { int dark = 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int)); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        };
    }
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
