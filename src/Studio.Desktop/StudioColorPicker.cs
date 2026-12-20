using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Studio.Core;

namespace Studio.Desktop;

public sealed class StudioColorPicker : StackPanel
{
    public TextBox HexInput { get; } = new() { Name="LayerColor",MaxLength=7,Width=100 };
    public double OpacityValue => alpha.Value/100;
    public event Action? Changed;
    private StudioColor color=new(40,191,178);
    private double hue,saturation,value;
    private bool syncing;
    private readonly Slider alpha=new() { Name="OpacitySlider",Minimum=0,Maximum=100,Value=100 };
    private readonly Slider brightness=new() { Name="ColorValueSlider",Minimum=0,Maximum=100,Value=100 };
    private readonly ComboBox mode=new() { ItemsSource=new[] { "RGB", "CMYK" },SelectedIndex=0,Width=100,Margin=new Thickness(0,8,0,6) };
    private readonly Slider[] channels=Enumerable.Range(0,4).Select(_=>new Slider { Minimum=0,Maximum=255 }).ToArray();
    private readonly TextBlock[] labels=Enumerable.Range(0,4).Select(_=>new TextBlock { Width=22,VerticalAlignment=VerticalAlignment.Center }).ToArray();
    private readonly TextBlock[] numbers=Enumerable.Range(0,4).Select(_=>new TextBlock { Width=36,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Right }).ToArray();
    private readonly DockPanel[] rows=new DockPanel[4];
    private readonly System.Windows.Shapes.Ellipse marker=new() { Width=10,Height=10,Stroke=Brushes.White,StrokeThickness=2,Fill=Brushes.Transparent,IsHitTestVisible=false };
    private readonly Border swatch=new() { Width=50,Height=28,Margin=new Thickness(8,0,0,0),BorderBrush=Brushes.Gray,BorderThickness=new Thickness(1) };
    private readonly Canvas wheel=new() { Width=164,Height=164,Margin=new Thickness(0,0,0,8),Background=Brushes.Transparent };
    public StudioColorPicker()
    {
        var image=new Image { Source=WheelImage(),Width=164,Height=164 }; wheel.Children.Add(image);wheel.Children.Add(marker);Children.Add(wheel);
        wheel.MouseLeftButtonDown += (_,e)=> { wheel.CaptureMouse();Pick(e.GetPosition(wheel));e.Handled=true; };
        wheel.MouseMove += (_,e)=> { if(wheel.IsMouseCaptured && e.LeftButton==MouseButtonState.Pressed) Pick(e.GetPosition(wheel)); };
        wheel.MouseLeftButtonUp += (_,_)=>wheel.ReleaseMouseCapture();
        var hexRow=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,8) };hexRow.Children.Add(HexInput);hexRow.Children.Add(swatch);Children.Add(hexRow);
        AddSlider("Value",brightness);AddSlider("Opacity",alpha);Children.Add(mode);
        for(int i=0;i<4;i++)
        {
            channels[i].Name="ColorChannel"+i;
            var row=new DockPanel { Margin=new Thickness(0,0,0,5) };rows[i]=row;
            DockPanel.SetDock(labels[i],Dock.Left);row.Children.Add(labels[i]);DockPanel.SetDock(numbers[i],Dock.Right);row.Children.Add(numbers[i]);row.Children.Add(channels[i]);Children.Add(row);
            int index=i;channels[i].ValueChanged += (_,_)=>ChannelChanged(index);
        }
        Children.Add(new TextBlock { Text="CMYK is approximate · no print profile",FontSize=10,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,8) });
        HexInput.TextChanged += (_,_)=>
        {
            if(syncing) return;
            try { color=StudioColor.Parse(HexInput.Text);(hue,saturation,value)=color.Hsv();Sync();Changed?.Invoke(); }
            catch(ArgumentException) { HexInput.ToolTip="Use six hexadecimal digits: #RRGGBB"; }
        };
        mode.SelectionChanged += (_,_)=>Sync();
        brightness.ValueChanged += (_,_)=> { if(syncing) return;value=brightness.Value/100;color=StudioColor.FromHsv(hue,saturation,value);Sync();Changed?.Invoke(); };
        alpha.ValueChanged += (_,_)=> { if(syncing) return;Sync();Changed?.Invoke(); };
        SetColor(color.Hex,1);
    }
    private bool opacityOnly;
    public void SetOpacityOnly(bool enabled)
    {
        opacityOnly = enabled;
        foreach (UIElement child in Children)
            child.Visibility = !enabled || child == alpha.Parent ? Visibility.Visible : Visibility.Collapsed;
        Sync();
    }
    private void AddSlider(string label,Slider slider)
    {
        var row=new DockPanel { Margin=new Thickness(0,0,0,8) };
        var text=new TextBlock { Text=label,Width=55,VerticalAlignment=VerticalAlignment.Center }; DockPanel.SetDock(text,Dock.Left);row.Children.Add(text);
        var number=new TextBlock { Width=36,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Right };
        void Update() => number.Text=$"{slider.Value:0}%";
        slider.ValueChanged += (_,_)=>Update();Update();DockPanel.SetDock(number,Dock.Right);row.Children.Add(number);row.Children.Add(slider);Children.Add(row);
    }
    public void SetColor(string hex,double opacity)
    {
        color=StudioColor.Parse(hex);(hue,saturation,value)=color.Hsv();syncing=true;alpha.Value=Math.Clamp(opacity,0,1)*100;syncing=false;Sync();
    }
    private void Pick(Point point)
    {
        double dx=point.X-82,dy=82-point.Y;
        hue=(Math.Atan2(dy,dx)*180/Math.PI+360)%360;saturation=Math.Min(1,Math.Sqrt(dx*dx+dy*dy)/80);
        color=StudioColor.FromHsv(hue,saturation,value);Sync();Changed?.Invoke();
    }
    private void ChannelChanged(int index)
    {
        if(syncing) return;
        color=mode.SelectedIndex==0 ? new StudioColor((byte)Math.Round(channels[0].Value),(byte)Math.Round(channels[1].Value),(byte)Math.Round(channels[2].Value))
            : StudioColor.FromCmyk(channels[0].Value/100,channels[1].Value/100,channels[2].Value/100,channels[3].Value/100);
        (hue,saturation,value)=color.Hsv();Sync(index);Changed?.Invoke();
    }
    private void Sync(int activeChannel=-1)
    {
        syncing=true;
        try
        {
            HexInput.Text=color.Hex;HexInput.ToolTip="Stored as sRGB #RRGGBB";brightness.Value=value*100;
            swatch.Background=new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha.Value*2.55),color.R,color.G,color.B));
            bool rgb=mode.SelectedIndex==0;double[] values;
            if(rgb) values=[color.R,color.G,color.B,0];else { var (c,m,y,k)=color.Cmyk();values=[c*100,m*100,y*100,k*100]; }
            for(int i=0;i<4;i++)
            {
                rows[i].Visibility=opacityOnly || rgb && i==3 ? Visibility.Collapsed : Visibility.Visible;
                labels[i].Text=(rgb ? "RGB " : "CMYK")[i].ToString();channels[i].Maximum=rgb ? 255 : 100;
                if(activeChannel!=i) channels[i].Value=values[i];numbers[i].Text=$"{channels[i].Value:0}{(rgb ? "" : "%")}";
            }
            Canvas.SetLeft(marker,82+Math.Cos(hue*Math.PI/180)*saturation*80-5);Canvas.SetTop(marker,82-Math.Sin(hue*Math.PI/180)*saturation*80-5);
        }
        finally { syncing=false; }
    }
    private static BitmapSource WheelImage()
    {
        const int size=164;var bytes=new byte[size*size*4];
        for(int y=0;y<size;y++) for(int x=0;x<size;x++)
        {
            double dx=x-82,dy=82-y,sat=Math.Sqrt(dx*dx+dy*dy)/80;if(sat>1) continue;
            var color=StudioColor.FromHsv(Math.Atan2(dy,dx)*180/Math.PI,sat,1);int i=(y*size+x)*4;
            bytes[i]=color.B;bytes[i+1]=color.G;bytes[i+2]=color.R;bytes[i+3]=255;
        }
        var bitmap=BitmapSource.Create(size,size,96,96,PixelFormats.Bgra32,null,bytes,size*4);bitmap.Freeze();return bitmap;
    }
}
