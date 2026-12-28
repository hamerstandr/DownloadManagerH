using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using H.Core;
namespace H.UI;
public static class Glass
{
    public static LinearGradientBrush Surface(bool dark,bool violet)
    {
        var top = dark ? (violet ? "#502F70":"#0F5260") : (violet ? "#E3D8FF":"#BAEDE9");
        var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top),
            (Color)ColorConverter.ConvertFromString(dark?"#151B39":"#EBF2FF"),48);
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(dark?"#152439":"#F9FCFF"),.58));
        brush.Freeze();
        return brush;
    }
    public static void Attach(Window window,bool dark=false)
    {
        bool? last=null;
        void Paint()
        {
            var violet=Bus.Violet;
            if(last==violet) return;
            last=violet;
            window.Background=Surface(dark,violet);
            window.Resources["PrimaryBrush"]=new SolidColorBrush(violet?Color.FromRgb(193,149,255):Color.FromRgb(50,207,194));
        }
        Paint();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(3)};
        timer.Tick+=(_,_)=>Paint();
        window.Closed+=(_,_)=>timer.Stop();
        timer.Start();
    }
}