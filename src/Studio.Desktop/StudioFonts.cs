using System.Windows.Media;

namespace Studio.Desktop;

public static class StudioFonts
{
    public static readonly string[] Families=["Sarabun","Lato","Crimson Text","Segoe UI"];
    public static FontFamily Resolve(string family)
    {
        var folder=family switch { "Sarabun"=>"Sarabun","Lato"=>"Lato","Crimson Text"=>"CrimsonText",_=>null };
        return folder==null ? new FontFamily("Segoe UI") : new FontFamily(new Uri("pack://application:,,,/Studio.Desktop;component/"),$"Assets/Fonts/{folder}/#{family}");
    }
}
