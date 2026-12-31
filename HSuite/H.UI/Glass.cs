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
        var top = dark ? (violet ? "#502F70":"#136575") : (violet ? "#E3D8FF":"#BAEDE9");
        var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top),
            (Color)ColorConverter.ConvertFromString(dark?"#49356C":"#EBF2FF"),48);
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(dark?"#152439":"#F9FCFF"),.58));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(dark?"#22294C":"#E3E1FF"),.81));
        brush.Freeze();
        return brush;
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window,object> attached=new();
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int length);
    static bool installed;
    static readonly Lazy<System.Windows.Controls.ControlTemplate> SwitchTemplate=new(()=>
        (System.Windows.Controls.ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
            xmlns:sys="clr-namespace:System;assembly=mscorlib" TargetType="CheckBox">
          <ControlTemplate.Resources>
            <DataTemplate DataType="{x:Type sys:String}">
              <TextBlock Text="{Binding}" TextWrapping="Wrap"/>
            </DataTemplate>
          </ControlTemplate.Resources>
          <Border x:Name="Focus" BorderThickness="1" CornerRadius="7" Padding="2" Background="Transparent">
            <DockPanel>
              <Border x:Name="Track" Background="#536478" Width="38" Height="22" CornerRadius="11" VerticalAlignment="Center">
                <Ellipse x:Name="Thumb" Width="16" Height="16" Fill="White" HorizontalAlignment="Left" Margin="3,0"/>
              </Border>
              <ContentPresenter Margin="7,0" VerticalAlignment="Center" RecognizesAccessKey="True"/>
            </DockPanel>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="Track" Property="Background" Value="#007D73"/>
              <Setter TargetName="Thumb" Property="HorizontalAlignment" Value="Right"/>
            </Trigger>
            <Trigger Property="IsChecked" Value="{x:Null}"><Setter TargetName="Thumb" Property="HorizontalAlignment" Value="Center"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Focus" Property="BorderBrush" Value="{Binding Foreground, RelativeSource={RelativeSource TemplatedParent}}"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Focus" Property="Opacity" Value=".55"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """));

    public static void Install(bool dark=false)
    {
        if(installed) return;
        installed=true;
        SuiteControls.Install(dark);
        foreach(var type in new[]{typeof(System.Windows.Controls.ContextMenu),typeof(System.Windows.Controls.ToolTip)})
            EventManager.RegisterClassHandler(type,FrameworkElement.LoadedEvent,new RoutedEventHandler((obj,e)=>{
                if(obj is System.Windows.Controls.Control c && ReferenceEquals(e.OriginalSource,c))Typography.Apply(c);
            }),true);
        // A theme or window may supply its own CheckBox style. Preserve its bindings
        // and commands while presenting one switch template across WPF apps.
        System.Windows.Controls.Control.TemplateProperty.OverrideMetadata(
            typeof(System.Windows.Controls.CheckBox),
            new FrameworkPropertyMetadata(null,null,(_,template)=>
                SystemParameters.HighContrast ? template : SwitchTemplate.Value));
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
        Typography.Apply(window);
        bool native=Native(window,dark);
        (bool Violet,bool HighContrast)? last=null;
        void Paint()
        {
            var violet=Bus.Violet;
            var high=SystemParameters.HighContrast;
            if(last==(violet,high)) return;
            last=(violet,high);
            var fill=Surface(dark,violet).Clone();
            if(native)fill.Opacity=.79;
            if(!window.AllowsTransparency && !SystemParameters.HighContrast)
            {
                window.SetCurrentValue(Window.BackgroundProperty,fill);
                window.SetCurrentValue(Window.ForegroundProperty,dark?Brushes.White:Brushes.MidnightBlue);
            }
            if(high && !window.AllowsTransparency)
            {
                window.SetCurrentValue(Window.BackgroundProperty,SystemColors.WindowBrush);
                window.SetCurrentValue(Window.ForegroundProperty,SystemColors.WindowTextBrush);
            }
            window.Resources["SuiteCard"]=high?SystemColors.WindowBrush:new SolidColorBrush(Color.FromArgb(48,255,255,255));
            window.Resources["SuiteRim"]=high?SystemColors.WindowTextBrush:new SolidColorBrush(Color.FromArgb(100,255,255,255));
            window.Resources["PrimaryBrush"]=high?SystemColors.HighlightBrush:new SolidColorBrush(violet?Color.FromRgb(193,149,255):Color.FromRgb(50,207,194));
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