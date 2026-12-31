using System;
using System.Windows;
using System.IO;
using System.Resources;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;

namespace H.UI;

/// <summary>Bundled OFL Vazirmatn, with OS fallbacks for glyphs the font does not cover.</summary>
public static class Typography
{
    public const string FamilyReference = "/H.UI;component/Fonts/#Vazirmatn, Segoe UI, Tahoma";
    private static readonly Lazy<FontFamily> Family=new(()=>new FontFamily(new Uri("pack://application:,,,/"),FamilyReference));
    public static FontFamily Default => Family.Value;

    public static string ApplyWebFont(string page)
    {
        if(!page.Contains("<style>",StringComparison.Ordinal))return page;
        // The only data is the bundled public OFL font; no new routes or network requests.
        var resources=new ResourceManager("H.UI.g",typeof(Typography).Assembly);
        using var stream=resources.GetStream("fonts/vazirmatn-regular.ttf",CultureInfo.InvariantCulture)
            ?? throw new InvalidOperationException("Missing packaged Vazirmatn");
        using var bytes=new MemoryStream();stream.CopyTo(bytes);
        var font=Convert.ToBase64String(bytes.ToArray());
        const string css="html{scrollbar-width:thin;scrollbar-color:#8499ae transparent}body,button,input,textarea,select{font-family:Vazirmatn,Tahoma,sans-serif !important}";
        return page.Replace("<style>","<style>@font-face{font-family:Vazirmatn;src:url(data:font/ttf;base64,"+font+") format('truetype');font-weight:400;font-display:swap}"+css,StringComparison.Ordinal);
    }
    internal static void Apply(Control control)
    {
        // Do not replace deliberately selected symbol, icon, monospace or custom fonts.
        var source = control.FontFamily.Source;
        if (source.StartsWith("Segoe UI", StringComparison.OrdinalIgnoreCase)
            && !source.Contains("Emoji", StringComparison.OrdinalIgnoreCase)
            && !source.Contains("Symbol", StringComparison.OrdinalIgnoreCase)
            || source.Equals("Tahoma", StringComparison.OrdinalIgnoreCase)
            || DependencyPropertyHelper.GetValueSource(control, Control.FontFamilyProperty).BaseValueSource == BaseValueSource.Default)
            control.SetCurrentValue(Control.FontFamilyProperty, Default);
    }
}
