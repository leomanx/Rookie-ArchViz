namespace Studio.Core;

// RGB is the stored sRGB working color. CMYK is an unprofiled editing approximation.
public readonly record struct StudioColor(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";
    public static StudioColor Parse(string hex)
    {
        if(hex.Length != 7 || hex[0]!='#' || !hex[1..].All(Uri.IsHexDigit)) throw new ArgumentException("Use #RRGGBB.");
        return new(Convert.ToByte(hex[1..3],16),Convert.ToByte(hex[3..5],16),Convert.ToByte(hex[5..7],16));
    }
    private static byte Channel(double value) => (byte)Math.Clamp((int)Math.Round(value*255),0,255);
    public static StudioColor FromHsv(double hue,double saturation,double value)
    {
        hue=((hue%360)+360)%360; saturation=Math.Clamp(saturation,0,1);value=Math.Clamp(value,0,1);
        double c=value*saturation,x=c*(1-Math.Abs(hue/60%2-1)),m=value-c;
        var (r,g,b)=hue switch { <60 => (c,x,0d),<120 => (x,c,0d),<180 => (0d,c,x),<240 => (0d,x,c),<300 => (x,0d,c),_ => (c,0d,x) };
        return new(Channel(r+m),Channel(g+m),Channel(b+m));
    }
    public (double Hue,double Saturation,double Value) Hsv()
    {
        double r=R/255d,g=G/255d,b=B/255d,max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b)),delta=max-min;
        double hue=delta==0 ? 0 : max==r ? 60*((g-b)/delta%6) : max==g ? 60*((b-r)/delta+2) : 60*((r-g)/delta+4);
        return ((hue+360)%360,max==0 ? 0 : delta/max,max);
    }
    public (double C,double M,double Y,double K) Cmyk()
    {
        double r=R/255d,g=G/255d,b=B/255d,k=1-Math.Max(r,Math.Max(g,b));
        return k>=1 ? (0,0,0,1) : ((1-r-k)/(1-k),(1-g-k)/(1-k),(1-b-k)/(1-k),k);
    }
    public static StudioColor FromCmyk(double c,double m,double y,double k)
        => new(Channel((1-Math.Clamp(c,0,1))*(1-Math.Clamp(k,0,1))),Channel((1-Math.Clamp(m,0,1))*(1-Math.Clamp(k,0,1))),Channel((1-Math.Clamp(y,0,1))*(1-Math.Clamp(k,0,1))));
}
