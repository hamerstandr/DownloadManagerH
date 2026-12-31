using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
namespace H.UI;

public static class SuiteControls
{
    public const string DictionaryUri="pack://application:,,,/H.UI;component/SuiteControls.xaml";
    internal static void Install(bool dark)
    {
        if(Application.Current is not {} app)return;
        // App.xaml may replace the resources created in an Application constructor.
        if(!app.Resources.MergedDictionaries.Any(d=>d.Source?.OriginalString.Contains("H.UI;component/SuiteControls.xaml",StringComparison.OrdinalIgnoreCase)==true))
            app.Resources.MergedDictionaries.Insert(0,new ResourceDictionary{Source=new Uri(DictionaryUri)});
        ApplyPalette(app.Resources,dark);
    }
    public static void ApplyPalette(ResourceDictionary resources,bool dark)
    {
        void Color(string key,string value)=>resources[key]=new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(value));
        Color("SuiteTabFill",dark?"#273B53":"#EAF0F8");Color("SuiteTabInk",dark?"#EDF5FF":"#23314A");
        Color("SuiteTabRim",dark?"#536B85":"#B8C4DA");Color("SuiteTabHover",dark?"#344D67":"#DDE4FA");
        Color("SuiteTabSelected",dark?"#245E65":"#5149A0");Color("SuiteTabSelectedInk","#FFFFFF");
        Color("SuiteScrollThumb",dark?"#8EA8C0":"#64758C");Color("SuiteScrollTrack",dark?"#284D6781":"#2090A4B5");
    }
}
