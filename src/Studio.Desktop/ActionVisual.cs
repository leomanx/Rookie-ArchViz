using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Studio.Desktop;

// Vector glyphs retain text labels and scale cleanly at different Windows DPI settings.
public static class ActionVisual
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached("Icon",typeof(Geometry),typeof(ActionVisual));
    public static Geometry? GetIcon(DependencyObject target) => (Geometry?)target.GetValue(IconProperty);
    public static void SetIcon(DependencyObject target, Geometry? value) => target.SetValue(IconProperty,value);
    public const string Folder = "M1,4 L6,4 8,6 17,6 17,15 1,15 Z M1,7 L17,7";
    public const string Render = "M5,2 L16,9 5,16 Z";
    public const string Edit = "M3,12 L12,3 15,6 6,15 2,16 Z M10,5 L13,8";
    public const string Export = "M9,1 L9,11 M5,7 L9,11 13,7 M2,11 L2,16 16,16 16,11";
    public const string Board = "M1,2 L17,2 17,16 1,16 Z M1,6 L17,6 M7,6 L7,16";
    public const string Undo = "M6,3 L2,7 6,11 M2,7 L11,7 C18,7 18,16 11,16";
    public const string Redo = "M12,3 L16,7 12,11 M16,7 L7,7 C0,7 0,16 7,16";
    public const string Stop = "M3,3 L15,3 15,15 3,15 Z";
    public const string Save = "M2,1 L14,1 17,4 17,17 2,17 Z M5,1 L5,6 13,6 13,1 M5,17 L5,11 14,11 14,17";
    public static void Apply(Button button, string group, string glyph)
    {
        button.SetResourceReference(FrameworkElement.StyleProperty,group + "Button");
        SetIcon(button,Geometry.Parse(glyph));
    }
    public static Border Group(string title, string colorKey, UIElement content)
    {
        var stack=new StackPanel();
        var label=new TextBlock { Text=title,FontSize=11,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,9) };
        label.SetResourceReference(TextBlock.ForegroundProperty,colorKey);stack.Children.Add(label);stack.Children.Add(content);
        var border=new Border { Child=stack,Padding=new Thickness(12),CornerRadius=new CornerRadius(9),Margin=new Thickness(0,0,10,10) };
        border.SetResourceReference(Border.BackgroundProperty,"StudioSurface");return border;
    }
}
