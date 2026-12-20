using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Studio.Desktop;

// View-only transform: never changes export dimensions or saved object coordinates.
public sealed class ZoomViewport : Border
{
    private readonly UIElement surface;
    private Matrix matrix = Matrix.Identity;
    private Point? pan;
    public ZoomViewport(UIElement surface)
    {
        this.surface = surface; Child = surface; ClipToBounds = true; Focusable = true;
        Background = (Brush?)TryFindResource("StudioCanvas") ?? Brushes.Black;
        PreviewMouseWheel += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            var factor = e.Delta > 0 ? 1.2 : 1/1.2;
            if (matrix.M11 * factor is < .25 or > 8) return;
            var point = e.GetPosition(this); matrix.ScaleAt(factor,factor,point.X,point.Y); Update(); e.Handled = true;
        };
        PreviewMouseDown += (_, e) => { if(e.ChangedButton == MouseButton.Middle) { pan = e.GetPosition(this); CaptureMouse(); e.Handled=true; } };
        PreviewMouseMove += (_, e) => { if(pan is { } start) { var end=e.GetPosition(this); matrix.Translate(end.X-start.X,end.Y-start.Y); pan=end; Update(); e.Handled=true; } };
        PreviewMouseUp += (_, e) => { if(e.ChangedButton == MouseButton.Middle && pan != null) { pan=null; ReleaseMouseCapture(); e.Handled=true; } };
        LostMouseCapture += (_,_) => pan=null;
    }
    public void Fit() { matrix=Matrix.Identity; Update(); }
    private void Update() => surface.RenderTransform=new MatrixTransform(matrix);
}
