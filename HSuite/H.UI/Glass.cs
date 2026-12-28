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
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window,object> attached=new();
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int length);
    static bool installed;
    public static void Install(bool dark=false)
    {
        if(installed) return;
        installed=true;
        EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,
            new RoutedEventHandler((obj,e)=>{
                if(obj is Window w && ReferenceEquals(e.OriginalSource,w) && !attached.TryGetValue(w,out _))
                    Attach(w,dark);
            }),true);
    }
    static bool Native(Window w,bool dark)
    {
        if(w.AllowsTransparency || SystemParameters.HighContrast || !OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return false;
        var hwnd=new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if(hwnd==IntPtr.Zero)return false;
        int corners=2,night=dark?1:0,backdrop=3;
        DwmSetWindowAttribute(hwnd,33,ref corners,4);
        DwmSetWindowAttribute(hwnd,20,ref night,4);
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621))return false;
        if(DwmSetWindowAttribute(hwnd,38,ref backdrop,4)!=0)return false;
        var source=System.Windows.Interop.HwndSource.FromHwnd(hwnd);
        if(source?.CompositionTarget==null)return false;
        source.CompositionTarget.BackgroundColor=Colors.Transparent;
        return true;
    }
    public static void Attach(Window window,bool dark=false)
    {
        if(attached.TryGetValue(window,out _))return;
        attached.Add(window,new object());
        bool native=Native(window,dark);
        bool? last=null;
        void Paint()
        {
            var violet=Bus.Violet;
            if(last==violet) return;
            last=violet;
            var fill=Surface(dark,violet).Clone();
            if(native)fill.Opacity=.79;
            if(!window.AllowsTransparency && !SystemParameters.HighContrast)
            {
                window.SetCurrentValue(Window.BackgroundProperty,fill);
                window.SetCurrentValue(Window.ForegroundProperty,dark?Brushes.White:Brushes.MidnightBlue);
            }
            window.Resources["SuiteCard"]=new SolidColorBrush(Color.FromArgb(48,255,255,255));
            window.Resources["SuiteRim"]=new SolidColorBrush(Color.FromArgb(100,255,255,255));
            window.Resources["PrimaryBrush"]=new SolidColorBrush(violet?Color.FromRgb(193,149,255):Color.FromRgb(50,207,194));
        }
        window.SourceInitialized+=(_,_)=>{native=Native(window,dark);last=null;Paint();};
        Paint();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(3)};
        timer.Tick+=(_,_)=>Paint();
        window.Closed+=(_,_)=>timer.Stop();
        window.IsVisibleChanged+=(_,_)=>timer.IsEnabled=window.IsVisible;
        timer.IsEnabled=window.IsVisible;
    }
}