namespace Studio.Core;

public static class PresentationTools
{
    public static PresentationLayer? HitTest(IEnumerable<PresentationLayer> layers, double x, double y)
        => layers.Reverse().FirstOrDefault(l => l.Visible && Contains(l,x,y));
    public static bool Contains(PresentationLayer layer, double x, double y)
    {
        double radians=-layer.Rotation*Math.PI/180, dx=x-layer.X-layer.Width/2, dy=y-layer.Y-layer.Height/2;
        double localX=dx*Math.Cos(radians)-dy*Math.Sin(radians)+layer.Width/2;
        double localY=dx*Math.Sin(radians)+dy*Math.Cos(radians)+layer.Height/2;
        return localX >= 0 && localY >= 0 && localX <= layer.Width && localY <= layer.Height;
    }
    public static PresentationLayer Move(PresentationLayer layer, double dx, double dy, int grid = 0)
    {
        if (layer.Locked) return layer;
        double Snap(double n) => grid > 0 ? Math.Round(n/grid)*grid : n;
        return layer with { X=Math.Clamp(Snap(layer.X+dx),-32768,32768),Y=Math.Clamp(Snap(layer.Y+dy),-32768,32768) };
    }
    public static PresentationLayer Align(PresentationLayer layer, string edge, double width, double height)
    {
        if(layer.Locked) return layer;
        double radians=layer.Rotation*Math.PI/180;
        double halfWidth=(Math.Abs(layer.Width*Math.Cos(radians))+Math.Abs(layer.Height*Math.Sin(radians)))/2;
        double halfHeight=(Math.Abs(layer.Width*Math.Sin(radians))+Math.Abs(layer.Height*Math.Cos(radians)))/2;
        return edge switch
        {
            "Left" => layer with { X=halfWidth-layer.Width/2 },
            "Center" => layer with { X=(width-layer.Width)/2 },
            "Right" => layer with { X=width-halfWidth-layer.Width/2 },
            "Top" => layer with { Y=halfHeight-layer.Height/2 },
            "Middle" => layer with { Y=(height-layer.Height)/2 },
            "Bottom" => layer with { Y=height-halfHeight-layer.Height/2 },
            _ => throw new ArgumentException("Unknown alignment.")
        };
    }
    public static PresentationLayer FitImage(PresentationLayer layer)
    {
        if(layer.Locked || layer.Asset is not { } asset) return layer;
        double ratio=Math.Min(layer.Width/asset.Width,layer.Height/asset.Height),width=asset.Width*ratio,height=asset.Height*ratio;
        return layer with { X=layer.X+(layer.Width-width)/2,Y=layer.Y+(layer.Height-height)/2,Width=width,Height=height };
    }
}
