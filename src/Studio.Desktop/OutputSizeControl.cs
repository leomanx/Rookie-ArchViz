using System.Windows;
using System.Windows.Controls;
using Studio.Core;

namespace Studio.Desktop;

public sealed class OutputSizeControl : StackPanel
{
    private readonly TextBox width=new() { Name="OutputWidth",Width=70 };
    private readonly TextBox height=new() { Name="OutputHeight",Width=70 };
    private readonly TextBox ratio=new() { Text="16:9",Width=65 };
    private readonly ComboBox fit=new() { ItemsSource=new[] { "contain", "cover" },Width=100 };
    private readonly ComboBox background=new() { ItemsSource=new[] { "white","dark","transparent" },Width=110 };
    private readonly ComboBox format=new() { ItemsSource=new[] { "png","jpeg","tiff","bmp" },Width=90 };
    private readonly Slider quality=new() { Name="JpegQualitySlider",Minimum=1,Maximum=100,Value=90,Width=120,IsSnapToTickEnabled=true,TickFrequency=1 };
    public OutputSizeControl(string root)
    {
        var source=ProjectStore.Load(root).Source;var current=OutputSizes.Load(root);
        var preset=new ComboBox { ItemsSource=OutputSizes.Presets,Width=310,Margin=new Thickness(0,0,8,6) };
        var row=new WrapPanel { Margin=new Thickness(0,8,0,0) };Children.Add(row);
        row.Children.Add(preset);Label(row,"W px",width);Label(row,"H px",height);Label(row,"Ratio",ratio);
        var applyRatio=new Button { Content="Use ratio",Margin=new Thickness(8,0,8,6) };row.Children.Add(applyRatio);
        var options=new WrapPanel();Children.Add(options);Label(options,"Fit",fit);Label(options,"Bars",background);Label(options,"Format",format);Label(options,"JPEG quality",quality);
        var qualityLabel=new TextBlock { VerticalAlignment=VerticalAlignment.Center,Width=30 };options.Children.Add(qualityLabel);
        quality.ValueChanged += (_,_)=>qualityLabel.Text=$"{quality.Value:0}";format.SelectionChanged += (_,_)=>quality.IsEnabled=(string)format.SelectedItem=="jpeg";
        var save=new Button { Content="Apply output size",Margin=new Thickness(8,0,0,6) };ActionVisual.Apply(save,"Export",ActionVisual.Save);options.Children.Add(save);
        var note=new TextBlock { TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,8) };Children.Add(note);
        width.Text=current.Width.ToString();height.Text=current.Height.ToString();fit.SelectedItem=current.Fit;background.SelectedItem=current.Background=="#FFFFFF" ? "white" : current.Background;
        format.SelectedItem=current.Format;quality.Value=current.JpegQuality;qualityLabel.Text=current.JpegQuality.ToString();
        note.Text=$"Saved export: {current.Width} × {current.Height} px · {current.Fit}. Contain adds bars; Cover crops centrally. Source and object coordinates stay unchanged.";
        preset.SelectionChanged += (_,_)=> { if(preset.SelectedItem is OutputPreset p) { width.Text=(p.Width==0 ? source.Width : p.Width).ToString();height.Text=(p.Height==0 ? source.Height : p.Height).ToString();ratio.Text=$"{width.Text}:{height.Text}"; } };
        applyRatio.Click += (_,_)=>
        {
            var parts=ratio.Text.Split(':');
            if(parts.Length!=2 || !double.TryParse(parts[0],System.Globalization.CultureInfo.InvariantCulture,out var a) || !double.TryParse(parts[1],System.Globalization.CultureInfo.InvariantCulture,out var b) || !double.IsFinite(a) || !double.IsFinite(b) || a<=0 || b<=0 || !int.TryParse(width.Text,out var w)) { note.Text="Use a positive ratio such as 16:9 and a pixel width.";return; }
            double h=Math.Round(w*b/a);if(h is <1 or >32768) { note.Text="Ratio produces an invalid height.";return; }height.Text=((int)h).ToString();
        };
        save.Click += (_,_)=>
        {
            try { var value=new OutputSize(1,int.Parse(width.Text),int.Parse(height.Text),(string)fit.SelectedItem,(string)background.SelectedItem,(string)format.SelectedItem,(int)quality.Value);OutputSizes.Save(root,value);note.Text=$"Saved export: {value.Width} × {value.Height} px · {value.Fit} · {value.Format}. Source unchanged."; }
            catch { note.Text="Choose valid pixel dimensions (up to 40 MP) and Apply again."; }
        };
    }
    private static void Label(Panel row,string title,UIElement control)
    {
        row.Children.Add(new TextBlock { Text=title,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,6,6) });row.Children.Add(control);
    }
}
