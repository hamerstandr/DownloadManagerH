using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using DownloadManagerH.Models;

internal static class Program
{
 static readonly HashSet<string> Events = new() {"Click","SelectionChanged","TextChanged","MouseDoubleClick","KeyDown","KeyUp","LoadingRow","ContextMenuOpening","Loaded","Checked","Unchecked","PreviewKeyDown","MouseDown","MouseUp","MouseLeftButtonDown","ValueChanged","Closing","Closed","Drop","DragOver","SelectedDateChanged","RequestNavigate","MouseEnter","MouseLeave"};
 private sealed class LinkFixture { public bool IsSelected {get;set;} public string Url {get;set;}=""; public string FileType {get;set;}=""; }
 static readonly string LongName = "فایل-آموزشی-طولانی-برای-آزمون-نمایش-کامل-نام-در-پنجره-مدیر-دانلود-2026-example-large-file.zip";
 static readonly (string path,int width,int height)[] Views = {
  ("Windows/MainWindow.xaml",760,480),("Windows/SettingsWindow.xaml",530,460),("Windows/Dialog/InputDialog.xaml",490,460),("Windows/Dialog/BulkAddDialog.xaml",580,480),("Windows/Dialog/CompletDialog.xaml",550,400),
  ("Windows/Dialog/FileIntegrityDialog.xaml",520,460),("Windows/DownloadDetailsWindow.xaml",580,460),("Windows/GroupManagerWindow.xaml",720,520),("Windows/ResourceTestWindow.xaml",580,460),("Windows/LogViewerWindow.xaml",650,540),
  ("Windows/AboutWindow.xaml",420,350),("Windows/Dialog/CustomInputBox.xaml",390,300),("Windows/Dialog/CustomMessageBox.xaml",430,300),("Windows/Dialog/FileConflictDialog.xaml",460,280),("Controls/ColorDialogWindow.xaml",380,550)
 };
 [STAThread] static int Main(string[] args)
 {
  if(args.Length!=2){Console.Error.WriteLine("usage: visual QA <source-dir> <output-dir>");return 2;}
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  DownloadManagerH.App.appName = "HSuite-VisualQA-" + Guid.NewGuid().ToString("N");
  Settings.MonitorClipboard = false;
  Settings.DefaultDownloadPath = Path.GetFullPath(args[1]);
  H.UI.Glass.Install();
  Directory.CreateDirectory(args[1]);
  app.Resources["GroupColorConverter"]=new GroupColorConverter();app.Resources["StatusColorConverter"]=new StatusColorConverter();app.Resources["CompletedOnlyConverter"]=new CompletedOnlyConverter();
  int failed=0,passed=0;
  foreach(var theme in new[]{"ModernThemeEnhanced","DarkTheme"})
  {
   app.Resources.MergedDictionaries.Clear();
   foreach(var name in new[]{"ModernTheme","ColorfulIcons","DownloadGlass",theme})
    app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/DownloadManagerH;component/res/"+name+".xaml")});
   try { CheckPersianFields(args[0],theme); }
   catch(Exception error) { Console.Error.WriteLine("FAIL Persian fields: "+error); failed++; }
   foreach(var large in new[]{false,true})
   foreach(var (view,w,h) in Views)
   {
    var width=large?w+380:w; var height=large?h+240:h;
    var name=Path.GetFileNameWithoutExtension(view);
    try
    {
     var window=Load(Path.Combine(args[0],view));
     if(!window.FontFamily.Source.Contains("#Vazirmatn"))throw new Exception("Missing Vazirmatn on "+name);
     if(window.Icon is not BitmapSource icon || icon.PixelWidth<16)throw new Exception("Invalid suite icon");
     Seed(window,name);
     var root=(FrameworkElement)window.Content;
     window.Width=width;window.Height=height;
     Layout(root,width,height);
     var tabs=Descendants<TabControl>(root).FirstOrDefault();
     int tabCount=name=="MainWindow"?1:tabs?.Items.Count??1;
     for(int tab=0;tab<tabCount;tab++)
     {
      if(tabs!=null){tabs.SelectedIndex=tab;Layout(root,width,height);}
      var state=tabCount>1?"-tab"+(tab+1):"";
      if(name=="CompletDialog")
      {
       var field=(TextBox)window.FindName("txtFileName");
       var host=(ScrollViewer)field.Template.FindName("PART_ContentHost",field);
       if(field.TextWrapping!=TextWrapping.Wrap || field.LineCount < (large ? 1 : 2) || host.ScrollableWidth>1 || host.ScrollableHeight>1)
        throw new Exception($"Clipped filename: {field.LineCount} lines; overflow {host.ScrollableHeight}");
       var bar=Descendants<System.Windows.Controls.Primitives.ScrollBar>(root).FirstOrDefault(b=>b.IsEnabled && b.ActualHeight>30 && b.Orientation==Orientation.Vertical);
       if(!large && (bar==null || bar.Template.FindName("grip",bar)==null)) throw new Exception("Missing rounded scrollbar");
      }
      var (buttons,labels)=CheckButtons(root);
      Render(root,Path.Combine(args[1],theme+(large?"-wide-":"-")+name+state+".png"),width-16,height-42);
      if(name=="DownloadDetailsWindow" && tab==0)
      {
       var item=(DownloadItem)window.DataContext;
       item.TotalBytes=2*1024*1024;item.DownloadedBytes=1024*1024;item.Speed="128 KB/s";
       if(item.RemainingTime!="00:00:08")throw new Exception("KB/s time estimate");
       var meter=(DownloadManager.Controls.ProgressBarWithText)window.FindName("mainProgress");
       foreach(var (status,value,key) in new[]{(DownloadStatus.Downloading,50,"DmInfoText"),(DownloadStatus.Paused,50,"DmWarnText"),(DownloadStatus.Failed,50,"DmDanger"),(DownloadStatus.Completed,100,"DmSuccess")})
       {
        item.Status=status;item.Progress=value;
        ((TextBlock)window.FindName("txtRemaining")).Text=item.RemainingTime;
        ((TextBlock)window.FindName("txtSpeed")).Text=status==DownloadStatus.Downloading?item.Speed:"—";
        Layout(root,width,height);
        var bar=Descendants<ProgressBar>(meter).Single();
        if(bar.FlowDirection!=FlowDirection.LeftToRight || bar.Value!=value || bar.Foreground.ToString()!=window.FindResource(key).ToString() ||
           Descendants<TextBlock>(meter).Single().Text!=value+"%")throw new Exception("Meter "+status);
        var indicator=(FrameworkElement)bar.Template.FindName("PART_Indicator",bar);
        if(Math.Abs(indicator.ActualWidth-bar.ActualWidth*value/100)>2)throw new Exception("Fill width");
        if(status==DownloadStatus.Completed)
        {
         var button=(Button)window.FindName("btnToggleDownload");
         var mark=Descendants<System.Windows.Shapes.Rectangle>(button).Single(r=>r.OpacityMask is ImageBrush);
         if(mark.FlowDirection!=FlowDirection.LeftToRight || mark.ActualWidth!=mark.ActualHeight || button.IsEnabled)throw new Exception("Completion glyph");
        }
        Render(root,Path.Combine(args[1],$"{theme}-{width}-{status}-meter.png"),width-16,height-42);
       }
       item.IsLengthUnknown=true;item.Status=DownloadStatus.Downloading;Layout(root,width,height);
       if(meter.Visibility!=Visibility.Collapsed || item.RemainingTime!="—")throw new Exception("Unknown length");
      }
      if(name=="BulkAddDialog")
      {
       var box=(CheckBox)window.FindName("startImmediately");
       box.IsChecked=true;box.ApplyTemplate();Layout(root,width,height);
       var glyph=box.Template?.FindName("checkMark",box) as FrameworkElement ?? Descendants<System.Windows.Shapes.Rectangle>(box).FirstOrDefault(r=>r.Name=="checkMark") ?? throw new Exception("Missing check glyph: style="+ReferenceEquals(box.Style,window.FindResource("DmCheckBox"))+" template="+ReferenceEquals(box.Template,window.FindResource("DmCheckTemplate"))+" children="+VisualTreeHelper.GetChildrenCount(box)+" size="+box.ActualWidth+"x"+box.ActualHeight+" visibility="+box.Visibility);
       if(glyph.FlowDirection!=FlowDirection.LeftToRight||glyph.Visibility!=Visibility.Visible||glyph.ActualWidth<16)throw new Exception("RTL tick");
       var rowCheck=Descendants<CheckBox>((DataGrid)window.FindName("dgLinks")).FirstOrDefault() ?? throw new Exception("Missing row checkbox");
       rowCheck.ApplyTemplate();var rowGlyph=Descendants<System.Windows.Shapes.Rectangle>(rowCheck).FirstOrDefault(r=>r.Name=="checkMark") ?? throw new Exception("Missing row checkmark");
       if(rowGlyph.FlowDirection!=FlowDirection.LeftToRight||rowGlyph.Visibility!=Visibility.Visible)throw new Exception("RTL row tick");
       var links=(DataGrid)window.FindName("dgLinks");var top=rowCheck.TranslatePoint(new Point(0,0),links).Y;
       if(top<0||top+rowCheck.ActualHeight>links.ActualHeight+1)throw new Exception("Clipped group-selection row");


       Render(root,Path.Combine(args[1],$"{theme}-{width}-checked.png"),width-16,height-42);
      }
      if(name=="MainWindow")
      {
       var queue=(DataGrid)window.FindName("dgDownloads");
       foreach(var direction in new[]{FlowDirection.LeftToRight,FlowDirection.RightToLeft})
       foreach(var selected in new[]{false,true})
       {
        window.FlowDirection=direction;
        queue.SelectedIndex=selected?0:-1;Layout(root,width,height);
        var group=Descendants<TextBlock>(queue).Single(t=>t.Text=="آزمایشی");
        if(group.Foreground is not SolidColorBrush ink || VisualTreeHelper.GetParent(group) is not Border badge || badge.Background is not SolidColorBrush surface || Ratio(ink.Color,surface.Color)<4.5 || group.ActualWidth<=0)throw new Exception("Unreadable group name");
        Render(root,Path.Combine(args[1],$"{theme}-{width}-{direction}-{selected}.png"),width-16,height-42);
        Console.WriteLine($"PASS group contrast {direction} {theme} {width} selected={selected} {Ratio(ink.Color,surface.Color):F2}:1");
       }

       queue.ItemsSource=new[]{DownloadStatus.Downloading,DownloadStatus.Paused,DownloadStatus.Failed,DownloadStatus.Completed}.Select(status=>new DownloadItem{FileName="fixture.zip",Group="آزمایشی",Status=status,Progress=status==DownloadStatus.Completed?100:48,Speed=status==DownloadStatus.Downloading?"128 KB/s":"—",TotalBytes=2048000,DownloadedBytes=983040}).ToList();
       Layout(root,width,height);
       Render(root,Path.Combine(args[1],$"{theme}-{width}-failed.png"),width-16,height-42);
       var fixture = new[]{
        new DownloadItem{FileName="z.zip",Status=DownloadStatus.Pending,TotalBytes=100,Progress=10,AddedAt=new DateTimeOffset(2026,7,1,0,0,0,TimeSpan.Zero)},
        new DownloadItem{FileName="a.zip",Status=DownloadStatus.Completed,TotalBytes=9,Progress=100,AddedAt=new DateTimeOffset(2026,2,1,0,0,0,TimeSpan.Zero)},
        new DownloadItem{FileName="m.zip",Status=DownloadStatus.Paused,TotalBytes=20,Progress=2,AddedAt=new DateTimeOffset(2026,12,1,0,0,0,TimeSpan.Zero)},
       };
       foreach(var (key, order) in new[]{("FileName",new[]{1,2,0}),("TotalBytes",new[]{1,2,0}),("Progress",new[]{2,0,1}),("Status",new[]{0,2,1}),("AddedAt",new[]{1,0,2})})
       {
        queue.ItemsSource=fixture.ToList();
        var column=queue.Columns.Single(c=>c.SortMemberPath==key);
        foreach(var c in queue.Columns)c.SortDirection=null;
        queue.ScrollIntoView(fixture[0],column);Layout(root,width,height);
        var header=Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(queue).Single(h=>ReferenceEquals(h.Column,column));
        for(int i=0;i<2;i++)
        {
         // Invoke the WPF header click path (not just a synthetic collection sort).
         typeof(System.Windows.Controls.Primitives.DataGridColumnHeader).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(header,null);
         Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);Layout(root,width,height);
         var actual=queue.Items.Cast<DownloadItem>().ToArray();
         if(!actual.SequenceEqual((i==0?order:order.Reverse()).Select(j=>fixture[j])))throw new Exception("Wrong actual header sort "+key+" "+i);
        }
       }
       queue.ScrollIntoView(fixture[0],queue.Columns[2]);Layout(root,width,height);
       var play = Descendants<System.Windows.Shapes.Rectangle>(queue).FirstOrDefault(r=>r.OpacityMask is ImageBrush b && ReferenceEquals(b.ImageSource,window.FindResource("DmPlayIcon")));
       if(play==null || play.FlowDirection!=FlowDirection.LeftToRight)throw new Exception("Play glyph direction");
       var expander = (Expander)window.FindName("connectionPanel");
       expander.IsExpanded = true;
       queue.SelectedIndex = 0;
       Layout(root,width,height);
       if (queue.ActualHeight < 105) throw new Exception($"Details obscure the queue: {queue.ActualHeight}");
       if (((TextBox)window.FindName("queueSearch")).ActualWidth < 76) throw new Exception("Search box too narrow");
       var details = (TabControl)expander.Content;
       if (!details.Items.Cast<TabItem>().Select(t=>t.Header.ToString()).SequenceEqual(new[]{"ارتباطات","پیشرفت","سرعت","اطلاعات"}))
           throw new Exception("Missing transfer tab");
       for(int index=0;index<details.Items.Count;index++)
       {
           details.SelectedIndex=index;
           Layout(root,width,height);
           Render(root,Path.Combine(args[1],$"{theme}-{width}-details-{index}.png"),width-16,height-42);
       }
       expander.IsExpanded = false;
       queue.ItemsSource=null;
       Layout(root,width,height);
       if(((TextBlock)window.FindName("EmptyQueue")).Visibility!=Visibility.Visible)throw new Exception("Missing empty hint");
       Render(root,Path.Combine(args[1],$"{theme}-{width}-empty.png"),width-16,height-42);
      }
      if(name=="SettingsWindow")
      {
       var scroll=(ScrollViewer)window.FindName("settingsScroll");
       var toggle=(CheckBox)window.FindName("rtlLayout");
       foreach(var direction in new[]{FlowDirection.LeftToRight,FlowDirection.RightToLeft})
       {
        window.FlowDirection=direction;toggle.IsChecked=direction==FlowDirection.RightToLeft;
        Layout(root,width,height);
        if(scroll==null)throw new Exception("Missing settings scroll");
        var offset=toggle.TranslatePoint(new Point(),scroll);
        scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+offset.Y-100));
        Layout(root,width,height);
        Render(root,Path.Combine(args[1],$"{theme}-{width}-{direction}-preference.png"),width-16,height-42);
       }
       foreach(var key in new[]{"ShowProgressWindow","CloseProgressOnFinish","PlayFinishSound","ShowFinishWindow","BulkSelectAll"})
           ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("pref"+key)).IsChecked=true;
       if(tab==0)
       foreach(var section in new[]{"SettingsWindows","SettingsFinish","SettingsBulk"})
       {
        var card=(Border)window.FindName(section);
        var p=card.TranslatePoint(new Point(),scroll);
        scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+p.Y-6));
        Layout(root,width,height);
        Render(root,Path.Combine(args[1],$"{theme}-{width}-{section}.png"),width-16,height-42);
       }
       var browser = new[]{"Chrome","Edge","Firefox"}[tab];
       var chrome=Descendants<Button>(root).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="پوشهٔ نصب "+browser);
       if(scroll!=null&&chrome!=null){var pos=chrome.TranslatePoint(new Point(0,0),scroll);scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+pos.Y-30));Layout(root,width,height);}
       Render(root,Path.Combine(args[1],theme+(large?"-wide-":"-")+name+"-"+browser+".png"),width-16,height-42);
      }
      Console.WriteLine($"PASS {theme} {name}{state} {width}x{height}: {buttons} buttons, {labels} readable text labels");
      passed++;
     }
    }
    catch(Exception e){Console.Error.WriteLine($"FAIL {theme} {name}: {e}");failed++;}
   }
  }
  try {
    var item=new DownloadItem{FileName="sample.MP4",Group="آزمایشی",Status=DownloadStatus.Downloading};
    if(!QueuePresentation.Matches(item,"active","sample","video","آزمایشی")||QueuePresentation.Matches(item,"active","","audio","آزمایشی")||QueuePresentation.Matches(item,"complete","","video","آزمایشی")||QueuePresentation.Matches(item,"all","","video","دیگر"))
     throw new Exception("Queue category / group filters");
    var groups = QueuePresentation.Groups(new[]{new DownloadItem{Group="A"},new DownloadItem{Group="A"},new DownloadItem{Group="B"}},new[]{"A","C","A"});
    if(groups.Length!=4 || groups[0].Name!=null || groups[0].Count!=3 ||
       groups.Single(g=>g.Name=="A").Count!=2 || groups.Single(g=>g.Name=="B").Count!=1 ||
       groups.Single(g=>g.Name=="C").Count!=0) throw new Exception("Group counts");
    if(QueuePresentation.DisplayHost("https://example.test/a?token=redacted")!="example.test" ||
       QueuePresentation.DisplayHost("file:///C:/test")!="—") throw new Exception("Host disclosure");
    Console.WriteLine("PASS queue category and group filters");
  }catch(Exception e){Console.Error.WriteLine("FAIL queue facet filtering: "+e);failed++;}
  try { VerifyPreferences(); Console.WriteLine("PASS completion feedback matrix, settings persistence, bulk preferences and browser tab"); }
  catch(Exception e){Console.Error.WriteLine("FAIL preferences: "+e);failed++;}
  try { VerifyQueueDialogs(); Console.WriteLine("PASS single/bulk save vs start, selection and Persian numeric input"); }
  catch(Exception e){Console.Error.WriteLine("FAIL queue dialogs: "+e);failed++;}
  try { VerifyCompiledIntegrityDialog(args[1]); Console.WriteLine("PASS compiled integrity dialog: match, mismatch, invalid reference and no-reference checks via real click handlers"); }
  catch(Exception e){Console.Error.WriteLine("FAIL compiled integrity dialog: "+e);failed++;}
  Console.WriteLine($"RESULT {passed} visual states passed, {failed} windows failed");
  app.Shutdown();return failed==0?0:1;
 }
 static void CheckPersianFields(string source,string theme)
 {
  // Resolve the actual field typeface with WPF's XAML base URI and font fallback.
  static void CheckFont(TextBox field)
  {
   var text=new FormattedText("گ",System.Globalization.CultureInfo.GetCultureInfo("fa-IR"),
    FlowDirection.RightToLeft,new Typeface(field.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),
    16,Brushes.Black,1.0);
   var drawing=new DrawingGroup();
   using(var dc=drawing.Open())dc.DrawText(text,new Point());
   static IEnumerable<GlyphRunDrawing> Runs(Drawing node)
   {
    if(node is GlyphRunDrawing run) yield return run;
    if(node is DrawingGroup group)
     foreach(var child in group.Children)
      foreach(var nested in Runs(child)) yield return nested;
   }
   var face=Runs(drawing).First().GlyphRun.GlyphTypeface;
   Console.WriteLine("Resolved Persian face: "+face.FontUri+" "+string.Join(",",face.FamilyNames.Values));
   if(!face.FamilyNames.Values.Any(n=>n.Contains("Vazirmatn")) || !face.CharacterToGlyphMap.ContainsKey('گ'))
    throw new Exception("Embedded Vazirmatn missing Persian glyphs");
   Console.WriteLine("PASS embedded Vazirmatn Persian glyphs");
  }
  int count=0;
  // Exercise each field's layout properties without invoking validation, clipboard or network handlers.
  foreach(var folder in new[]{"Controls","Windows"})
  foreach(var path in Directory.EnumerateFiles(Path.Combine(source,folder),"*.xaml",SearchOption.AllDirectories))
  foreach(var node in XDocument.Load(path).Descendants().Where(e=>e.Name.LocalName=="TextBox"))
  {
   if((string?)node.Attribute("Visibility")=="Collapsed")continue;
   string id=node.Attributes().First(a=>a.Name.LocalName=="Name").Value;
   var layout=new XElement(node.Name,node.Attributes().Where(a=>a.Name.LocalName is
     "FontSize" or "FontFamily" or "FontWeight" or "Margin" or "Width" or "Height" or "MinHeight" or "MaxHeight" or
     "Padding" or "FlowDirection" or "VerticalContentAlignment" or "TextWrapping" or "BorderThickness" or "TextAlignment"));
   var field=(TextBox)XamlReader.Parse(layout.ToString());
   var root=new StackPanel{FlowDirection=FlowDirection.RightToLeft};
   root.Children.Add(field);
   field.Text="گچ‌پژوهیِ فارسی ۱۲۳";
   Layout(root,330,220);
   if(count==0)CheckFont(field);
   if(!field.FontFamily.Source.Contains("#Vazirmatn"))throw new Exception("Font override "+id);
   var host=(ScrollViewer)field.Template.FindName("PART_ContentHost",field);
   var rect=field.GetRectFromCharacterIndex(0);
   if(rect.IsEmpty || rect.Top < -0.5 || rect.Bottom>field.ActualHeight+0.5 || host.ScrollableHeight>1)
    throw new Exception($"{theme} {id}: line={rect}, height={field.ActualHeight}, overflow={host.ScrollableHeight}");
   count++;
  }
  if(count<33)throw new Exception("Missing field fixtures: "+count);
  Console.WriteLine($"PASS {theme} Persian textbox layout: {count} fields");
 }
 static void VerifyPreferences()
 {
  foreach(var status in new[]{DownloadStatus.Failed, DownloadStatus.Paused, DownloadStatus.Pending, DownloadStatus.Completed})
  foreach(var sound in new[]{false,true})
  foreach(var dialog in new[]{false,true})
  {
   Settings.PlayFinishSound=sound;
   Settings.ShowFinishWindow=dialog;
   Settings.FinishTone=2;
   var sounds=0; var dialogs=0;
   CompletionFeedback.Notify(new DownloadItem{Status=status}, tone=>{if(tone!=2)throw new Exception("tone");sounds++;}, _=>dialogs++);
   if(sounds!=(sound && status==DownloadStatus.Completed?1:0) || dialogs!=(dialog && status==DownloadStatus.Completed?1:0))
    throw new Exception("Unexpected completion action");
  }
  if(!DownloadManagerH.App.appName.StartsWith("HSuite-VisualQA-")) throw new Exception("isolated profile required");
  Settings.BulkSelectAll=false; Settings.BulkStartAfterConfirm=true; Settings.ExpandDownloadOptions=true;
  Settings.PreferredBrowser=2; Settings.ShowProgressWindow=false; Settings.CloseProgressOnFinish=false;
  Settings.Save();
  Settings.BulkSelectAll=true; Settings.BulkStartAfterConfirm=false; Settings.ExpandDownloadOptions=false;
  Settings.PreferredBrowser=0; Settings.ShowProgressWindow=true; Settings.CloseProgressOnFinish=true;
  Settings.FinishTone=0; Settings.Load();
  if(Settings.FinishTone!=2 || Settings.ShowProgressWindow || Settings.CloseProgressOnFinish || !Settings.ExpandDownloadOptions)
   throw new Exception("Settings round trip");
  var prefs=new DownloadManagerH.Windows.SettingsWindow();
  if(((TabControl)prefs.FindName("browserWizard")).SelectedIndex!=2)throw new Exception("Browser preference");
  ((TextBox)prefs.FindName("settingsSearch")).Text="صدا";
  if(((Border)prefs.FindName("SettingsFinish")).Visibility!=Visibility.Visible || ((Border)prefs.FindName("SettingsBulk")).Visibility!=Visibility.Collapsed)
   throw new Exception("Search for completion sound");
  prefs.Close();
  var bulk=new DownloadManagerH.Windows.Dialog.BulkAddDialog(new[]{"https://example.test/one.zip"},new[]{"A"},Settings.DefaultDownloadPath);
  if(bulk.GetSelectedLinks().Count!=0 || !bulk.ShouldStartDownloads)throw new Exception("Batch defaults");
  bulk.Close();
  Settings.BulkSelectAll=true; Settings.BulkStartAfterConfirm=false; Settings.ExpandDownloadOptions=false;
 }
 static void VerifyQueueDialogs()
 {
  const string url="https://example.test/fixture.zip";
  const string episode="https://dl.telewebion.ir/12345678-1234-1234-1234-123456789abc/0xabc/480p/";
  if(FileLinkInfo.EpisodeName(episode)!="Telewebion-0xabc-480p.mp4" ||
     FileLinkInfo.EpisodeName(episode.Replace(".ir/",".ir.example/"))!=null ||
     FileLinkInfo.EpisodeName(episode.Replace("https:", "http:"))!=null)
    throw new Exception("Official route validation");
  static void Click(Window dialog,string name) =>
   ((Button)dialog.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  foreach(var start in new[]{false,true})
  {
   var single=new DownloadManagerH.Windows.Dialog.InputDialog { ShowInTaskbar=false,Opacity=0 };
   ((TextBox)single.FindName("txtUrl")).Text=url;
   ((TextBox)single.FindName("txtFileName")).Text="fixture.zip";
   single.ContentRendered+=(_,_)=>Click(single,start?"StartTransfer":"QueueTransfer");
   if(single.ShowDialog()!=true||single.ShouldStartDownload!=start||single.Url!=url)throw new Exception("Single submit");

   var bulk=new DownloadManagerH.Windows.Dialog.BulkAddDialog(new[]{url,url+"?part=2"},new[]{"گروه"},Settings.DefaultDownloadPath)
    { ShowInTaskbar=false,Opacity=0 };
   Click(bulk,"ClearLinks");
   if(bulk.GetSelectedLinks().Count!=0)throw new Exception("Deselect");
   Click(bulk,"SelectLinks");
   ((CheckBox)bulk.FindName("startImmediately")).IsChecked=start;
   bulk.ContentRendered+=(_,_)=>Click(bulk,"ConfirmLinks");
   if(bulk.ShowDialog()!=true||bulk.ShouldStartDownloads!=start||bulk.GetSelectedLinks().Count!=2||
      bulk.Links[1].FileType!=".zip")throw new Exception("Bulk submit");
  }
  var number=new DownloadManagerH.Controls.NumericUpDown{Min=1,Max=20};
  var box=(TextBox)number.FindName("txtValue");
  box.Text="۱۲";
  box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
  if(number.Value!=12)throw new Exception("Persian digits");
 }
 static void VerifyCompiledIntegrityDialog(string output)
 {
  var path=Path.Combine(output,"integrity-click-fixture.bin");
  var payload="synthetic exact-byte test"u8.ToArray();
  File.WriteAllBytes(path,payload);
  string reference=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
  var item=new DownloadItem{Status=DownloadStatus.Completed,FileName=Path.GetFileName(path),SavePath=Path.GetDirectoryName(Path.GetFullPath(path))!,ExpectedSha256=reference};
  var dialog=new DownloadManagerH.Windows.Dialog.FileIntegrityDialog(item);
  var field=(TextBox)dialog.FindName("txtReference");var calculated=(TextBox)dialog.FindName("txtActual");
  var result=(TextBlock)dialog.FindName("txtResult");var button=(Button)dialog.FindName("btnCalculate");var copy=(Button)dialog.FindName("btnCopy");
  void ClickAndWait()
  {
   var previous=System.Threading.SynchronizationContext.Current;
   System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
   try
   {
    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    if(button.IsEnabled)return;
    var watch=System.Diagnostics.Stopwatch.StartNew();
    var frame=new DispatcherFrame();
    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
    timer.Tick+=(_,_)=>{if(button.IsEnabled||watch.Elapsed>TimeSpan.FromSeconds(8)){timer.Stop();frame.Continue=false;}};
    timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
    if(!button.IsEnabled)throw new Exception("Hash dialog click timed out.");
   }
   finally{System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
  }
  ClickAndWait();
  if(calculated.Text!=reference||!copy.IsEnabled||!result.Text.StartsWith("مطابق است"))throw new Exception("Match click failed.");
  field.Text=new string('0',64);
  if(calculated.Text!=""||copy.IsEnabled)throw new Exception("Reference edit retained stale result.");
  ClickAndWait();
  if(calculated.Text!=reference||!result.Text.StartsWith("عدم تطابق"))throw new Exception("Mismatch click failed.");
  field.Text="wrong";ClickAndWait();
  if(calculated.Text!=""||!result.Text.Contains("۶۴"))throw new Exception("Invalid reference click failed.");
  field.Text="";ClickAndWait();
  if(calculated.Text!=reference||!result.Text.Contains("مقایسه نشده")||!File.ReadAllBytes(path).SequenceEqual(payload))throw new Exception("Unverified hash or original bytes changed.");
  var root=(FrameworkElement)dialog.Content;Layout(root,520,460);Render(root,Path.Combine(output,"Compiled-integrity-dialog.png"),504,418);
  dialog.Close();
 }
 static void Layout(FrameworkElement root,int w,int h)
 {
  root.Measure(new Size(w-16,h-42));root.Arrange(new Rect(0,0,w-16,h-42));root.UpdateLayout();
  Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.Render);root.UpdateLayout();
 }
 static (int,int) CheckButtons(FrameworkElement root)
 {
  var buttons=Descendants<Button>(root).Where(b=>b.Visibility==Visibility.Visible).ToArray();
  int labels=0;
  foreach(var b in buttons)
  {
   if(b.Background is not SolidColorBrush bg||b.Foreground is not SolidColorBrush fg)continue;
   var shell=b.Template?.FindName("shell",b) as Border;
   // Only the semantic DownloadManager action templates, not native scrollbar/DatePicker buttons.
   if(shell==null) continue;
   Color surface=shell.Background is SolidColorBrush solid?solid.Color:bg.Color;
   foreach(var t in Descendants<TextBlock>(b).Where(t=>t.Visibility==Visibility.Visible&&!string.IsNullOrWhiteSpace(t.Text)))
   {
    if(t.Foreground is not SolidColorBrush label||Ratio(surface,label.Color)<4.5)throw new Exception("low contrast: "+t.Text+" foreground="+t.Foreground+" surface="+surface+" enabled="+b.IsEnabled);
    if(t.ActualWidth>0&&t.DesiredSize.Width>t.ActualWidth+t.Margin.Left+t.Margin.Right+1.5)throw new Exception("clipped label: "+t.Text);
    labels++;
   }
   if(Ratio(surface,fg.Color)<4.5)throw new Exception("low button foreground: "+b.Content);
  }
  foreach(var combo in Descendants<ComboBox>(root)){if(combo.Template?.FindName("comboShell",combo) is not Border shell||shell.Background is not SolidColorBrush bg||combo.Foreground is not SolidColorBrush fg)continue;if(Ratio(bg.Color,fg.Color)<4.5)throw new Exception("low ComboBox contrast");foreach(var t in Descendants<TextBlock>(combo).Where(t=>t.Visibility==Visibility.Visible&&!string.IsNullOrWhiteSpace(t.Text))){if(t.Foreground is SolidColorBrush text&&Ratio(bg.Color,text.Color)<4.5)throw new Exception("low ComboBox selection contrast: "+t.Text);}} return (buttons.Length,labels);
 }
 static void Seed(Window w,string name)
 {
  void Text(string id,string val){if(w.FindName(id) is TextBlock tb)tb.Text=val;else if(w.FindName(id) is TextBox tx)tx.Text=val;}
  void Items(string id,object[] vals){if(w.FindName(id) is ItemsControl ic)ic.ItemsSource=vals;}
  void Show(string id){if(w.FindName(id) is FrameworkElement e)e.Visibility=Visibility.Visible;}
  var demo=new DownloadItem{FileName=LongName,Status=DownloadStatus.Downloading,Progress=48,Group="آزمایشی"};
  if(name=="MainWindow")
  {
   Items("dgDownloads",new object[]{demo});
   Text("queueSummary","۱ فایل • ۱ فعال");
   Text("status_all","۱"); Text("status_active","۱"); Text("category_all","۱"); Text("category_archive","۱");
   var picker=(ComboBox)w.FindName("queueGroupPicker");
   picker.ItemsSource=QueuePresentation.Groups(new[]{demo},Array.Empty<string>());
   picker.SelectedIndex=0;
  }
  if(name=="FileIntegrityDialog"){Text("txtTarget",LongName);Text("txtReference",new string('A',64));Text("txtActual",new string('B',64));Text("txtResult","عدم تطابق: از فایل استفاده نکنید تا مرجع و فایل را بررسی کنید.");}
  if(name=="SettingsWindow"){Text("txtDefaultPath",@"C:\Downloads\Sample");if(w.FindName("cmbLanguage") is ComboBox language)language.SelectedIndex=0;}
  if(name=="InputDialog"){Text("txtUrl","https://example.test/fixture.zip");Text("txtFileName",LongName);Text("txtSavePath",@"C:\Downloads\Sample");if(w.FindName("cmbGroup") is ComboBox group){group.ItemsSource=new[]{"پیش‌فرض","آزمایشی"};group.SelectedIndex=1;}}
  if(name=="BulkAddDialog"){Items("dgLinks",new object[]{new LinkFixture{IsSelected=true,Url="https://example.test/fixture.zip",FileType="zip"}});Text("txtSavePath",@"C:\Downloads");if(w.FindName("cmbGroup") is ComboBox group){group.ItemsSource=new[]{"پیش‌فرض","آزمایشی"};group.SelectedIndex=1;}}
  if(name=="CompletDialog"||name=="DownloadDetailsWindow")
  {
   if(name=="CompletDialog"){demo.Status=DownloadStatus.Completed;w.DataContext=new {Item=demo};}else w.DataContext=demo;Text("txtFileName",LongName);Text("txtUrl","https://example.test/fixture.zip");Text("txtFilePath",@"C:\Downloads\Sample\fixture.zip");Text("txtTotalSize","۱۲۰ مگابایت");Text("txtDownloadedSize","۴۸ مگابایت");Text("txtSpeed","۲ مگابایت بر ثانیه");Text("txtRemaining","۳۶ ثانیه");Text("txtCanPause","بله");Text("txtSpeedLimit","نامحدود");
   Items("dgParts",new object[]{new {Index=1,Start=0,End=12000000,Downloaded=4800000,Progress=40,StatusFa="در حال دانلود"}});
  }
  if(name=="GroupManagerWindow")
  {
   Items("lstGroups",new object[]{new {Name="پیش‌فرض",Color="#226B77"},new{Name="گروه آزمایشی",Color="#8269A6"}});
   Items("lstGroupDownloads",new object[]{demo});
   if(w.FindName("lstGroups") is ListBox l)l.SelectedIndex=1;
   Show("panelWeekly");Text("txtGroupName","گروه آزمایشی");Text("txtWeeklyTime","20:30");
  }
  if(name=="AboutWindow")w.DataContext=new {Title="مدیر دانلود حامد",Version="۲٫۰٫۰",Description="برنامهٔ مدیریت فایل‌های دریافتی با رابط فارسی، تم روشن و تیره و اتصال محلی.",Author="حامد",Company="H Suite",Copyright="نمونهٔ آزمون بصری"};
  if(name=="CustomInputBox"){Text("lblPrompt","نام گروه دانلود را وارد کنید:");Text("txtInput","گروه آزمایشی");}
  if(name=="CustomMessageBox"){Text("txtTitle","تأیید عملیات");Text("lblMessage","آیا مطمئن هستید؟ این متن نمونه برای بررسی نمایش خوانا و قابلیت پیمایش در پنجرهٔ کوچک طراحی شده است.");Show("btnYes");Show("btnNo");Show("btnCancel");if(w.FindName("btnOk") is FrameworkElement b)b.Visibility=Visibility.Collapsed;}
  if(name=="FileConflictDialog"){Text("txtTitle","این فایل از قبل وجود دارد.");Text("lblMessage","لطفاً انتخاب کنید: فایل را جایگزین کنید، نام تازه‌ای بدهید یا عملیات را لغو کنید.");}
  if(name=="ResourceTestWindow"&&w.FindName("TestResultsPanel") is Panel p){p.Children.Add(new TextBlock{Text="نمونهٔ نتیجهٔ موفق و جزئیات آزمون",Foreground=(Brush)w.FindResource("DmSuccess"),TextWrapping=TextWrapping.Wrap});}
  if(name=="LogViewerWindow"){if(w.FindName("dpFromDate") is DatePicker from)from.SelectedDate=new DateTime(2026,12,24);if(w.FindName("dpToDate") is DatePicker to)to.SelectedDate=new DateTime(2026,12,28);Items("lvLogs",new object[]{new{Timestamp=new DateTime(2026,12,28,21,0,0),Level="Info",Category="آزمون",Message="نمونهٔ گزارش بدون اطلاعات خصوصی",Context="fixture"},new{Timestamp=new DateTime(2026,12,28,21,0,1),Level="Warning",Category="آزمون",Message="نمونهٔ هشدار",Context="fixture"}});}
 }
 static Window Load(string path)
 {
  XNamespace x="http://schemas.microsoft.com/winfx/2006/xaml";
  var markup=System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(path),@"clr-namespace:[^"";]+(?="")",m=>m.Value+";assembly=DownloadManagerH");
  var doc=XDocument.Parse(markup,LoadOptions.PreserveWhitespace);
  doc.Root!.Attribute(x+"Class")?.Remove();
  var icon=doc.Root.Attribute("Icon")?.Value;if(string.IsNullOrWhiteSpace(icon))throw new Exception("missing window icon");
  if(!icon.StartsWith("{StaticResource"))doc.Root.Attribute("Icon")?.Remove();
  doc.Descendants().Where(e=>e.Name.LocalName=="EventSetter").Remove();
  foreach(var a in doc.Root.DescendantsAndSelf().Attributes().ToArray())if(Events.Contains(a.Name.LocalName))a.Remove();
  return(Window)XamlReader.Parse(doc.ToString(SaveOptions.DisableFormatting));
 }
 static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
 {
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=VisualTreeHelper.GetChild(root,i);if(child is T t)yield return t;foreach(var r in Descendants<T>(child))yield return r;}
 }
 static void Render(FrameworkElement root,string output,int w,int h)
 {
  var dw=new DrawingVisual();using(var dc=dw.RenderOpen())dc.DrawRectangle((Brush)Application.Current.FindResource("DmGlassCanvas"),null,new Rect(0,0,w,h));
  var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(dw);bitmap.Render(root);
  var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var f=File.Create(output);encoder.Save(f);
 }
 static double Ratio(Color a,Color b)
 {
  double Lum(Color c){double L(byte x){double t=x/255d;return t<=.04045?t/12.92:Math.Pow((t+.055)/1.055,2.4);}return .2126*L(c.R)+.7152*L(c.G)+.0722*L(c.B);}
  double x=Lum(a),y=Lum(b);return(Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
 }
}
