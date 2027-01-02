using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Shell;
using System.Diagnostics;
using System.Xml.Linq;
using System.Threading;
using Path=System.IO.Path;
using Brush=System.Windows.Media.Brush;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyTitle("START")]
[assembly: System.Reflection.AssemblyProduct("START")]
[assembly: System.Reflection.AssemblyDescription("START")]
[assembly: System.Reflection.AssemblyVersion("1.0.5.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.5.0")]

public class Tile {
 public string Group,Name,Target,Icon,ImportedId;
 public bool Wide; public double X=.5,Y=.5,Zoom=1;
 public Tile(string g,string n,string t,string i=""){Group=g;Name=n;Target=t;Icon=i;}
}
class FramedImage:Image {
 public double X=.5,Y=.5,Zoom=1;
 public bool Fit;
 public Rect Bounds(double w,double h){
  if(Source==null||Source.Width<=0||Source.Height<=0)return Rect.Empty;
  double scale=Fit?Math.Min(w/Source.Width,h/Source.Height):Math.Max(w/Source.Width,h/Source.Height)*Zoom;
  double a=Source.Width*scale,b=Source.Height*scale;
  return new Rect((w-a)*(Fit?.5:X),(h-b)*(Fit?.5:Y),a,b);
 }
 protected override void OnRender(DrawingContext dc){
  var r=Bounds(RenderSize.Width,RenderSize.Height);if(r.IsEmpty)return;
  dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));dc.DrawImage(Source,r);dc.Pop();
 }
}
class Lumen : Window {
 internal const string RecentGroupKey="常用";
 internal const string StandaloneGroupKey="__standalone__";
 static bool IsRecent(string key){return string.Equals(key,RecentGroupKey,StringComparison.Ordinal);}
 static bool IsStandalone(string key){return string.Equals(key,StandaloneGroupKey,StringComparison.Ordinal);}
 const double FrameWidth=1080,FrameHeight=634;
 const string DefaultHintText="拖图标排序  ·  拖组名移动  ·  单击组名改名  ·  拖右下角按格缩放";
 const string MutexName="Local\\START_LiquidGlass_Mutex";
 const string ToggleEventName="Local\\START_LiquidGlass_Toggle";
 const string ExitEventName="Local\\START_LiquidGlass_Exit";

 internal static string ResolveDataRoot(string[] cliArgs){
  if(cliArgs!=null){
   foreach(var a in cliArgs){
    if(a!=null&&a.StartsWith("--data-dir=",StringComparison.OrdinalIgnoreCase)){
     string custom=a.Substring("--data-dir=".Length).Trim('"',' ');
     if(custom.Length>0){
      try{if(!Directory.Exists(custom))Directory.CreateDirectory(custom);}catch{}
      return custom;
     }
    }
   }
  }
  string exeDir=AppDomain.CurrentDomain.BaseDirectory;
  if(File.Exists(Path.Combine(exeDir,"pins.xml"))||File.Exists(Path.Combine(exeDir,"portable.txt"))){
   return exeDir;
  }
  string appData=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"START");
  try{if(!Directory.Exists(appData))Directory.CreateDirectory(appData);}catch{}
  return appData;
 }
 static string root=ResolveDataRoot(Environment.GetCommandLineArgs());
 static EventWaitHandle toggleEvent,propertiesEvent,exitEvent;
 static ManualResetEvent stopWaitEvent;
 internal static bool SuppressShellHooks;
 internal static bool StartInBackground;
 internal static bool StartWithProperties;

 internal string file=Path.Combine(root,"pins.xml");
 internal List<Tile> pins=new List<Tile>(),apps=new List<Tile>();
 sealed class IconCache {
  sealed class Entry {
   public ImageSource Image;
   public long Bytes,LastUse;
  }
  const long Budget=24L*1024*1024;
  readonly Dictionary<string,Entry> entries=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
  long bytes,clock;
  public bool TryGetValue(string key,out ImageSource image){
   Entry entry;
   if(!entries.TryGetValue(key,out entry)){image=null;return false;}
   entry.LastUse=++clock;
   image=entry.Image;
   return true;
  }
  public void Add(string key,ImageSource image){
   var bitmap=image as System.Windows.Media.Imaging.BitmapSource;
   long size=bitmap==null?0:(long)bitmap.PixelWidth*bitmap.PixelHeight*Math.Max(4,(bitmap.Format.BitsPerPixel+7)/8);
   if(size>Budget)return;
   while(entries.Count>=350||bytes+size>Budget){
    string oldest=null;
    long stamp=long.MaxValue;
    foreach(var pair in entries){
     if(pair.Value.LastUse<stamp){oldest=pair.Key;stamp=pair.Value.LastUse;}
    }
    bytes-=entries[oldest].Bytes;
    entries.Remove(oldest);
   }
   entries.Add(key,new Entry{Image=image,Bytes=size,LastUse=++clock});
   bytes+=size;
  }
 }
 IconCache cache=new IconCache();
 Dictionary<string,List<Image>> waiting=new Dictionary<string,List<Image>>(StringComparer.OrdinalIgnoreCase);
 Queue<Action> queue=new Queue<Action>();
 bool busy;
 Grid main=new Grid(),body=new Grid();
 Grid sessionBar;
 class StaggerItem{
  public FrameworkElement Element;
  public TranslateTransform Transform;
  public double DelayMs,DurationMs,StartY,StartOpacity;
 }
 List<StaggerItem> staggerItems=new List<StaggerItem>();
 double animTotalMs;
 internal int LastStaggerCount;
 StackPanel list=new StackPanel();
 TextBox query=new TextBox();
 TextBlock hint,notice;
 string active=null;
 ScrollViewer appScroll;

 internal LumenSettings settings;
 internal LumenShellIntegration shell;
 internal LumenTaskbarGlass taskbarGlass;
 internal LumenUsageTracker usageTracker;
 bool recentDirty;
 List<FileSystemWatcher> appWatchers=new List<FileSystemWatcher>();
 DispatcherTimer appReloadTimer;
 int selectedRowIndex=-1;
 List<Border> rowBorders=new List<Border>();
 internal Grid topBar;
 internal FrameworkElement brandIcon;
 internal TextBlock brandText;
 internal Border userButton;
 internal Border gearButton;
 internal ColumnDefinition colOpacity;
 internal Grid opacityControls;
 internal Slider opacitySlider;
 internal TextBlock opacityLevel;
 internal SolidColorBrush tintBrush;
 internal bool syncingOpacity;
 internal bool exiting;
 internal int holdOpenCount;
 readonly HashSet<ContextMenu> openMenus=new HashSet<ContextMenu>();
 readonly DispatcherTimer closeDeadline=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(300) };
 internal DateTime lastDeactivateHideUtc=DateTime.MinValue;
 internal bool noticeActive;
 DispatcherTimer noticeTimer;
 PropertiesWindow propsWindow;
 Window taskbarMenuHost;
 IntPtr windowHandle=IntPtr.Zero;
 string lastCloudHash="";
 DispatcherTimer cloudSyncTimer;
 DispatcherTimer pinChangeTimer;
 static readonly string nativeLayoutPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Packages\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\LocalState\start2.bin");
 double targetLeft,targetTop;
 bool isHiding;
 bool glassApplied;
 bool animActive,animOpening;
 Stopwatch animWatch=new Stopwatch();
 double animDurationMs,animOpDurationMs;
 double animFromY,animToY,currentYDip;
 double animFromOp,animToOp;
 double animFromParallax,animToParallax;
 double cachedDpiX=1.0,cachedDpiY=1.0;
 TranslateTransform contentTranslate=new TranslateTransform();
 BitmapCache contentCache;
 TextBlock accountNameText;
 System.Windows.Shapes.Ellipse accountAvatarCircle;
 TextBlock accountInitialText;

 const string white="#FFF7FBFF",muted="#FFD3DEED",blue="#FF9DE8FF";
 [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int a,ref int value,int len);
 [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h,ref Margins margins);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd,IntPtr hWndInsertAfter,int X,int Y,int cx,int cy,uint uFlags);
 [StructLayout(LayoutKind.Sequential)] struct Margins {public int l,r,t,b;}
 [StructLayout(LayoutKind.Sequential)] struct Accent {public int state,flags,color,anim;}
 [StructLayout(LayoutKind.Sequential)] struct Composition {public int attribute;public IntPtr data;public int size;}
 [DllImport("user32.dll")]static extern int SetWindowCompositionAttribute(IntPtr hwnd,ref Composition c);
 static bool Glass(IntPtr h){
  if(h==IntPtr.Zero)return false;
  var a=new Accent{state=3,flags=0,color=0x00000000};var c=new Composition{attribute=19,size=Marshal.SizeOf(a)};c.data=Marshal.AllocHGlobal(c.size);
  try{Marshal.StructureToPtr(a,c.data,false);return SetWindowCompositionAttribute(h,ref c)!=0;}catch{return false;}finally{Marshal.FreeHGlobal(c.data);}
 }
 static void ApplyPopupGlass(Visual v){
  var src=PresentationSource.FromVisual(v) as HwndSource;
  if(src==null||src.Handle==IntPtr.Zero)return;
  IntPtr h=src.Handle;
  int dark=1,round=2;
  try{DwmSetWindowAttribute(h,20,ref dark,4);}catch{}
  try{DwmSetWindowAttribute(h,33,ref round,4);}catch{}
  Glass(h);
 }

 [STAThread] static void Main(string[] args){
  bool wantBg=false,wantProps=false,wantExit=false;
  if(args!=null){
   foreach(var a in args){
    if(string.Equals(a,"--background",StringComparison.OrdinalIgnoreCase)||string.Equals(a,"--tray",StringComparison.OrdinalIgnoreCase))wantBg=true;
    else if(string.Equals(a,"--properties",StringComparison.OrdinalIgnoreCase))wantProps=true;
    else if(string.Equals(a,"--exit",StringComparison.OrdinalIgnoreCase))wantExit=true;
   }
  }
  bool createdNew;
  using(var gate=new Mutex(true,MutexName,out createdNew)){
   if(!createdNew){
    try{
     if(wantExit){
      using(var ev=EventWaitHandle.OpenExisting(ExitEventName)){ev.Set();}
      try{gate.WaitOne(5000);}catch(AbandonedMutexException){}
      return;
     }
     if(wantBg&&!wantProps)return;
     using(var ev=EventWaitHandle.OpenExisting(wantProps?ToggleEventName+"_Properties":ToggleEventName)){ev.Set();}
    }catch{}
    return;
   }
   if(wantExit)return;
   StartInBackground=wantBg;
   StartWithProperties=wantProps;
   toggleEvent=new EventWaitHandle(false,EventResetMode.AutoReset,ToggleEventName);
   propertiesEvent=new EventWaitHandle(false,EventResetMode.AutoReset,ToggleEventName+"_Properties");
   exitEvent=new EventWaitHandle(false,EventResetMode.AutoReset,ExitEventName);
   stopWaitEvent=new ManualResetEvent(false);
   try{
    var app=new Application();
    app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
    var win=new Lumen();
    app.MainWindow=win;
    var waiter=new Thread(delegate(){
     WaitHandle[] handles=new WaitHandle[]{stopWaitEvent,toggleEvent,propertiesEvent,exitEvent};
     while(true){
      int idx=WaitHandle.WaitAny(handles);
      if(idx==0)break;
      win.Dispatcher.BeginInvoke(new Action(delegate{
       if(!win.exiting){if(idx==3)win.ExitApplication();else if(idx==2)win.OpenProperties();else win.ToggleStartWindow(null);}
      }));
     }
    }){IsBackground=true};
    waiter.Start();

    if(StartInBackground&&win.settings.ResidentInTray){
     var helper=new WindowInteropHelper(win);
     helper.EnsureHandle();
     if(win.shell!=null)win.shell.AttachWindow(helper.Handle);
    }else{
     win.ShowStartWindow(null);
    }
    if(StartWithProperties){
     win.Dispatcher.BeginInvoke(new Action(win.OpenProperties),DispatcherPriority.Background);
    }
    app.Run();
   }catch(Exception ex){
    File.WriteAllText(Path.Combine(root,"error.log"),ex.ToString());
    MessageBox.Show(ex.Message,"START");
   }finally{
    if(stopWaitEvent!=null){try{stopWaitEvent.Set();}catch{}}
    if(exitEvent!=null){exitEvent.Dispose();exitEvent=null;}
    if(propertiesEvent!=null){propertiesEvent.Dispose();propertiesEvent=null;}
    if(toggleEvent!=null){toggleEvent.Dispose();toggleEvent=null;}
    if(stopWaitEvent!=null){stopWaitEvent.Dispose();stopWaitEvent=null;}
   }
  }
 }

 static SolidColorBrush B(string s){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));b.Freeze();return b;}
 static LinearGradientBrush Grad(string a,string b,double angle){return new LinearGradientBrush(B(a).Color,B(b).Color,angle);}
 static TextBlock FixedTxt(string s,double size,string c,bool strong=false){
  var t=Txt(s,size,c,strong);t.Foreground=B(c);return t;
 }
 static TextBlock Txt(string s,double size=13,string c=white,bool strong=false){
  return new TextBlock{Text=s,FontSize=size,Foreground=GlassInk.For(c),FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
 }
 static StackPanel Row(){return new StackPanel{Orientation=Orientation.Horizontal};}
 static Border Box(UIElement content,string color="#16FFFFFF",double r=14,double padding=0){
  return new Border{Background=B(color),Child=content,CornerRadius=new CornerRadius(r),Padding=new Thickness(padding)};
 }
 static void Hover(Border b,string color="#32FFFFFF"){
  var normal=b.Background;b.Cursor=Cursors.Hand;b.MouseEnter+=(s,e)=>b.Background=B(color);b.MouseLeave+=(s,e)=>b.Background=normal;
 }
 static Border Btn(string label,Action act,bool glyph=false){
  var t=Txt(label,glyph?15:12);if(glyph)t.FontFamily=new FontFamily("Segoe Fluent Icons");
  var b=Box(t,"#0FFFFFFF",10);b.Padding=new Thickness(11,7,11,7);Hover(b);b.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;act();};return b;
 }
 static ScrollViewer Scroll(UIElement c){return new ScrollViewer{Content=c,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly};}
 static void At(Grid g,UIElement child,int col,int row=0){Grid.SetColumn(child,col);Grid.SetRow(child,row);g.Children.Add(child);}
 static Grid Columns(params int[] widths){var g=new Grid();foreach(int w in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});return g;}
 static bool Picture(string f){return new[]{".jpg",".jpeg",".png",".bmp",".gif",".tif",".tiff"}.Contains(Path.GetExtension(f).ToLowerInvariant());}

 void Notify(string message){
  if(notice==null)return;
  if(noticeTimer==null){
   noticeTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(2600)};
   noticeTimer.Tick+=delegate{
    noticeTimer.Stop();
    noticeActive=false;
    notice.Text=settings.ShowFooterHints?DefaultHintText:"";
    notice.Foreground=GlassInk.For(muted);
   };
  }
  noticeActive=true;
  notice.Text=message;
  notice.Foreground=GlassInk.For(blue);
  noticeTimer.Stop();
  noticeTimer.Start();
 }

 XElement savedLayout;

 static Tile ParseTile(XElement x){
  string name=(string)x.Attribute("n"),group=(string)x.Attribute("g"),target=(string)x.Attribute("t");
  if(string.IsNullOrWhiteSpace(name)||string.IsNullOrWhiteSpace(group)||string.IsNullOrWhiteSpace(target))
   throw new InvalidDataException("布局中存在不完整的磁贴。");
  var tile=new Tile(group,name,target,(string)x.Attribute("i")??""){
   ImportedId=(string)x.Attribute("importedId"),Wide=(string)x.Attribute("w")=="1",
   X=(double?)x.Attribute("focusX")??.5,Y=(double?)x.Attribute("focusY")??.5,Zoom=(double?)x.Attribute("zoom")??1
  };
  if(!(tile.X>=0&&tile.X<=1&&tile.Y>=0&&tile.Y<=1&&tile.Zoom>0&&tile.Zoom<=4))
   throw new InvalidDataException("图片裁切参数无效。");
  return tile;
 }

 static XElement ValidatedLayout(string path){
  var doc=XElement.Load(path);
  if(doc.Name!="pins")throw new InvalidDataException("布局文件格式错误。");
  foreach(var item in doc.Elements("i"))ParseTile(item);
  var names=new HashSet<string>();
  foreach(var g in doc.Elements("group")){
   string name=(string)g.Attribute("name");
   if(string.IsNullOrWhiteSpace(name)||!names.Add(name))throw new InvalidDataException("分组名称缺失或重复。");
   foreach(string attr in new[]{"lane","cols","span","height","rows","pixels"}){
    var value=g.Attribute(attr);
    if(value!=null)System.Xml.XmlConvert.ToInt32(value.Value);
   }
  }
  return doc;
 }

 internal static XElement ReadLayout(string path){
  string backup=path+".bak";
  bool exists=File.Exists(path);
  if(exists){
   try{return ValidatedLayout(path);}
   catch(Exception ex){
    if(!(ex is System.Xml.XmlException||ex is InvalidDataException||ex is FormatException||ex is OverflowException))throw;
    if(!File.Exists(backup))throw;
   }
  }else if(!File.Exists(backup))return null;

  var valid=ValidatedLayout(backup);
  string suffix=Guid.NewGuid().ToString("N");
  string temp=path+".restore-"+suffix;
  try{
   valid.Save(temp);
   if(exists)File.Replace(temp,path,path+".damaged-"+suffix);
   else File.Move(temp,path);
  }finally{
   if(File.Exists(temp))File.Delete(temp);
  }
  return valid;
 }

 void ReadApps(){
  string appsPath=Path.Combine(root,"apps.tsv");
  if(!File.Exists(appsPath))LumenAppScanner.ScanToFiles(root,true);
  var next=new List<Tile>();
  if(File.Exists(appsPath)){
   foreach(var line in File.ReadLines(appsPath)){
    var p=line.Split('\t');
    if(p.Length>=2)next.Add(new Tile("",p[0],p[1]));
   }
  }
  apps.Clear();
  apps.AddRange(next);
 }

 void UpdateAppIcons(){
  foreach(var a in apps){
   var p=pins.Find(x=>string.Equals(x.Target,a.Target,StringComparison.OrdinalIgnoreCase));
   if(p!=null)a.Icon=p.Icon;
  }
 }

 void Read(){
  ReadApps();
  savedLayout=ReadLayout(file);
  if(savedLayout==null){
   string legacyLayout=Path.Combine(root,"layout.tsv");
   if(File.Exists(legacyLayout)){
    foreach(var line in File.ReadLines(legacyLayout)){
     var p=line.Split('\t');
     if(p.Length>=3)pins.Add(new Tile(p[0],p[1],p[2],p.Length>3?p[3]:""));
    }
   }else{
    LumenAppScanner.CreateDefaultPinsIfMissing(root,apps);
    savedLayout=ReadLayout(file);
   }
  }
  if(savedLayout!=null)pins.AddRange(savedLayout.Elements("i").Select(ParseTile));
  LoadGroups();
  savedLayout=CaptureLayout();
  UpdateAppIcons();
 }

 XElement CaptureLayout(){
   var doc=new XElement("pins",pins.Select(p=>new XElement("i",new XAttribute("g",p.Group),new XAttribute("n",p.Name),new XAttribute("t",p.Target),new XAttribute("i",p.Icon),string.IsNullOrEmpty(p.ImportedId)?null:new XAttribute("importedId",p.ImportedId),new XAttribute("w",p.Wide?"1":"0"),IsPic(p.Group)?new[]{new XAttribute("focusX",p.X),new XAttribute("focusY",p.Y),new XAttribute("zoom",p.Zoom)}:null)));
   for(int i=0;i<3;i++)foreach(var n in lanes[i])doc.Add(new XElement("group",new XAttribute("name",n),new XAttribute("title",titles[n]),new XAttribute("lane",i),new XAttribute("cols",spans[n]),new XAttribute(IsPic(n)?"pixels":"rows",heights[n])));
   if(savedLayout!=null)doc.Add(savedLayout.Attributes().Where(a=>a.Name=="nativeSync"||a.Name=="cloudSync"));
   return doc;
 }

 bool Persist(string syncKey=null,string transaction=null){
  try{
   var doc=CaptureLayout();
   if(syncKey!=null)doc.SetAttributeValue(syncKey,transaction);
   doc.Save(file+".tmp");
   if(File.Exists(file))File.Replace(file+".tmp",file,file+".bak");
   else File.Move(file+".tmp",file);
   savedLayout=doc;
   return true;
  }catch(Exception ex){
   if(!SuppressShellHooks)MessageBox.Show("布局未能保存："+ex.Message);
   return false;
  }
 }

 internal bool Save(){
  bool committed=Persist();
  if(!committed){
   pins.Clear();
   pins.AddRange(savedLayout.Elements("i").Select(ParseTile));
   LoadGroups();
   if(active!=null&&!spans.ContainsKey(active))active=null;
  }
  Draw();
  if(query.Text.Length>0||(opened==""&&!byName))Filter();
  return committed;
 }
 void Next(){
  if(busy||queue.Count==0)return;busy=true;
  var job=queue.Dequeue();ThreadPool.QueueUserWorkItem(delegate{job();});
 }
 new FrameworkElement Icon(Tile t,int size,bool pic=false){
  Image im=pic?(Image)new FramedImage{X=t.X,Y=t.Y,Zoom=t.Zoom,Fit=t.Wide,Stretch=Stretch.Fill}:new Image{Stretch=Stretch.Uniform};
  if(!pic)im.Width=im.Height=size;
  RenderOptions.SetBitmapScalingMode(im,BitmapScalingMode.HighQuality);
  var g=new Grid();if(!pic){var f=Txt(t.Name.Substring(0,1),size*.54,blue,true);f.HorizontalAlignment=HorizontalAlignment.Center;g.Children.Add(f);}
  g.Children.Add(im);
  Action load=()=>{
   string key=t.Target+"|"+t.Icon+(pic?"pic":"");ImageSource val;
   if(cache.TryGetValue(key,out val)){im.Source=val;if(val!=null&&!pic)g.Children[0].Visibility=Visibility.Hidden;return;}
   if(waiting.ContainsKey(key)){waiting[key].Add(im);return;}
   waiting[key]=new List<Image>{im};
   var requestCache=cache;
   queue.Enqueue(delegate{
    ImageSource img=null;try{
     if(pic)img=Icons.Load(t.Target,t.Icon,520);
     else{
      var saved=Path.Combine(root,"icons");
      string hash;using(var sha=System.Security.Cryptography.SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(key))).Replace("-","");
      string path=Path.Combine(saved,hash+".png");
      if(File.Exists(path)&&File.GetLastWriteTimeUtc(path)>DateTime.UtcNow.AddDays(-5))img=Icons.Load(path,"",48);
      if(img==null){img=Icons.Load(t.Target,t.Icon,48);if(img!=null){
       Directory.CreateDirectory(saved);
       var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create((System.Windows.Media.Imaging.BitmapSource)img));using(var stream=File.Create(path))enc.Save(stream);
      }}
     }
    }catch{}
    Dispatcher.BeginInvoke(new Action(delegate{
     if(requestCache!=cache){busy=false;Next();return;}
     cache.Add(key,img);
     if(waiting.ContainsKey(key)){
      foreach(var item in waiting[key]){item.Source=img;if(img!=null&&!pic)((Grid)item.Parent).Children[0].Visibility=Visibility.Hidden;}
      waiting.Remove(key);
     }
     busy=false;Next();
    }),DispatcherPriority.Background);
   });Next();
  };
  if(t.Group==""){g.Tag=load;}else load();
  return g;
 }
 void VisibleIcons(){
  int first=Math.Max(0,(int)(appScroll.VerticalOffset/38)-1);for(int j=first;j<Math.Min(list.Children.Count,first+16);j++){var b=(Border)list.Children[j];if(b.Tag==null)continue;var a=(Action)b.Tag;b.Tag=null;a();}
 }
 void Run(Tile t){
  try{
   var psi=(t.Target.StartsWith("shell:",StringComparison.OrdinalIgnoreCase)?new ProcessStartInfo("explorer.exe","\""+t.Target+"\""):new ProcessStartInfo(t.Target));
   psi.UseShellExecute=true;
   Process.Start(psi);
   Track(t);
   if(!settings.KeepMenuOpen&&settings.HideOnLaunch)HideStartWindow();
  }catch(Exception ex){MessageBox.Show(t.Name+"\n"+ex.Message,"无法打开");}
 }

 static ControlTemplate menuShell,menuRow;
 ContextMenu GlassMenu(){
  if(menuShell==null){
   menuShell=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContextMenu'>
 <Border CornerRadius='8' Padding='4' BorderThickness='1' MinWidth='180'>
 <Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='.8,1'><GradientStop Color='#524B607A' Offset='0'/><GradientStop Color='#4C2D3D54' Offset='.45'/><GradientStop Color='#621D2A3D' Offset='1'/></LinearGradientBrush></Border.Background>
 <Border.BorderBrush><LinearGradientBrush StartPoint='0,0' EndPoint='1,1'><GradientStop Color='#D4FFFFFF' Offset='0'/><GradientStop Color='#44E2F3FF' Offset='.48'/><GradientStop Color='#80D6ECFF' Offset='1'/></LinearGradientBrush></Border.BorderBrush>
 <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/></Border></ControlTemplate>");
   menuRow=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='MenuItem'>
 <Border Name='tile' CornerRadius='6' Padding='11,0,16,0' Background='Transparent' Height='34'>
 <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
 <TextBlock Text='{TemplateBinding Tag}' FontFamily='Segoe Fluent Icons' Width='28' FontSize='15' VerticalAlignment='Center'/>
 <ContentPresenter ContentSource='Header' VerticalAlignment='Center'/></StackPanel></Border>
 <ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='tile' Property='Background' Value='#3AFFFFFF'/></Trigger>
 <Trigger Property='IsEnabled' Value='False'><Setter TargetName='tile' Property='Opacity' Value='.45'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
  }
  var m=new ContextMenu{Template=menuShell,HasDropShadow=false,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=13,Foreground=B(white)};
  m.Opened+=(s,e)=>{openMenus.Add(m);ApplyPopupGlass(m);};
  m.Closed+=(s,e)=>openMenus.Remove(m);
  return m;
 }
 static void AddSeparator(ContextMenu m){
  m.Items.Add(new Border{Height=1,Margin=new Thickness(10,4,10,4),Background=B("#30FFFFFF"),Focusable=false,IsHitTestVisible=false});
 }
 static MenuItem Entry(ContextMenu m,string label,string glyph,Action fn,bool danger=false){
  bool destructive=label.Contains("移除")||label.Contains("取消固定");
  bool remove=danger||destructive;
  if(destructive)AddSeparator(m);
  var item=new MenuItem{Template=menuRow,Header=label,Tag=glyph,Foreground=B(remove?"#FFFFBCB7":white),Margin=new Thickness(0,1,0,1)};
  item.Click+=(s,e)=>fn();m.Items.Add(item);return item;
 }
 void TextMenu(TextBox t){
  var m=GlassMenu();t.ContextMenu=m;
  var cut=Entry(m,"剪切","\uE8C6",()=>t.Cut());var copy=Entry(m,"复制","\uE8C8",()=>t.Copy());
  Entry(m,"粘贴","\uE77F",()=>t.Paste());Entry(m,"全选","\uE8B3",()=>t.SelectAll());
  m.Opened+=(s,e)=>cut.IsEnabled=copy.IsEnabled=t.SelectionLength>0;
 }
 static void MenuAction(ContextMenu m,string label,Action fn){
  string glyph=label.Contains("管理员")?"\uE7EF":label.Contains("位置")?"\uE8B7":label.Contains("卸载")?"\uE74D":label.Contains("取消固定")?"\uE77A":label.Contains("移除")?"\uE74D":label.Contains("固定")?"\uE718":label.Contains("添加")?"\uE710":label.Contains("调整")?"\uE7A8":label.Contains("替换")?"\uE8B1":label.Contains("显示")?"\uE9A6":label.Contains("裁剪")?"\uE7A8":"\uE8A7";
  Entry(m,label,glyph,fn,label=="卸载");
 }
 static string NormKey(string path){
  return LumenCloudSync.ExpandKnownFolders(path).ToLowerInvariant();
 }
 static bool IsFullPath(string p){
  return !string.IsNullOrEmpty(p)&&p.Length>=3&&p[1]==':'&&p[2]=='\\';
 }
 static string LnkStem(string path){
  if(!string.IsNullOrEmpty(path)&&path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
   return Path.GetFileNameWithoutExtension(path);
  return "";
 }
 internal bool SameApp(Tile a,Tile b){
  if(a==null||b==null)return false;
  if(ReferenceEquals(a,b))return true;
  if(!string.IsNullOrEmpty(a.Target)&&!string.IsNullOrEmpty(b.Target)&&a.Target.Equals(b.Target,StringComparison.OrdinalIgnoreCase))return true;

  string naT=NormKey(a.Target),naI=NormKey(a.Icon),nbT=NormKey(b.Target),nbI=NormKey(b.Icon);
  if(!string.IsNullOrEmpty(naT)&&naT==nbT)return true;
  if(IsFullPath(naI)&&(naI==nbT||naI==nbI))return true;
  if(IsFullPath(nbI)&&nbI==naT)return true;

  string[] aNames=new string[]{a.Name,Label(a),LnkStem(a.Target)};
  string[] bNames=new string[]{b.Name,Label(b),LnkStem(b.Target)};
  for(int i=0;i<aNames.Length;i++){
   if(string.IsNullOrWhiteSpace(aNames[i]))continue;
   for(int j=0;j<bNames.Length;j++){
    if(string.IsNullOrWhiteSpace(bNames[j]))continue;
    if(aNames[i].Trim().Equals(bNames[j].Trim(),StringComparison.OrdinalIgnoreCase))return true;
   }
  }
  return false;
 }
 [StructLayout(LayoutKind.Sequential,Pack=4)]
 struct PROPERTYKEY{public Guid fmtid;public uint pid;}

 [ComImport,Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IShellItem2{
  void BindToHandler();void GetParent();void GetDisplayName();void GetAttributes();void Compare();
  void GetPropertyStore();void GetPropertyStoreWithCreateObject();void GetPropertyStoreForKeys();void GetPropertyDescriptionList();
  void Update();void GetProperty();void GetCLSID();void GetFileTime();void GetInt32();
  [PreserveSig]int GetString(ref PROPERTYKEY key,[MarshalAs(UnmanagedType.LPWStr)]out string value);
 }

 [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
 static extern int SHCreateItemFromParsingName(string pszPath,IntPtr pbc,ref Guid riid,out IShellItem2 ppv);

 static readonly Guid IID_IShellItem2=new Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93");
 static PROPERTYKEY PKEY_Link_TargetParsingPath=new PROPERTYKEY{fmtid=new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"),pid=2};
 static PROPERTYKEY PKEY_Link_Arguments=new PROPERTYKEY{fmtid=new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"),pid=100};
 sealed class CachedLaunch{
  public string Signature;
  public DateTime Modified;
  public DateTime Expires;
 }
 static readonly System.Collections.Concurrent.ConcurrentDictionary<string,CachedLaunch> launchSigCache=
  new System.Collections.Concurrent.ConcurrentDictionary<string,CachedLaunch>(StringComparer.OrdinalIgnoreCase);

 static string ResolveShellTargetSignature(string target,bool refresh=false){
  if(string.IsNullOrWhiteSpace(target))return "";
  string normalized=NormKey(target);
  bool shortcut=IsFullPath(normalized)&&normalized.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase);
  if(IsFullPath(normalized)&&!shortcut)return normalized;
  if(!shortcut&&!target.StartsWith("shell:",StringComparison.OrdinalIgnoreCase))return "";
  string source=shortcut?normalized:target;
  try{
   DateTime now=DateTime.UtcNow;
   CachedLaunch cached;
   if(!refresh&&launchSigCache.TryGetValue(source,out cached)&&cached.Expires>now){
    if(!shortcut||File.GetLastWriteTimeUtc(source)==cached.Modified)return cached.Signature;
   }
   DateTime modified=shortcut?File.GetLastWriteTimeUtc(source):DateTime.MinValue;
   Guid iid=IID_IShellItem2;
   IShellItem2 item;
   if(SHCreateItemFromParsingName(source,IntPtr.Zero,ref iid,out item)!=0||item==null)return "";
   try{
    string path,args;
    if(item.GetString(ref PKEY_Link_TargetParsingPath,out path)<0)return "";
    string exe=NormKey(path);
    if(!IsFullPath(exe))return "";
    item.GetString(ref PKEY_Link_Arguments,out args);
    string arguments=(args??"").Trim();
    string signature=arguments.Length>0?exe+" || "+arguments:exe;
    launchSigCache[source]=new CachedLaunch{Signature=signature,Modified=modified,Expires=now.AddSeconds(30)};
    return signature;
   }finally{Marshal.ReleaseComObject(item);}
  }catch(Exception ex){Debug.WriteLine(ex.Message);return "";}
 }

 static bool SameTarget(Tile a,Tile b){
  if(a==null||b==null||string.IsNullOrEmpty(a.Target)||string.IsNullOrEmpty(b.Target))return false;
  if(NormKey(a.Target)==NormKey(b.Target))return true;
  string signature=ResolveShellTargetSignature(a.Target);
  return signature.Length>0&&signature==ResolveShellTargetSignature(b.Target);
 }

 Tile FindPinned(Tile tile,bool requireUnique=false){
  if(tile==null||string.IsNullOrWhiteSpace(tile.Target))return null;
  var candidates=pins.Where(x=>!IsPic(x.Group)&&!IsRecent(x.Group)).ToList();
  if(candidates.Contains(tile))return tile;

  string target=NormKey(tile.Target);
  if(!requireUnique){
   var exact=candidates.FirstOrDefault(x=>NormKey(x.Target)==target);
   if(exact!=null)return exact;
  }
  // Destructive actions re-read shortcuts even when the modified time was preserved.
  string signature=ResolveShellTargetSignature(tile.Target,requireUnique);
  Tile match=null;
  foreach(var pin in candidates){
   if(NormKey(pin.Target)!=target&&(signature.Length==0||
      ResolveShellTargetSignature(pin.Target,requireUnique)!=signature))continue;
   if(!requireUnique)return pin;
   if(match!=null)return null;
   match=pin;
  }
  return match;
 }

 internal bool IsPinned(Tile t){return FindPinned(t)!=null;}

 internal void UnpinTarget(Tile t){
  Tile pin=FindPinned(t,true);
  if(pin==null){
   Notify("无法唯一定位磁贴，请在对应分组中取消固定");
   return;
  }
  if(pins.Remove(pin)&&Save())Notify("已从「开始」屏幕取消固定");
 }
 string ResolveShortcutTarget(string lnkPath){
  object shell=null;object sc=null;
  try{
   Type t=Type.GetTypeFromProgID("WScript.Shell");
   if(t==null)return null;
   shell=Activator.CreateInstance(t);
   sc=t.InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{lnkPath});
   if(sc==null)return null;
   string tp=Convert.ToString(sc.GetType().InvokeMember("TargetPath",System.Reflection.BindingFlags.GetProperty,null,sc,null));
   if(!string.IsNullOrEmpty(tp)&&(File.Exists(tp)||Directory.Exists(tp)))return tp;
  }catch{}
  finally{
   if(sc!=null&&Marshal.IsComObject(sc))try{Marshal.ReleaseComObject(sc);}catch{}
   if(shell!=null&&Marshal.IsComObject(shell))try{Marshal.ReleaseComObject(shell);}catch{}
  }
  return null;
 }
 string ResolvePhysicalFilePath(Tile t){
  if(t==null)return null;
  string target=t.Target??"";
  if(IsFullPath(target)&&(File.Exists(target)||Directory.Exists(target))){
   if(target.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
    string resolved=ResolveShortcutTarget(target);
    if(!string.IsNullOrEmpty(resolved))return resolved;
   }
   return target;
  }
  string expanded=LumenCloudSync.ExpandKnownFolders(target);
  if(IsFullPath(expanded)&&(File.Exists(expanded)||Directory.Exists(expanded))){
   return expanded;
  }
  if(IsFullPath(t.Icon)&&(File.Exists(t.Icon)||Directory.Exists(t.Icon))){
   return t.Icon;
  }
  return null;
 }
 bool CanRunAsAdmin(Tile t){
  string phys=ResolvePhysicalFilePath(t);
  if(!string.IsNullOrEmpty(phys)){
   string ext=Path.GetExtension(phys).ToLowerInvariant();
   if(ext==".exe"||ext==".bat"||ext==".cmd"||ext==".msc"||ext==".lnk")return true;
  }
  if(t!=null&&IsFullPath(t.Target)&&t.Target.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return true;
  return false;
 }
 void RunAsAdmin(Tile t){
  try{
   string phys=ResolvePhysicalFilePath(t);
   if(string.IsNullOrEmpty(phys))return;
   var psi=new ProcessStartInfo(phys){UseShellExecute=true,Verb="runas"};
   Process.Start(psi);
   Track(t);
   if(!settings.KeepMenuOpen&&settings.HideOnLaunch)HideStartWindow();
  }catch(Win32Exception){}
  catch(Exception ex){MessageBox.Show(t.Name+"\n"+ex.Message,"无法以管理员身份运行");}
 }
 void OpenFileLocation(Tile t){
  try{
   string phys=ResolvePhysicalFilePath(t);
   if(string.IsNullOrEmpty(phys))return;
   if(Directory.Exists(phys))Process.Start(new ProcessStartInfo("explorer.exe","\""+phys+"\""){UseShellExecute=true});
   else Process.Start(new ProcessStartInfo("explorer.exe","/select,\""+phys+"\""){UseShellExecute=true});
   if(!settings.KeepMenuOpen&&settings.HideOnLaunch)HideStartWindow();
  }catch{}
 }
 void OpenUninstallSettings(){
  try{
   Process.Start(new ProcessStartInfo("ms-settings:appsfeatures"){UseShellExecute=true});
   if(!settings.KeepMenuOpen&&settings.HideOnLaunch)HideStartWindow();
  }catch{}
 }
 void PopulateTileMenu(ContextMenu menu,Tile t){PopulateTileMenu(menu,t,false);}
 void PopulateTileMenu(ContextMenu menu,Tile t,bool fromRecentCard){
  menu.Items.Clear();
  Action<string,Action> option=(name,action)=>MenuAction(menu,name,action);
  option("打开",()=>Run(t));
  if(CanRunAsAdmin(t))option("以管理员身份运行",()=>RunAsAdmin(t));
  if(!string.IsNullOrEmpty(ResolvePhysicalFilePath(t)))option("打开文件所在位置",()=>OpenFileLocation(t));
  AddSeparator(menu);
  if(t.Group==""||fromRecentCard){
   if(IsPinned(t))option("从「开始」屏幕取消固定",()=>UnpinTarget(t));
   else option("固定到「开始」屏幕",()=>Add(t,StandaloneGroupKey,null));
   if(fromRecentCard)option("从最近使用中移除",()=>RemoveFromRecent(t));
  }else{
   option("从「开始」屏幕取消固定",()=>{if(pins.Remove(t)&&Save())Notify("已从「开始」屏幕取消固定");});
  }
  if(t!=null&&!Directory.Exists(t.Target??"")){
   AddSeparator(menu);
   option("卸载",OpenUninstallSettings);
  }
 }
 internal ContextMenu BuildTileMenu(Tile t){
  var m=GlassMenu();
  PopulateTileMenu(m,t,false);
  return m;
 }
 void Drag(Border b,Tile t){Drag(b,t,false);}
 void Drag(Border b,Tile t,bool fromRecentCard){
  Point start=new Point();bool down=false;
  b.MouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(this);down=true;b.CaptureMouse();e.Handled=true;};
  b.MouseMove+=(s,e)=>{if(down&&e.LeftButton==MouseButtonState.Pressed&&(e.GetPosition(this)-start).Length>7){down=false;b.ReleaseMouseCapture();holdOpenCount++;try{DragDrop.DoDragDrop(b,new DataObject("LumenTile",t),DragDropEffects.Copy|DragDropEffects.Move);}finally{if(holdOpenCount>0)holdOpenCount--;}}};
  b.MouseLeftButtonUp+=(s,e)=>{if(!down)return;down=false;b.ReleaseMouseCapture();e.Handled=true;if(b.IsMouseOver)Run(t);};
  b.LostMouseCapture+=(s,e)=>down=false;
  var menu=GlassMenu();
  menu.Opened+=(s,e)=>PopulateTileMenu(menu,t,fromRecentCard);
  menu.Items.Add(new MenuItem{Visibility=Visibility.Collapsed});
  b.ContextMenu=menu;
 }
 internal void Add(Tile t,string group,Tile before,bool after=false){
  if(t==before)return;
  if(IsPic(t.Group))return;
  bool droppedOnRecent=IsRecent(group);
  if(string.IsNullOrEmpty(group)||IsPic(group)||droppedOnRecent)group=StandaloneGroupKey;
  bool fromOutside=(t.Group==""||IsRecent(t.Group));
  if(fromOutside){
   var existing=FindPinned(t);
   if(existing!=null){
    string gName=IsStandalone(existing.Group)?"独立快捷方式":(titles.ContainsKey(existing.Group)?titles[existing.Group]:existing.Group);
    Notify("已固定在 "+gName);
    return;
   }
   t=new Tile(group,Label(t),t.Target,t.Icon);
  }else{
   if(pins.Any(x=>x!=t&&x.Group==group&&SameTarget(x,t))){
    string dupName=IsStandalone(group)?"独立快捷方式":(titles.ContainsKey(group)?titles[group]:group);
    Notify("已在 "+dupName+" 中");
    return;
   }
  }
  pins.Remove(t);t.ImportedId=null;t.Group=group;int j=before!=null?pins.IndexOf(before):-1;if(j>=0&&before.Group==group)pins.Insert(j+(after?1:0),t);else pins.Add(t);if(!Save())return;
  if(droppedOnRecent)Notify("「最近使用」为自动记录，已放到下方独立区域");
  else if(IsStandalone(group))Notify(fromOutside?"已独立固定到下方":"已移至下方独立区域");
  else Notify("已固定到 "+(titles.ContainsKey(group)?titles[group]:group));
  if(fromOutside&&IsStandalone(group)){
   Dispatcher.BeginInvoke(new Action(delegate{if(boardScroll!=null)boardScroll.ScrollToEnd();}),DispatcherPriority.Loaded);
  }
 }
 void DropZone(Border b,string group,Tile before=null){
  b.AllowDrop=true;var orig=b.BorderBrush;bool mark=before!=null&&!IsPic(group);if(mark)b.BorderThickness=new Thickness(2,0,2,0);
  b.DragOver+=(s,e)=>{
   if(e.Data.GetDataPresent("LumenGroup"))return;
   bool ok=e.Data.GetDataPresent(DataFormats.FileDrop)||e.Data.GetDataPresent("LumenTile");
   e.Effects=ok?DragDropEffects.Copy:DragDropEffects.None;
   if(ok){if(mark){bool right=e.GetPosition(b).X>b.ActualWidth/2;b.BorderBrush=right?Grad("#00FFFFFF",blue,0):Grad(blue,"#00FFFFFF",0);}else b.BorderBrush=B(blue);}
   e.Handled=true;
  };
  b.DragLeave+=(s,e)=>b.BorderBrush=orig;
  b.Drop+=(s,e)=>{
   if(e.Data.GetDataPresent("LumenGroup"))return;
   b.BorderBrush=orig;e.Handled=true;
   if(e.Data.GetDataPresent("LumenTile")){Add((Tile)e.Data.GetData("LumenTile"),group,before,mark&&e.GetPosition(b).X>b.ActualWidth/2);return;}
   if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
   Import((string[])e.Data.GetData(DataFormats.FileDrop),group,before);
  };
 }
 void Import(string[] files,string group,Tile before){
  foreach(string f in files){
   if(File.Exists(f)&&Picture(f))continue;
   if(!File.Exists(f)&&!Directory.Exists(f))continue;
   var n=Path.GetFileNameWithoutExtension(f);if(String.IsNullOrWhiteSpace(n))n=f;
   Add(new Tile("",n,f),group,before);
  }
  AddPictures(files,group);
 }

 StackPanel[] columns=new StackPanel[3];
 Grid left;
 Grid leftHeader;
 TextBlock title;
 internal Border back;
 static ControlTemplate tipTemplate;
 static CustomPopupPlacement[] PlaceTipAbove(Size popupSize,Size targetSize,Point offset){
  double x=(targetSize.Width-popupSize.Width)/2.0;
  return new CustomPopupPlacement[]{
   new CustomPopupPlacement(new Point(x,-popupSize.Height-7),PopupPrimaryAxis.Horizontal),
   new CustomPopupPlacement(new Point(x,targetSize.Height+7),PopupPrimaryAxis.Horizontal)
  };
 }
 static void Tip(FrameworkElement el,string text,int delay=410){
  if(tipTemplate==null)tipTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToolTip'>
 <Border Padding='10,5' CornerRadius='8' BorderThickness='1'>
 <Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='#544E6480' Offset='0'/><GradientStop Color='#4A2F4058' Offset='.5'/><GradientStop Color='#5E202E42' Offset='1'/></LinearGradientBrush></Border.Background>
 <Border.BorderBrush><LinearGradientBrush StartPoint='0,0' EndPoint='.55,1'><GradientStop Color='#D6FFFFFF' Offset='0'/><GradientStop Color='#4CE4F4FF' Offset='.5'/><GradientStop Color='#84D8EEFF' Offset='1'/></LinearGradientBrush></Border.BorderBrush>
 <TextBlock Text='{Binding Content, RelativeSource={RelativeSource TemplatedParent}}' FontFamily='Microsoft YaHei UI' FontSize='12' FontWeight='Medium' Foreground='#FFF8FCFF' MaxWidth='280' TextWrapping='Wrap'/></Border></ControlTemplate>");
  var tip=new ToolTip{Content=text,Template=tipTemplate,HasDropShadow=false,Placement=PlacementMode.Custom,CustomPopupPlacementCallback=PlaceTipAbove,IsHitTestVisible=false};
  tip.Opened+=(s,e)=>ApplyPopupGlass(tip);
  el.ToolTip=tip;ToolTipService.SetInitialShowDelay(el,delay);ToolTipService.SetBetweenShowDelay(el,90);ToolTipService.SetShowDuration(el,4100);
 }
 internal class EntryRow{
  public Tile App;public string Text,Folder;
  public EntryRow(Tile app,string label,string folder=null){App=app;Text=label;Folder=folder;}
 }
 internal List<EntryRow> filtered=new List<EntryRow>();
 Dictionary<Tile,string> folder=new Dictionary<Tile,string>(),labels=new Dictionary<Tile,string>();
 internal Dictionary<Tile,int> rank=new Dictionary<Tile,int>();
 Dictionary<string,long> usage=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
 Dictionary<string,long> lastUsed=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
 Dictionary<string,Tile> recentMeta=new Dictionary<string,Tile>(StringComparer.OrdinalIgnoreCase);
 internal string usagePath=Path.Combine(root,"usage.xml");
 string opened="";
 bool byName;
 double rememberedOffset;
 void ReadCatalog(){
  folder.Clear();labels.Clear();rank.Clear();usage.Clear();lastUsed.Clear();recentMeta.Clear();
  string path=Path.Combine(root,"catalog.tsv");
  var lookup=File.Exists(path)?File.ReadLines(path).Select(x=>x.Split('\t')).Where(x=>x.Length>=4).ToLookup(x=>x[0]):null;
  foreach(var t in apps){
   var row=lookup==null?null:lookup[t.Target].FirstOrDefault();int score;
   folder[t]=row!=null?row[1]:"";rank[t]=row!=null&&int.TryParse(row[2],out score)?score:0;
   labels[t]=row!=null&&row[3].Length>0?row[3]:t.Name;
  }
  if(File.Exists(usagePath))try{
   var u=XElement.Load(usagePath);
   byName=(bool?)u.Attribute("byName")??false;
   foreach(var e in u.Elements("app")){
    string key=(string)e.Attribute("key");
    if(string.IsNullOrEmpty(key))continue;
    long cnt=(long?)e.Attribute("count")??0;
    long lst=(long?)e.Attribute("last")??0;
    string nm=(string)e.Attribute("name");
    string ic=(string)e.Attribute("icon")??"";
    usage[key]=cnt;
    if(lst>0)lastUsed[key]=lst;
    if(!string.IsNullOrEmpty(nm))recentMeta[key]=new Tile("",nm,key,ic);
   }
  }catch{usage.Clear();lastUsed.Clear();recentMeta.Clear();}
 }
 bool StoreUsage(){
  try{
   var keys=new HashSet<string>(usage.Keys,StringComparer.OrdinalIgnoreCase);
   foreach(var k in lastUsed.Keys)keys.Add(k);
   var u=new XElement("usage",new XAttribute("byName",byName),keys.Select(k=>{
    long cnt=0,lst=0;usage.TryGetValue(k,out cnt);lastUsed.TryGetValue(k,out lst);
    Tile meta;recentMeta.TryGetValue(k,out meta);
    var el=new XElement("app",new XAttribute("key",k),new XAttribute("count",cnt));
    if(lst>0)el.Add(new XAttribute("last",lst));
    if(meta!=null){el.Add(new XAttribute("name",meta.Name));if(!string.IsNullOrEmpty(meta.Icon))el.Add(new XAttribute("icon",meta.Icon));}
    return el;
   }));
   u.Save(usagePath+".tmp");if(File.Exists(usagePath))File.Replace(usagePath+".tmp",usagePath,null);else File.Move(usagePath+".tmp",usagePath);
   return true;
  }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
 }
 Tile Match(Tile p){return apps.FirstOrDefault(t=>SameApp(t,p));}
 long Hits(Tile t){long n;return usage.TryGetValue(t.Target,out n)?n:0;}
 static readonly HashSet<string> GenericExeStems=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
  "launcher","app","setup","uninstall","update","helper","host","service",
  "node","python","pythonw","java","javaw","conhost","rundll32","msiexec",
  "dllhost","svchost","powershell","pwsh"
 };
 static readonly Dictionary<string,string> ProcessAliases=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
  {"steamwebhelper","steam"},
  {"blender","blender-launcher"},
  {"wps","ksolaunch"},
  {"wpp","ksolaunch"},
  {"et","ksolaunch"}
 };
 internal Tile ResolveForegroundApp(string exePath,string aumid,string windowTitle){
  if(!string.IsNullOrEmpty(aumid)){
   string fullAumid="shell:AppsFolder\\"+aumid;
   var appExact=apps.FirstOrDefault(a=>a.Target.Equals(fullAumid,StringComparison.OrdinalIgnoreCase));
   if(appExact!=null)return appExact;
   var pinExact=pins.FirstOrDefault(p=>!IsPic(p.Group)&&p.Target.Equals(fullAumid,StringComparison.OrdinalIgnoreCase));
   if(pinExact!=null)return Match(pinExact)??pinExact;

   int bang=aumid.IndexOf('!');
   if(bang>0){
    string familyPrefix="shell:AppsFolder\\"+aumid.Substring(0,bang+1);
    var appFam=apps.FirstOrDefault(a=>a.Target.StartsWith(familyPrefix,StringComparison.OrdinalIgnoreCase));
    if(appFam!=null)return appFam;
    var pinFam=pins.FirstOrDefault(p=>!IsPic(p.Group)&&p.Target.StartsWith(familyPrefix,StringComparison.OrdinalIgnoreCase));
    if(pinFam!=null)return Match(pinFam)??pinFam;
   }
  }

  if(!string.IsNullOrEmpty(exePath)){
   string normExe=NormKey(exePath);
   var pinExactPath=pins.FirstOrDefault(p=>!IsPic(p.Group)&&((IsFullPath(p.Icon)&&NormKey(p.Icon)==normExe)||(IsFullPath(p.Target)&&NormKey(p.Target)==normExe)));
   if(pinExactPath!=null)return Match(pinExactPath)??pinExactPath;
   var appExactPath=apps.FirstOrDefault(a=>NormKey(a.Target)==normExe);
   if(appExactPath!=null)return appExactPath;

   string exeName=Path.GetFileName(exePath);
   string exeStem=Path.GetFileNameWithoutExtension(exePath);
   string aliasStem;
   if(ProcessAliases.TryGetValue(exeStem,out aliasStem)){
    exeStem=aliasStem;
    exeName=aliasStem+".exe";
   }
   string exeDir=Path.GetDirectoryName(exePath)??"";
   string normDir=NormKey(exeDir);
   bool isGeneric=GenericExeStems.Contains(exeStem);

   Tile dirMatchedPin=null;
   Tile stemMatchedPin=null;
   foreach(var p in pins){
    if(IsPic(p.Group)||!IsFullPath(p.Icon))continue;
    string pStem=Path.GetFileNameWithoutExtension(p.Icon);
    if(!string.Equals(pStem,exeStem,StringComparison.OrdinalIgnoreCase))continue;
    string pDir=NormKey(Path.GetDirectoryName(p.Icon)??"");
    if(!string.IsNullOrEmpty(pDir)&&(normDir==pDir||normDir.StartsWith(pDir+"\\",StringComparison.OrdinalIgnoreCase))){
     dirMatchedPin=p;
     break;
    }
    if(!isGeneric&&stemMatchedPin==null)stemMatchedPin=p;
   }
   if(dirMatchedPin!=null)return Match(dirMatchedPin)??dirMatchedPin;
   if(stemMatchedPin!=null)return Match(stemMatchedPin)??stemMatchedPin;

   if(!isGeneric){
    string suffix="\\"+exeName;
    var appBySuffix=apps.FirstOrDefault(a=>(!rank.ContainsKey(a)||rank[a]<90)&&a.Target.EndsWith(suffix,StringComparison.OrdinalIgnoreCase));
    if(appBySuffix!=null)return appBySuffix;
    var appByStem=apps.FirstOrDefault(a=>(!rank.ContainsKey(a)||rank[a]<90)&&(string.Equals(a.Name,exeStem,StringComparison.OrdinalIgnoreCase)||string.Equals(Label(a),exeStem,StringComparison.OrdinalIgnoreCase)));
    if(appByStem!=null)return appByStem;

    string lowerExe=exePath.ToLowerInvariant();
    string lowerStem=exeStem.ToLowerInvariant();
    bool isSysPath=lowerExe.StartsWith(@"c:\windows\system32\")||
                   lowerExe.StartsWith(@"c:\windows\syswow64\")||
                   lowerExe.StartsWith(@"c:\windows\systemapps\")||
                   lowerExe.StartsWith(@"c:\windows\immersivecontrolpanel\");
    bool isNoiseStem=lowerStem.Contains("webview")||lowerStem.Contains("crash")||lowerStem.Contains("uninst")||lowerStem.Contains("updater");
    if(!isSysPath&&!isNoiseStem&&File.Exists(exePath)){
     string friendly=exeStem;
     try{
      var fvi=FileVersionInfo.GetVersionInfo(exePath);
      if(!string.IsNullOrWhiteSpace(fvi.FileDescription))friendly=fvi.FileDescription.Trim();
      else if(!string.IsNullOrWhiteSpace(fvi.ProductName))friendly=fvi.ProductName.Trim();
     }catch{}
     return new Tile("",friendly,exePath,exePath);
    }
   }
  }
  return null;
 }
 internal bool TrackForeground(string exePath,string aumid,string windowTitle,bool deferredUi){
  var t=ResolveForegroundApp(exePath,aumid,windowTitle);
  if(t==null||IsPic(t.Group))return false;
  t=Match(t)??t;
  if(rank.ContainsKey(t)&&rank[t]>=90)return false;
  var cur=RecentApps();
  if(cur.Count>0&&SameApp(cur[0],t))return false;
  long now=DateTime.UtcNow.Ticks;
  long maxPrev=lastUsed.Count>0?lastUsed.Values.Max():0;
  long stamp=now>maxPrev?now:maxPrev+1;
  usage[t.Target]=Hits(t)+1;
  lastUsed[t.Target]=stamp;
  recentMeta[t.Target]=new Tile("",Label(t),t.Target,t.Icon);
  StoreUsage();
  if(deferredUi&&!IsVisible){
   recentDirty=true;
  }else{
   recentDirty=false;
   Draw();
   if(query.Text.Length==0&&opened=="")Filter();
  }
  return true;
 }
 void SeedInitialRecentFromOpenWindows(){
  if(lastUsed.Count>=5)return;
  var open=LumenUsageTracker.EnumerateOpenWindowsInZOrder((uint)Process.GetCurrentProcess().Id,12);
  var toAdd=new List<Tile>();
  var already=RecentApps();
  foreach(var info in open){
   if(toAdd.Count>=5)break;
   var t=ResolveForegroundApp(info.ExePath,info.Aumid,info.WindowTitle);
   if(t==null||IsPic(t.Group))continue;
   t=Match(t)??t;
   if(rank.ContainsKey(t)&&rank[t]>=90)continue;
   if(already.Any(a=>SameApp(a,t))&&lastUsed.ContainsKey(t.Target))continue;
   if(toAdd.Any(x=>SameApp(x,t)))continue;
   toAdd.Add(t);
  }
  if(toAdd.Count==0)return;
  long baseTick=Math.Max(DateTime.UtcNow.Ticks,lastUsed.Count>0?lastUsed.Values.Max()+1:0);
  long added=0;
  for(int i=toAdd.Count-1;i>=0;i--){
   var t=toAdd[i];
   if(lastUsed.ContainsKey(t.Target))continue;
   lastUsed[t.Target]=baseTick+added;
   if(!usage.ContainsKey(t.Target)||usage[t.Target]<=0)usage[t.Target]=1;
   recentMeta[t.Target]=new Tile("",Label(t),t.Target,t.Icon);
   added++;
  }
  if(added>0){
   StoreUsage();
   Draw();
   if(query.Text.Length==0&&opened=="")Filter();
  }
 }
 internal void Track(Tile p){
  if(p==null||IsPic(p.Group))return;
  var t=Match(p)??p;if(rank.ContainsKey(t)&&rank[t]>=90)return;
  long now=DateTime.UtcNow.Ticks;
  long maxPrev=lastUsed.Count>0?lastUsed.Values.Max():0;
  long stamp=now>maxPrev?now:maxPrev+1;
  usage[t.Target]=Hits(t)+1;
  lastUsed[t.Target]=stamp;
  recentMeta[t.Target]=new Tile("",Label(t),t.Target,t.Icon);
  StoreUsage();
  Draw();
  if(query.Text.Length==0&&opened=="")Filter();
 }
 string Label(Tile t){return labels.ContainsKey(t)?labels[t]:t.Name;}
 Tile ResolveRecentKey(string key){
  string nk=NormKey(key);
  var app=apps.FirstOrDefault(a=>a.Target.Equals(key,StringComparison.OrdinalIgnoreCase)||(!string.IsNullOrEmpty(nk)&&NormKey(a.Target)==nk));
  if(app!=null)return app;
  var pin=pins.FirstOrDefault(p=>!IsPic(p.Group)&&(p.Target.Equals(key,StringComparison.OrdinalIgnoreCase)||(!string.IsNullOrEmpty(nk)&&NormKey(p.Target)==nk)));
  if(pin!=null)return Match(pin)??pin;
  Tile meta;
  if(recentMeta.TryGetValue(key,out meta))return meta;
  return null;
 }
 internal List<Tile> RecentApps(){
  var result=new List<Tile>();
  Action<Tile> tryAdd=cand=>{
   if(cand==null||result.Count>=5)return;
   if(rank.ContainsKey(cand)&&rank[cand]>=90)return;
   if(result.Any(r=>SameApp(r,cand)))return;
   result.Add(cand);
  };
  foreach(var pair in lastUsed.Where(kv=>kv.Value>0).OrderByDescending(kv=>kv.Value)){
   tryAdd(ResolveRecentKey(pair.Key));
   if(result.Count>=5)return result;
  }
  foreach(var pair in usage.Where(kv=>kv.Value>0).OrderByDescending(kv=>kv.Value)){
   tryAdd(ResolveRecentKey(pair.Key));
   if(result.Count>=5)return result;
  }
  foreach(var p in pins.Where(x=>IsRecent(x.Group))){
   tryAdd(Match(p)??p);
   if(result.Count>=5)return result;
  }
  return result;
 }
 void RemoveFromRecent(Tile t){
  if(t==null)return;
  var dropKeys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  foreach(var k in usage.Keys.Concat(lastUsed.Keys).Concat(recentMeta.Keys).Distinct(StringComparer.OrdinalIgnoreCase)){
   var resolved=ResolveRecentKey(k);
   if(k.Equals(t.Target,StringComparison.OrdinalIgnoreCase)||(resolved!=null&&SameTarget(resolved,t)))dropKeys.Add(k);
  }
  int removed=pins.RemoveAll(p=>IsRecent(p.Group)&&SameTarget(p,t));
  if(removed>0&&!Save())return;
  foreach(var k in dropKeys){usage.Remove(k);lastUsed.Remove(k);recentMeta.Remove(k);}
  bool stored=StoreUsage();
  if(!stored)ReadCatalog();
  Draw();
  Filter();
  Notify(stored?"已从最近使用中移除":"最近使用记录未能保存");
 }
 void Section(string text){filtered.Add(new EntryRow(null,text));}
 void AppRow(Tile t){filtered.Add(new EntryRow(t,Label(t)));}
 void ChangeFolder(string name){
  if(name!=""){rememberedOffset=appScroll.VerticalOffset;opened=name;Filter();}
  else{opened="";Filter();while(list.Children.Count<filtered.Count&&list.Children.Count*38<rememberedOffset+540)Append();appScroll.ScrollToVerticalOffset(rememberedOffset);}
 }
 void ChangeSort(){
  if(opened!=""){ChangeFolder("");return;}
  var menu=GlassMenu();
  Action<bool> sort=v=>{byName=v;StoreUsage();Filter();};
  Entry(menu,"最近优先",byName?"":"\uE73E",()=>sort(false));
  Entry(menu,"按名称排序",byName?"\uE73E":"",()=>sort(true));
  menu.PlacementTarget=back;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
 }
 void ApplyRowSelection(int newIndex){
  if(selectedRowIndex>=0&&selectedRowIndex<rowBorders.Count&&rowBorders[selectedRowIndex]!=null){
   var prev=rowBorders[selectedRowIndex];
   prev.Background=B("#01FFFFFF");
   prev.BorderBrush=Brushes.Transparent;
   prev.BorderThickness=new Thickness(0);
  }
  selectedRowIndex=newIndex;
  if(selectedRowIndex>=0&&selectedRowIndex<rowBorders.Count&&rowBorders[selectedRowIndex]!=null){
   var cur=rowBorders[selectedRowIndex];
   cur.Background=B("#2EFFFFFF");
   cur.BorderBrush=B("#75D8EEFF");
   cur.BorderThickness=new Thickness(1);
   cur.BringIntoView();
  }
 }
 void MoveRowSelection(int delta){
  if(filtered.Count==0)return;
  int idx=selectedRowIndex;
  for(int step=0;step<filtered.Count;step++){
   if(idx<0)idx=(delta>0)?0:(filtered.Count-1);
   else idx+=delta;
   if(idx<0)idx=filtered.Count-1;
   if(idx>=filtered.Count)idx=0;
   while(idx>=list.Children.Count&&list.Children.Count<filtered.Count)Append();
   if(filtered[idx].App!=null||filtered[idx].Folder!=null){
    ApplyRowSelection(idx);
    return;
   }
  }
 }
 void Filter(){
  if(animActive&&animOpening)ResetStaggerItems(true);
  string q=query.Text.Trim();hint.Visibility=q.Length==0?Visibility.Visible:Visibility.Collapsed;
  list.Children.Clear();rowBorders.Clear();selectedRowIndex=-1;appScroll.ScrollToTop();filtered.Clear();
  if(q!="")opened="";
  title.Text=q!=""?"搜索结果":opened!=""?opened:"所有应用";title.MaxWidth=132;title.HorizontalAlignment=HorizontalAlignment.Left;
  back.Visibility=q==""?Visibility.Visible:Visibility.Collapsed;
  ((TextBlock)back.Child).Text=opened!=""?"‹  返回":byName?"名称排序  ⌄":"最近优先  ⌄";
  if(q!=""){
   var matches=apps.Concat(pins.Where(x=>!IsPic(x.Group)&&Match(x)==null)).Where(x=>Label(x).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0||x.Name.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0||(folder.ContainsKey(x)&&folder[x].IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0));
   foreach(var x in matches.OrderBy(t=>Label(t).Equals(q,StringComparison.OrdinalIgnoreCase)?0:Label(t).StartsWith(q,StringComparison.OrdinalIgnoreCase)?1:2).ThenBy(t=>rank.ContainsKey(t)?rank[t]:0).ThenByDescending(Hits).ThenBy(Label))AppRow(x);
  }else if(opened!=""){
   var group=apps.Where(t=>folder[t]==opened).OrderBy(t=>rank[t]).ThenBy(Label).ToList();
   bool helpers=false;
   foreach(var t in group){if(!helpers&&rank[t]>0&&group.Any(z=>rank[z]==0)){Section("配套工具");helpers=true;}AppRow(t);}
  }else{
   var hot=byName?new List<Tile>():RecentApps();
   if(hot.Count>0){Section("最近使用");foreach(var t in hot)AppRow(t);Section("应用与文件夹");}
   var top=apps.Where(t=>folder[t]==""&&!hot.Any(h=>SameApp(h,t))).Select(t=>new EntryRow(t,Label(t))).Concat(apps.Where(t=>folder[t]!="").GroupBy(t=>folder[t]).Select(g=>new EntryRow(null,g.Key,g.Key)));
   filtered.AddRange(top.OrderBy(x=>x.Text,StringComparer.CurrentCultureIgnoreCase));
  }
  Append();
  if(q.Length>0){
   for(int i=0;i<filtered.Count;i++){
    if(filtered[i].App!=null||filtered[i].Folder!=null){ApplyRowSelection(i);break;}
   }
  }
 }
 void Append(){
  foreach(var r in filtered.Skip(list.Children.Count).Take(20)){
   int rowIdx=list.Children.Count;
   if(r.App==null&&r.Folder==null){
    var bar=Columns(0,115);var section=Txt(r.Text,12,"#B8FFFFFF",true);section.Margin=new Thickness(10,0,0,0);At(bar,section,0);At(bar,new Border{Background=B("#26FFFFFF"),Height=1,Margin=new Thickness(0,0,9,0)},1);
    var header=Box(bar,"#00FFFFFF");header.Height=38;list.Children.Add(header);rowBorders.Add(null);continue;
   }
   var row=Columns(36,0,r.Folder!=null?23:1);
   var label=Txt(r.Text,13);label.Margin=new Thickness(6,0,4,0);At(row,label,1);
   var b=Box(row,"#01FFFFFF",9);b.Height=38;Hover(b);
   if(r.Folder!=null){
    var primary=apps.Where(t=>folder[t]==r.Folder).OrderBy(t=>rank[t]).First();var icon=Icon(primary,23);At(row,icon,0);b.Tag=icon.Tag;
    var arr=Txt("\uE76C",11,muted);arr.FontFamily=new FontFamily("Segoe Fluent Icons");At(row,arr,2);
    b.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;ChangeFolder(r.Folder);};
   }else{
    var t=r.App;var ico=Icon(t,23);At(row,ico,0);Drag(b,t);b.Tag=ico.Tag;
   }
   label.SizeChanged+=(s,e)=>{var m=new FormattedText(r.Text,System.Globalization.CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),label.FontSize,Brushes.White,VisualTreeHelper.GetDpi(label).PixelsPerDip);if(m.Width>label.ActualWidth+1)Tip(b,r.Text,600);else b.ToolTip=null;};
   list.Children.Add(b);
   rowBorders.Add(b);
   if(rowIdx==selectedRowIndex){b.Background=B("#2EFFFFFF");b.BorderBrush=B("#75D8EEFF");b.BorderThickness=new Thickness(1);}
  }
  VisibleIcons();if(list.Children.Count==0)list.Children.Add(Box(Txt("未找到应用",13,muted),"#00FFFFFF",8,12));
 }

 Grid stage=new Grid();

 readonly LinearGradientBrush edge=NewEdge(), surface=NewSurface();
 LinearGradientBrush Rim(){return edge;}
 internal static Color GlassColor(LumenSettings cfg){
  int tone=cfg.GlassTone;
  var c=B(cfg.GlassBase).Color;
  if(tone==0)return c;
  double t=Math.Abs(tone)/100d;
  if(cfg.GlassBase!=LumenSettings.DefaultBase)return Color.FromRgb((byte)Math.Min(255,c.R+t*(tone>0?152:0)),(byte)Math.Min(255,c.G+t*(tone>0?47:65)),(byte)Math.Min(255,c.B+t*(tone>0?0:154)));
  return Color.FromRgb((byte)(c.R*(1-t)+t*(tone>0?176:24)),(byte)(c.G*(1-t)+t*(tone>0?83:101)),(byte)(c.B*(1-t)+t*(tone>0?56:210)));
 }
 static void Alpha(LinearGradientBrush brush,int index,int original,int percent){
  var stop=brush.GradientStops[index];var c=stop.Color;
  c.A=(byte)Math.Min(255,original*percent/100);stop.Color=c;
 }
 internal static void Tune(LumenSettings cfg,LinearGradientBrush edge,LinearGradientBrush surface){
  int[] a={219,82,25,52,178};
  for(int i=0;i<5;i++)Alpha(edge,i,a[i],cfg.GlassRim);
  Alpha(surface,0,38,cfg.GlassHighlight);Alpha(surface,1,9,cfg.GlassHighlight);
  Alpha(surface,2,7,cfg.GlassTile);Alpha(surface,3,24,cfg.GlassTile);
 }
 internal static void FollowLight(Border card,LinearGradientBrush basis,bool enabled){
  if(!enabled)return;
  var light=basis.Clone();light.GradientStops=basis.GradientStops;
  long last=0;
  card.MouseMove+=(s,e)=>{
   long now=Stopwatch.GetTimestamp();
   if(now-last<Stopwatch.Frequency/45||card.ActualWidth<1||card.ActualHeight<1)return;
   last=now;
   var p=e.GetPosition(card);
   double x=p.X/card.ActualWidth,y=p.Y/card.ActualHeight;
   light.StartPoint=new Point(x-.23,y-.17);
   light.EndPoint=new Point(x+.55,y+.65);
   if(card.Background==basis||card.Background==light)card.Background=light;
  };
  card.MouseLeave+=(s,e)=>{if(card.Background==light)card.Background=basis;};
 }
 internal static LinearGradientBrush NewEdge(){
  var b=new LinearGradientBrush{StartPoint=new Point(.04,0),EndPoint=new Point(.91,1)};
  string[] colors={"#DBFFFFFF","#5295DDFF","#19FFFFFF","#34CEAFFF","#B2D9FAFF"};
  double[] stops={0,.18,.52,.83,1};
  for(int i=0;i<5;i++)b.GradientStops.Add(new GradientStop(B(colors[i]).Color,stops[i]));return b;
 }
 internal static LinearGradientBrush NewSurface(){
  var b=new LinearGradientBrush{StartPoint=new Point(.13,0),EndPoint=new Point(.88,1)};
  var colors=new[]{"#26F1F8FF","#09EAF6FF","#07102436","#1877A1DB"};
  double[] pos={0,.28,.68,1};
  for(int i=0;i<4;i++)b.GradientStops.Add(new GradientStop(B(colors[i]).Color,pos[i]));return b;
 }
 ScrollViewer boardScroll;
 StackPanel boardStack=new StackPanel();
 Grid lanesGrid;
 Border[] laneHosts=new Border[3];
 Border standaloneArea;
 WrapPanel standaloneWrap=new WrapPanel{Orientation=Orientation.Horizontal};
 TextBlock standaloneHint;
 List<Border> standaloneCards=new List<Border>();
 Dictionary<string,Action<bool>> folds=new Dictionary<string,Action<bool>>();
 static void Glide(FrameworkElement el,DependencyProperty prop,double end,int ms){
  double start=(double)el.GetValue(prop);
  var anim=new System.Windows.Media.Animation.DoubleAnimation(start,end,TimeSpan.FromMilliseconds(ms)){
   EasingFunction=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut},
   FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop};
  el.SetValue(prop,end);el.BeginAnimation(prop,anim);
 }
 void Toggle(string name){
  if(!folds.ContainsKey(name))return;
  string old=active;active=old==name?null:name;
  if(old!=null)folds[old](false);
  if(active!=null)folds[active](true);
 }
 void Dismiss(){if(active!=null)Toggle(active);else query.Clear();query.Focus();}
 Border Card(string name){
  bool isRecent=IsRecent(name);
  var data=isRecent
   ?RecentApps().Select(r=>new Tile(RecentGroupKey,Label(r),r.Target,r.Icon)).ToList()
   :pins.Where(t=>t.Group==name).ToList();
  bool expanded=active==name;
  var stack=new StackPanel();
  int cols=spans[name],rows=Rows(name),width=cols==1?40:Pitch,step=Step,size=27;
  int cap=VisibleCapacity(name);
  bool canFold=data.Count>cap;
  var icons=new WrapPanel{Width=cols*width,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top};
  var hidden=new List<Border>();int index=0;
  foreach(var t in data){
   var content=new StackPanel();
   var image=Icon(t,size);image.Height=size;
   var holder=Box(image,"#01FFFFFF",9);holder.Height=step;content.Children.Add(holder);
   var tile=Box(content,"#01FFFFFF",9);tile.Width=width;Tip(tile,t.Name);
   Hover(tile);Drag(tile,t,isRecent);
   if(!isRecent)DropZone(tile,name,t);
   if(index++>=cap){hidden.Add(tile);tile.Opacity=expanded?1:0;tile.IsHitTestVisible=expanded;}
   icons.Children.Add(tile);
  }
  double normal=step*rows,full=step*Math.Max(rows,(data.Count+cols-1)/cols);
  var sleeve=Box(icons,"#00FFFFFF",0);sleeve.ClipToBounds=true;sleeve.Height=expanded?full:normal;stack.Children.Add(sleeve);
  var meta=Columns(0,canFold?20:1);meta.Height=28;var right=Row();right.HorizontalAlignment=HorizontalAlignment.Center;var arrow=Txt("\uE70D",10,muted);arrow.FontFamily=new FontFamily("Segoe Fluent Icons");arrow.Margin=new Thickness(0,0,1,0);
  var turn=new RotateTransform(expanded?180:0);arrow.RenderTransformOrigin=new Point(.5,.5);arrow.RenderTransform=turn;
  if(canFold)right.Children.Add(arrow);At(meta,right,1);stack.Children.Add(meta);
  var b=Box(stack,"#16FFFFFF",16);int pad=cols==1?0:cols==2?4:6;b.Padding=new Thickness(pad,8,pad,7);meta.Margin=new Thickness(11-pad,-2,18-pad,-2);b.BorderThickness=new Thickness(1);
  if(cols==1){
   meta.Margin=new Thickness(1,-2,1,-2);
   meta.ColumnDefinitions[1].Width=new GridLength(canFold?38:0);
   right.HorizontalAlignment=HorizontalAlignment.Left;
   right.Margin=new Thickness(5,0,0,0);
   Tip(b,titles[name]);
  }
  b.Background=surface;FollowLight(b,surface,settings.DynamicGlint);b.BorderBrush=expanded?(Brush)B(blue):Rim();b.Margin=new Thickness(5);b.VerticalAlignment=VerticalAlignment.Top;b.ContextMenu=BuildGroupMenu(name);DropZone(b,name);
  AttachHandles(name,meta,b,right);DateTime until=DateTime.MinValue;
  b.SizeChanged+=(s,e)=>{
   if(active!=name||DateTime.UtcNow>until||!b.IsLoaded||boardScroll==null)return;
   double top=b.TranslatePoint(new Point(),boardScroll).Y;
   double delta=Math.Min(top-5,top+b.ActualHeight+5-boardScroll.ViewportHeight);
   if(delta>0.5)boardScroll.ScrollToVerticalOffset(boardScroll.VerticalOffset+delta);
  };
  if(canFold)folds[name]=open=>{
   int ms=open?235:185;
   until=DateTime.UtcNow.AddMilliseconds(ms+50);
   var rotation=new System.Windows.Media.Animation.DoubleAnimation(turn.Angle,open?180:0,TimeSpan.FromMilliseconds(ms)){EasingFunction=new System.Windows.Media.Animation.CubicEase(),FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop};
   turn.Angle=open?180:0;turn.BeginAnimation(RotateTransform.AngleProperty,rotation);
   Glide(sleeve,HeightProperty,open?full:normal,ms);foreach(var t in hidden){t.IsHitTestVisible=open;Glide(t,OpacityProperty,open?1:0,ms);}
   b.BorderBrush=open?(Brush)B(blue):Rim();
  };
  if(canFold){right.Background=Brushes.Transparent;right.Width=20;right.Cursor=Cursors.Hand;right.MouseLeftButtonDown+=(s,e)=>{e.Handled=true;};right.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;Toggle(name);};}
  return b;
 }
 internal List<string>[] lanes={new List<string>{"常用","办公","工具","浏览器","影音"},new List<string>{"网络","聊天","系统","其他","图片"},new List<string>{"Game","创作","Art","Dev"}};
 Dictionary<string,int> spans=new Dictionary<string,int>(),heights=new Dictionary<string,int>();
 Dictionary<string,Border> cards=new Dictionary<string,Border>();
 internal Dictionary<string,string> titles=new Dictionary<string,string>();
 Dictionary<string,Action> titleEditors=new Dictionary<string,Action>();
 static bool IsPic(string key){return key!=null&&(key=="图片"||key.StartsWith("图片:",StringComparison.Ordinal));}
 string NewPic(string anchor,Tile pic){
  string id="图片:"+Guid.NewGuid().ToString("N");
  int lane=Array.FindIndex(lanes,l=>l.Contains(anchor));
  if(lane<0)lane=1;
  int pos=lanes[lane].IndexOf(anchor);lanes[lane].Insert(pos<0?lanes[lane].Count:pos+1,id);
  spans[id]=5;heights[id]=206;titles[id]=pic.Name;pic.Group=id;
  return id;
 }
 internal void LoadGroups(){
  spans.Clear();heights.Clear();titles.Clear();
  lanes=new List<string>[]{new List<string>{"常用","办公","工具","浏览器","影音"},new List<string>{"网络","聊天","系统","其他","图片"},new List<string>{"Game","创作","Art","Dev"}};
  foreach(var n in lanes.SelectMany(x=>x)){
   titles[n]=IsRecent(n)?"最近使用":n;spans[n]=new[]{"网络","聊天","系统","其他","浏览器","影音"}.Contains(n)?2:5;
   heights[n]=n=="图片"?206:IsRecent(n)||n=="Art"?1:2;
  }
  var groups=savedLayout==null?new List<XElement>():savedLayout.Elements("group").ToList();
  var names=groups.Select(g=>(string)g.Attribute("name")).ToList();
  if(groups.Count>0&&names.All(k=>!string.IsNullOrEmpty(k))&&names.Distinct().Count()==groups.Count){
   foreach(var l in lanes)l.Clear();
   spans.Clear();heights.Clear();titles.Clear();
   foreach(var g in groups){
    string n=(string)g.Attribute("name");
    if(IsStandalone(n))continue;
    string rawTitle=(string)g.Attribute("title")??n;
    titles[n]=(IsRecent(n)&&(rawTitle=="常用"||string.IsNullOrEmpty(rawTitle)))?"最近使用":rawTitle;
    lanes[Clamp((int?)g.Attribute("lane")??0,0,2)].Add(n);
    spans[n]=Clamp((int?)g.Attribute("cols")??((int?)g.Attribute("span")==1?2:5),1,5);
    int rows=Clamp((int?)g.Attribute("rows")??(int)Math.Round((((int?)g.Attribute("height")??117)-41)/38d),1,9);
    heights[n]=IsPic(n)?Clamp((int?)g.Attribute("pixels")??(rows==4||rows==5?206:Chrome+Step*rows),79,460):rows;
   }
   foreach(var p in pins){
    if(!IsStandalone(p.Group)&&!IsRecent(p.Group)&&!IsPic(p.Group)&&!spans.ContainsKey(p.Group)){
     p.Group=StandaloneGroupKey;
    }
   }
  }
  var seen=new HashSet<string>();string prev="图片";
  foreach(var p in pins.Where(x=>IsPic(x.Group))){
   if(!spans.ContainsKey(p.Group)||!seen.Add(p.Group))NewPic(prev,p);
   prev=p.Group;
  }
 }
 void AddPictures(string[] files,string anchor){
  var images=files.Where(f=>File.Exists(f)&&Picture(f)).ToList();if(images.Count==0)return;
  if(!spans.ContainsKey(anchor))anchor=lanes[1].LastOrDefault()??"";
  foreach(var f in images){
   var item=new Tile(anchor,Path.GetFileNameWithoutExtension(f),f);
   if(!IsPic(anchor)||pins.Any(t=>t.Group==anchor))anchor=NewPic(anchor,item);
   pins.Add(item);
  }
  if(Save())Notify("已添加 "+images.Count+" 个图片组件");
  string last=anchor;Dispatcher.BeginInvoke(new Action(()=>{if(cards.ContainsKey(last))cards[last].BringIntoView();}),DispatcherPriority.Loaded);
 }
 void RemovePicture(string id){
  if(!IsPic(id))return;
  pins.RemoveAll(p=>p.Group==id);
  foreach(var l in lanes)l.Remove(id);heights.Remove(id);spans.Remove(id);titles.Remove(id);Save();
 }
 int PictureSnap(string name,double target){
  var stops=new HashSet<int>{79,117,155,168,193,206,231,244,257,269,282,295,307,320,333,345,358,371,383,396,409,421,434,447,460,heights[name]};
  if(cards.ContainsKey(name)&&cards[name].IsLoaded){
   var y=cards[name].TranslatePoint(new Point(),stage).Y;
   foreach(var pair in cards){
    var other=pair.Value;if(pair.Key==name||!other.IsLoaded)continue;
    var origin=other.TranslatePoint(new Point(),stage);
    int diff=(int)Math.Round(origin.Y+other.ActualHeight-y);
    if(diff>=79&&diff<=460)stops.Add(diff);
   }
  }
  return stops.OrderBy(v=>Math.Abs(v-target)).First();
 }
 void Reframe(Tile p){
  ImageSource src;
  if(!cache.TryGetValue(p.Target+"|"+p.Icon+"pic",out src)||src==null)src=Icons.Load(p.Target,p.Icon,800);
  if(src==null){LiquidTheme.ShowGlassDialog(IsVisible?this:null,"无法读取图片","请检查原图路径是否仍然有效。","知道了",null,false,settings.Transparency);return;}
  double w=CardWidth(spans[p.Group])-2,h=heights[p.Group]-2;
  double k=Math.Min(510/w,344/h);
  var view=new FramedImage{Source=src,Stretch=Stretch.Fill,Width=w*k,Height=h*k,X=p.X,Y=p.Y,Zoom=p.Zoom,Cursor=Cursors.SizeAll};
  RenderOptions.SetBitmapScalingMode(view,BitmapScalingMode.HighQuality);
  var editor=new Window{Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=580,Height=532,Title="调整显示位置",ShowInTaskbar=false};
  var tint=new SolidColorBrush(Color.FromRgb(24,36,56)){Opacity=Math.Max(0.45,LiquidTheme.ClampTintOpacity(settings.Transparency))};
  var outer=new Border();
  LiquidTheme.SetupGlassWindow(editor,outer,tint);

  var panel=new StackPanel{Margin=new Thickness(24,18,24,18)};
  var headerRow=new Grid{Background=Brushes.Transparent};
  headerRow.MouseLeftButtonDown+=(s,e)=>{if(!e.Handled&&e.LeftButton==MouseButtonState.Pressed)editor.DragMove();};
  var headingStack=new StackPanel();
  headingStack.Children.Add(FixedTxt("调整显示位置",18,white,true));
  var tip=FixedTxt("拖动画面选择显示区域，滚轮或滑块缩放",12,muted);tip.Margin=new Thickness(0,4,0,0);headingStack.Children.Add(tip);
  headerRow.Children.Add(headingStack);

  var closeBtn=new Border{Width=32,Height=28,CornerRadius=new CornerRadius(7),Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Cursor=Cursors.Hand};
  var closeGlyph=new TextBlock{Text="\uE8BB",FontFamily=new FontFamily("Segoe Fluent Icons"),FontSize=12,Foreground=B(muted),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
  closeBtn.Child=closeGlyph;
  closeBtn.MouseEnter+=(s,e)=>{closeBtn.Background=B("#40FF6B6B");closeGlyph.Foreground=B(white);};
  closeBtn.MouseLeave+=(s,e)=>{closeBtn.Background=Brushes.Transparent;closeGlyph.Foreground=B(muted);};
  closeBtn.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;editor.DialogResult=false;};
  headerRow.Children.Add(closeBtn);
  panel.Children.Add(headerRow);

  var boardBorder=new Border{Height=346,Margin=new Thickness(0,14,0,4),CornerRadius=new CornerRadius(10),Background=B("#38091424"),BorderBrush=B("#2AFFFFFF"),BorderThickness=new Thickness(1),ClipToBounds=true};
  var outline=Box(view,"#00000000",2);outline.HorizontalAlignment=HorizontalAlignment.Center;outline.VerticalAlignment=VerticalAlignment.Center;outline.BorderThickness=new Thickness(1);outline.BorderBrush=B("#B09DE8FF");boardBorder.Child=outline;
  panel.Children.Add(boardBorder);

  var tools=Columns(48,0,58);tools.Height=44;At(tools,FixedTxt("缩放",12.5,muted),0);
  var zoom=new Slider{Style=LiquidTheme.GlassSliderStyle(),Minimum=1,Maximum=4,Value=p.Zoom,VerticalAlignment=VerticalAlignment.Center,IsMoveToPointEnabled=true,SmallChange=.05};
  var pct=FixedTxt(p.Zoom.ToString("P0"),12.5,blue,true);pct.HorizontalAlignment=HorizontalAlignment.Right;At(tools,zoom,1);At(tools,pct,2);panel.Children.Add(tools);
  zoom.ValueChanged+=(s,e)=>{view.Zoom=zoom.Value;view.InvalidateVisual();pct.Text=zoom.Value.ToString("P0");};
  view.MouseWheel+=(s,e)=>{zoom.Value=Math.Max(1,Math.Min(4,zoom.Value+e.Delta/1200d));e.Handled=true;};
  Point start=new Point();double x=0,y=0;
  view.MouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(view);x=view.X;y=view.Y;view.CaptureMouse();e.Handled=true;};
  view.MouseMove+=(s,e)=>{if(!view.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
   var d=e.GetPosition(view)-start;var r=view.Bounds(view.ActualWidth,view.ActualHeight);
   if(r.Width>view.ActualWidth+.01)view.X=Math.Min(1,Math.Max(0,x-d.X/(r.Width-view.ActualWidth)));
   if(r.Height>view.ActualHeight+.01)view.Y=Math.Min(1,Math.Max(0,y-d.Y/(r.Height-view.ActualHeight)));view.InvalidateVisual();};
  view.MouseLeftButtonUp+=(s,e)=>view.ReleaseMouseCapture();

  var actions=new Grid{Margin=new Thickness(0,6,0,0)};
  var reset=LiquidTheme.MakeGlassButton("恢复居中",delegate{zoom.Value=1;view.X=view.Y=.5;view.InvalidateVisual();},false,false);
  reset.HorizontalAlignment=HorizontalAlignment.Left;actions.Children.Add(reset);
  var rightBtns=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
  var cancel=LiquidTheme.MakeGlassButton("取消",delegate{editor.DialogResult=false;},false,false);
  var confirm=LiquidTheme.MakeGlassButton("保存位置",delegate{editor.DialogResult=true;},true,false);
  confirm.Margin=new Thickness(10,0,0,0);
  rightBtns.Children.Add(cancel);rightBtns.Children.Add(confirm);actions.Children.Add(rightBtns);
  panel.Children.Add(actions);

  outer.Child=panel;
  editor.Content=outer;
  editor.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)editor.DialogResult=false;else if(e.Key==Key.Enter)editor.DialogResult=true;};
  holdOpenCount++;
  try{if(editor.ShowDialog()==true){p.X=view.X;p.Y=view.Y;p.Zoom=view.Zoom;p.Wide=false;Save();}}
  finally{if(holdOpenCount>0)holdOpenCount--;}
 }
 void PicMenu(Border b,string name,Tile p){
  var menu=GlassMenu();b.ContextMenu=menu;
  Action<string,Action> add=(label,fn)=>MenuAction(menu,label,fn);
  add("添加图片组件…",()=>ChooseAt(name));
  if(p!=null){
   add("调整显示位置…",()=>Reframe(p));
   add("替换这张图片…",()=>{
    holdOpenCount++;
    try{
     var d=new Microsoft.Win32.OpenFileDialog{Filter=PictureFilter};
     if(d.ShowDialog(this)==true){p.X=p.Y=.5;p.Zoom=1;p.Target=d.FileName;p.Name=Path.GetFileNameWithoutExtension(p.Target);p.Icon="";titles[name]=p.Name;Save();}
    }finally{if(holdOpenCount>0)holdOpenCount--;}
   });
   add(p.Wide?"裁剪填满":"完整显示",()=>{p.Wide=!p.Wide;Save();});
   add("打开原图",()=>Run(p));
  }
  add("移除组件（保留原图）",()=>RemovePicture(name));
 }
 const string PictureFilter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tiff;*.tif";
 void ChooseAt(string anchor){
  holdOpenCount++;
  try{
   var d=new Microsoft.Win32.OpenFileDialog{Multiselect=true,Filter=PictureFilter};
   if(d.ShowDialog(this)==true)AddPictures(d.FileNames,anchor);
  }finally{if(holdOpenCount>0)holdOpenCount--;}
 }
 void Choose(){ChooseAt(lanes.SelectMany(l=>l).LastOrDefault(IsPic)??"");}
 internal void MoveGroup(string name,int column,int index){
  foreach(var l in lanes)l.Remove(name);
  var target=lanes[Clamp(column,0,2)];target.Insert(Math.Max(0,Math.Min(index,target.Count)),name);Save();
 }
 int FindGroupLane(string name){return Array.FindIndex(lanes,l=>l.Contains(name));}
 int ShortestLane(){
  int best=0;double bestH=double.MaxValue;
  for(int i=0;i<3;i++){
   double sum=0;
   foreach(var k in lanes[i]){
    if(IsPic(k))sum+=heights.ContainsKey(k)?heights[k]:206;
    else sum+=Chrome+Step*Rows(k);
   }
   if(sum<bestH){bestH=sum;best=i;}
  }
  return best;
 }
 string NextDefaultGroupTitle(){
  var existing=new HashSet<string>(titles.Values,StringComparer.OrdinalIgnoreCase);
  if(!existing.Contains("新分组"))return "新分组";
  for(int i=2;;i++){
   string candidate="新分组 "+i;
   if(!existing.Contains(candidate))return candidate;
  }
 }
 internal string CreateGroup(string title,int lane,int cols,string afterGroup){
  string t=(title??"").Trim();
  if(t.Length==0)t=NextDefaultGroupTitle();
  string id;
  do{id="grp:"+Guid.NewGuid().ToString("N").Substring(0,8);}while(spans.ContainsKey(id));
  int targetLane=(lane>=0&&lane<=2)?lane:ShortestLane();
  int pos=-1;
  if(!string.IsNullOrEmpty(afterGroup))pos=lanes[targetLane].IndexOf(afterGroup);
  if(pos>=0)lanes[targetLane].Insert(pos+1,id);
  else lanes[targetLane].Add(id);
  spans[id]=Clamp(cols,1,5);
  heights[id]=1;
  titles[id]=t;
  return Save()?id:null;
 }
 internal bool DeleteGroup(string name,bool movePinsToStandalone){
  if(string.IsNullOrEmpty(name)||IsRecent(name)||IsPic(name)||!spans.ContainsKey(name))return false;
  if(movePinsToStandalone){
   foreach(var p in pins){if(p.Group==name)p.Group=StandaloneGroupKey;}
  }else{
   pins.RemoveAll(p=>p.Group==name);
  }
  if(active==name)active=null;
  foreach(var l in lanes)l.Remove(name);
  spans.Remove(name);
  heights.Remove(name);
  titles.Remove(name);
  folds.Remove(name);
  cards.Remove(name);
  titleEditors.Remove(name);
  return Save();
 }
 void StartGroupRename(string name){
  Action fn;
  if(name!=null&&titleEditors.TryGetValue(name,out fn)&&fn!=null)fn();
 }
 void CreateGroupInteractive(int lane,string afterGroup){
  string id=CreateGroup(NextDefaultGroupTitle(),lane,5,afterGroup);
  if(id==null)return;
  Notify("已创建分组 "+titles[id]);
  Dispatcher.BeginInvoke(new Action(delegate{
   if(cards.ContainsKey(id))cards[id].BringIntoView();
   StartGroupRename(id);
  }),DispatcherPriority.Loaded);
 }
 void DeleteGroupInteractive(string name){
  if(string.IsNullOrEmpty(name)||IsRecent(name)||IsPic(name)||!spans.ContainsKey(name))return;
  int count=pins.Count(p=>p.Group==name);
  string oldTitle=titles.ContainsKey(name)?titles[name]:name;
  if(count>0){
   holdOpenCount++;
   bool ok=false;
   try{
    ok=LiquidTheme.ShowGlassDialog(this,"删除分组「"+oldTitle+"」？",
     "该分组内包含 "+count+" 个快捷方式。\n删除分组后，这些应用将移至下方独立区域，不会丢失。",
     "删除分组","取消",true,settings.Transparency);
   }finally{if(holdOpenCount>0)holdOpenCount--;}
   if(!ok)return;
  }
  if(!DeleteGroup(name,true))return;
  Notify(count>0?("已删除分组 "+oldTitle+"，应用已移至下方独立区域"):("已删除分组 "+oldTitle));
 }
 internal ContextMenu BuildGroupMenu(string name){
  var m=GlassMenu();
  if(!IsRecent(name))Entry(m,"重命名分组","\uE8AC",delegate{StartGroupRename(name);});
  Entry(m,"新建分组","\uE710",delegate{CreateGroupInteractive(FindGroupLane(name),name);});
  if(!IsRecent(name)){
   AddSeparator(m);
   Entry(m,"删除分组","\uE74D",delegate{DeleteGroupInteractive(name);},true);
  }
  return m;
 }
 internal ContextMenu BuildBoardMenu(int lane){
  var m=GlassMenu();
  Entry(m,"新建分组","\uE710",delegate{CreateGroupInteractive(lane,null);});
  Entry(m,"添加图片组件…","\uE91B",Choose);
  return m;
 }
 const int Pitch=42,Step=38,Chrome=41;
 static int Clamp(int n,int min,int max){return Math.Min(max,Math.Max(min,n));}
 static double CardWidth(int cols){return 52*cols-10;}
 int Rows(string name){return heights[name];}
 internal int VisibleCapacity(string name){
  if(IsPic(name)||!spans.ContainsKey(name))return 0;
  return spans[name]*Rows(name);
 }
 internal static int NearestColumn(double[] widths,double target){
  int best=0;
  for(int i=1;i<widths.Length;i++){
   if(Math.Abs(widths[i]-target)<Math.Abs(widths[best]-target))best=i;
  }
  return best+1;
 }
 void Snap(string name,Vector d,double[] widths,out int c,out int r){
  c=NearestColumn(widths,widths[spans[name]-1]+d.X);
  if(IsPic(name)){r=PictureSnap(name,heights[name]+d.Y);return;}

  r=Clamp(Rows(name)+(int)Math.Round(d.Y/Step,MidpointRounding.AwayFromZero),1,9);
 }
 internal void ResizeGroup(string name,int width,int height){
  if(active==name)active=null;
  spans[name]=Clamp(width,1,5);
  heights[name]=IsPic(name)?PictureSnap(name,height):Clamp(height,1,9);
  Save();
 }
 readonly Canvas guideLayer=new Canvas{IsHitTestVisible=false,ClipToBounds=true};
 Border guide;
 void ClearGuide(){if(guide!=null){guideLayer.Children.Remove(guide);guide=null;}}
 void Guide(double x,double y,double w,double h,string msg){
  if(guide==null){guide=Box(Txt("",12,white,true),"#395BCFFF",14);guide.IsHitTestVisible=false;guide.HorizontalAlignment=HorizontalAlignment.Left;guide.VerticalAlignment=VerticalAlignment.Top;guide.BorderBrush=B("#96BFE9FF");guide.BorderThickness=new Thickness(1);guideLayer.Children.Add(guide);}
  guide.Background=msg.Length==0?B(blue):B("#52304C6E");Canvas.SetLeft(guide,x);Canvas.SetTop(guide,y);guide.Width=w;guide.Height=h;((TextBlock)guide.Child).Text=msg;((TextBlock)guide.Child).HorizontalAlignment=HorizontalAlignment.Center;
 }
 TextBox editing;bool cancelTitle;
 void AttachHandles(string name,Grid meta,Border b,FrameworkElement arrowHost=null){
  Point start=new Point();
  Action<FrameworkElement,Action> attachGroupDrag=(el,onClickOnly)=>{
   bool down=false;
   el.MouseLeftButtonDown+=(s,e)=>{if(e.Handled||editing!=null)return;start=e.GetPosition(stage);down=true;el.CaptureMouse();e.Handled=true;};
   el.LostMouseCapture+=(s,e)=>down=false;
   el.MouseLeftButtonUp+=(s,e)=>{if(!down)return;down=false;el.ReleaseMouseCapture();e.Handled=true;if(onClickOnly!=null)onClickOnly();};
   el.MouseMove+=(s,e)=>{if(!down||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(stage)-start).Length<6)return;
    down=false;el.ReleaseMouseCapture();b.Opacity=.45;holdOpenCount++;
    try{DragDrop.DoDragDrop(b,new DataObject("LumenGroup",name),DragDropEffects.Move);}
    finally{if(holdOpenCount>0)holdOpenCount--;b.Opacity=1;ClearGuide();}};
  };
  if(meta!=null){
   meta.Background=Brushes.Transparent;
   meta.Cursor=Cursors.SizeAll;
   bool isRecent=IsRecent(name);
   var titleText=Txt(titles[name],settings.GroupTitleFontSize,white,true);
   if(spans[name]==1&&meta.ColumnDefinitions[1].Width.Value>0)titleText.Visibility=Visibility.Collapsed;
   titleText.SetResourceReference(TextBlock.FontSizeProperty,GroupTitleSizeKey);
   var handle=Box(titleText,"#01FFFFFF",4);handle.Cursor=isRecent?Cursors.SizeAll:Cursors.IBeam;handle.HorizontalAlignment=HorizontalAlignment.Left;handle.VerticalAlignment=VerticalAlignment.Center;At(meta,handle,0);
   Action edit=()=>{
    if(isRecent||editing!=null)return;
    var input=new TextBox{Text=titles[name],MaxLength=30,FontWeight=FontWeights.SemiBold,Foreground=GlassInk.For(white),CaretBrush=GlassInk.For(white),SelectionBrush=B("#FF4CB7F3"),Background=B("#38162842"),BorderBrush=B(blue),BorderThickness=new Thickness(0,0,0,1),VerticalContentAlignment=VerticalAlignment.Center};
    input.SetResourceReference(Control.FontSizeProperty,GroupTitleSizeKey);
    var arrowColumn=meta.ColumnDefinitions[1];
    var previousWidth=arrowColumn.Width;
    if(spans[name]==1){
     arrowColumn.Width=new GridLength(0);
     arrowHost.Visibility=Visibility.Collapsed;
    }
    TextMenu(input);editing=input;cancelTitle=false;handle.HorizontalAlignment=HorizontalAlignment.Stretch;handle.VerticalAlignment=VerticalAlignment.Stretch;handle.Child=input;
    input.LostKeyboardFocus+=(s,e)=>{
     if(editing!=input)return;editing=null;handle.Child=titleText;
     var v=input.Text.Trim();if(!cancelTitle&&v.Length>0&&v!=titles[name]){string old=titles[name];titles[name]=v;if(Persist())titleText.Text=v;else titles[name]=old;}
     arrowColumn.Width=previousWidth;
     arrowHost.Visibility=Visibility.Visible;
     if(spans[name]==1)Tip(b,titles[name]);
     handle.HorizontalAlignment=HorizontalAlignment.Left;handle.VerticalAlignment=VerticalAlignment.Center;
    };
    input.Focus();input.SelectAll();
   };
   if(!isRecent)titleEditors[name]=edit;
   attachGroupDrag(handle,isRecent?(Action)null:edit);
   attachGroupDrag(meta,null);
   attachGroupDrag(b,null);
  }
  var corner=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 4 17 Q 15 16 17 4"),Stroke=B(blue),StrokeThickness=2,Opacity=0,IsHitTestVisible=false};
  var grip=Box(corner,"#01FFFFFF",5);grip.Width=grip.Height=20;
  if(spans[name]==1){grip.Width=grip.Height=14;corner.Stretch=Stretch.Uniform;}grip.Cursor=Cursors.SizeNWSE;grip.HorizontalAlignment=HorizontalAlignment.Right;grip.VerticalAlignment=VerticalAlignment.Bottom;
  grip.Margin=new Thickness(0,0,-b.Padding.Right,-b.Padding.Bottom);
  var wrap=new Grid();var original=b.Child;b.Child=null;wrap.Children.Add(original);wrap.Children.Add(grip);b.Child=wrap;
  grip.MouseEnter+=(s,e)=>corner.Opacity=1;grip.MouseLeave+=(s,e)=>corner.Opacity=0;
  int span=0,h=0;bool resizing=false;
  var widths=new double[5];
  grip.MouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(stage);resizing=true;span=spans[name];h=Rows(name);
   for(int i=0;i<widths.Length;i++)widths[i]=ResizePreview(name,i+1,h).Width;
   grip.CaptureMouse();e.Handled=true;};
  grip.LostMouseCapture+=(s,e)=>{resizing=false;ClearGuide();};
  grip.MouseMove+=(s,e)=>{if(!resizing)return;
   Snap(name,e.GetPosition(stage)-start,widths,out span,out h);
   var rect=ResizePreview(name,span,h);
   string label=span==1?"1×"+h:span+" 列 × "+h+" 行";
   if(IsPic(name))label=span==1?h.ToString():span+" 列 · 高 "+h;
   Guide(rect.X,rect.Y,rect.Width,rect.Height,label);
  };
  grip.MouseLeftButtonUp+=(s,e)=>{if(!resizing)return;grip.ReleaseMouseCapture();e.Handled=true;if(span!=spans[name]||h!=Rows(name))ResizeGroup(name,span,h);};
 }
 void HookLane(int lane){
  var host=laneHosts[lane];host.AllowDrop=true;host.Background=Brushes.Transparent;
  Func<DragEventArgs,int> hit=e=>{
   int index=0;double y=6;
   foreach(string n in lanes[lane]){
    var b=cards[n];var pos=e.GetPosition(b);var origin=b.TranslatePoint(new Point(),stage);
    bool half=spans[n]<5;
    if(pos.Y<=b.ActualHeight+4){
     bool after=half?pos.X>b.ActualWidth/2:pos.Y>b.ActualHeight/2;
     if(half&&pos.X>b.ActualWidth+5&&index+1<lanes[lane].Count&&Math.Abs(cards[lanes[lane][index+1]].TranslatePoint(new Point(),stage).Y-origin.Y)<2){index++;continue;}
     if(half)Guide(origin.X+(after?b.ActualWidth+2:-5),origin.Y,3,b.ActualHeight,"");
     else Guide(origin.X,origin.Y+(after?b.ActualHeight+2:-5),b.ActualWidth,3,"");
     return index+(after?1:0);
    }
    y=Math.Max(y,origin.Y+b.ActualHeight+2);index++;
   }
   var loc=host.TranslatePoint(new Point(),stage);
   double maxY=boardScroll!=null?(boardScroll.TranslatePoint(new Point(),stage).Y+boardScroll.ViewportHeight-4):loc.Y+host.ActualHeight-4;
   Guide(loc.X+5,Math.Max(loc.Y+2,Math.Min(y,maxY)),host.ActualWidth-10,3,"");return index;
  };
  host.PreviewDragOver+=(s,e)=>{
   if(boardScroll!=null){
    var p=e.GetPosition(boardScroll);
    if(p.Y<24)boardScroll.ScrollToVerticalOffset(boardScroll.VerticalOffset-8);
    else if(p.Y>boardScroll.ViewportHeight-24)boardScroll.ScrollToVerticalOffset(boardScroll.VerticalOffset+8);
   }
   if(!e.Data.GetDataPresent("LumenGroup"))return;hit(e);e.Handled=true;e.Effects=DragDropEffects.Move;
  };
  host.PreviewDrop+=(s,e)=>{if(!e.Data.GetDataPresent("LumenGroup"))return;
   string n=e.Data.GetData("LumenGroup") as string;e.Handled=true;if(n==null||!spans.ContainsKey(n))return;
   int i=hit(e),old=lanes[lane].IndexOf(n);if(old>=0&&old<i)i--;ClearGuide();MoveGroup(n,lane,i);
  };
  host.DragLeave+=(s,e)=>{
   var p=e.GetPosition(host);
   if(p.X<0||p.Y<0||p.X>host.ActualWidth||p.Y>host.ActualHeight)ClearGuide();
  };
  host.DragOver+=(s,e)=>{
   if(e.Handled||e.Data.GetDataPresent("LumenGroup"))return;
   if(e.Data.GetDataPresent("LumenTile")||e.Data.GetDataPresent(DataFormats.FileDrop)){
    e.Effects=DragDropEffects.Copy;e.Handled=true;
   }
  };
  host.Drop+=(s,e)=>{
   if(e.Handled||e.Data.GetDataPresent("LumenGroup"))return;
   if(e.Data.GetDataPresent("LumenTile")){e.Handled=true;Add((Tile)e.Data.GetData("LumenTile"),StandaloneGroupKey,null);return;}
   if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Handled=true;Import((string[])e.Data.GetData(DataFormats.FileDrop),StandaloneGroupKey,null);}
  };
 }
 void DrawStandalone(){
  standaloneWrap.Children.Clear();
  standaloneCards.Clear();
  var items=pins.Where(p=>IsStandalone(p.Group)).ToList();
  foreach(var t in items){
   var stack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
   var ico=Icon(t,28);ico.Height=28;ico.HorizontalAlignment=HorizontalAlignment.Center;
   stack.Children.Add(ico);
   var nm=Txt(Label(t),11,white);nm.HorizontalAlignment=HorizontalAlignment.Center;nm.Margin=new Thickness(2,6,2,0);nm.TextAlignment=TextAlignment.Center;nm.MaxWidth=66;
   stack.Children.Add(nm);
   var card=Box(stack,"#16FFFFFF",13);
   card.Width=76;card.Height=72;card.Margin=new Thickness(5);card.Padding=new Thickness(4,8,4,6);
   card.Background=surface;card.BorderBrush=Rim();card.BorderThickness=new Thickness(1);
   Tip(card,Label(t));
   card.Cursor=Cursors.Hand;if(settings.DynamicGlint)FollowLight(card,surface,true);else Hover(card,"#32FFFFFF");
   Drag(card,t,false);
   DropZone(card,StandaloneGroupKey,t);
   standaloneWrap.Children.Add(card);
   standaloneCards.Add(card);
  }
  if(standaloneHint!=null)standaloneHint.Visibility=Visibility.Collapsed;
 }
 IEnumerable<List<string>> CardRows(int lane,string resizing,int cols){
  var row=new List<string>();
  int used=0;
  foreach(var n in lanes[lane]){
   int width=n==resizing?cols:spans[n];
   if(used+width>5){
    yield return row;
    row=new List<string>();
    used=0;
   }
   row.Add(n);
   used+=width;
  }
  if(row.Count>0)yield return row;
 }
 double RowWidth(List<string> row,string name,string resizing,int cols){
  int width=name==resizing?cols:spans[name];
  // Keep the familiar half-width pair when both cards have two columns.
  if(width==2&&!IsPic(name)&&row.Count<=2&&row.All(n=>(n==resizing?cols:spans[n])<=2))return 120;
  return CardWidth(width);
 }
 internal Rect ResizePreview(string name,int cols,int height){
  int lane=Array.FindIndex(lanes,l=>l.Contains(name));
  var origin=columns[lane].TranslatePoint(new Point(5,5),stage);
  double y=origin.Y;
  foreach(var row in CardRows(lane,name,cols)){
   double x=origin.X;
   foreach(var n in row){
    double width=RowWidth(row,n,name,cols);
    if(n==name)return new Rect(x,y,width,IsPic(name)?height:Chrome+Step*height);
    x+=width+10;
   }
   y+=row.Max(n=>cards[n].ActualHeight)+10;
  }
  throw new InvalidOperationException("Missing group in resize layout");
 }
 void Draw(){
  ResetStaggerItems(true);
  if(active!=null){
   int count=IsRecent(active)?RecentApps().Count:pins.Count(t=>t.Group==active);
   if(count<=VisibleCapacity(active))active=null;
  }
  folds.Clear();cards.Clear();titleEditors.Clear();foreach(var col in columns)col.Children.Clear();
  foreach(int i in Enumerable.Range(0,3)){
   foreach(var names in CardRows(i,null,0)){
    var row=Row();
    columns[i].Children.Add(row);
    foreach(var n in names){
     var b=IsPic(n)?PictureCard(n):Card(n);
     cards[n]=b;
     b.Width=RowWidth(names,n,null,0);
     b.VerticalAlignment=VerticalAlignment.Top;
     row.Children.Add(b);
    }
   }
  }
  DrawStandalone();
 }
 readonly GradientStopCollection photoLight=new GradientStopCollection{
  new GradientStop(Color.FromArgb(0,182,227,255),0),
  new GradientStop(Color.FromArgb(16,200,236,255),.28),
  new GradientStop(Color.FromArgb(48,251,254,255),.47),
  new GradientStop(Color.FromArgb(12,255,255,255),.53),
  new GradientStop(Color.FromArgb(0,255,249,239),.61),
  new GradientStop(Color.FromArgb(17,255,240,226),.7),
  new GradientStop(Color.FromArgb(0,255,250,244),1)
 };
 readonly GradientStopCollection photoEdge=new GradientStopCollection{
  new GradientStop(Colors.White,0),new GradientStop(Color.FromArgb(0,175,227,255),1)
 };
 internal static void PlaceSheen(Border layer,Point pos,double w,double h){
  var band=(LinearGradientBrush)layer.Background;
  var edge=(RadialGradientBrush)layer.BorderBrush;
  double dx=pos.X-w*.5,dy=pos.Y-h*.5;
  double slope=.36+.18*dy/h;
  double x=w*.5+.76*dx,y=h*.5+.55*dy;
  double size=Math.Min(155,Math.Max(42,.34*w+.12*h));
  band.StartPoint=new Point(x-size,y-size*slope);
  band.EndPoint=new Point(x+size,y+size*slope);
  edge.Center=edge.GradientOrigin=pos;
  edge.RadiusX=edge.RadiusY=size*1.35;
 }
 internal void AttachPhotoLight(Grid content){
  if(!settings.DynamicGlint)return;
  var band=new LinearGradientBrush{GradientStops=photoLight,MappingMode=BrushMappingMode.Absolute};
  var edge=new RadialGradientBrush{GradientStops=photoEdge,MappingMode=BrushMappingMode.Absolute};
  var layer=new Border{Background=band,BorderBrush=edge,BorderThickness=new Thickness(1.4),CornerRadius=new CornerRadius(15),IsHitTestVisible=false,Opacity=0};
  content.Children.Add(layer);
  long last=0;
  Action<double,int> fade=(target,ms)=>{
   double current=layer.Opacity;
   layer.Opacity=target;
   if(ms==0||current==target){layer.BeginAnimation(OpacityProperty,null);return;}
   var anim=new System.Windows.Media.Animation.DoubleAnimation(current,target,TimeSpan.FromMilliseconds(ms)){FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop};
   layer.BeginAnimation(OpacityProperty,anim);
  };
  content.MouseMove+=(s,e)=>{
   if(e.LeftButton==MouseButtonState.Pressed||e.RightButton==MouseButtonState.Pressed||content.ActualWidth<1||content.ActualHeight<1)return;
   long now=Stopwatch.GetTimestamp();
   if(now-last<Stopwatch.Frequency/45)return;
   PlaceSheen(layer,e.GetPosition(content),content.ActualWidth,content.ActualHeight);
   if(last==0)fade(1,95);
   last=now;
  };
  content.MouseLeave+=(s,e)=>{last=0;fade(0,145);};
  content.PreviewMouseDown+=(s,e)=>{last=0;fade(0,0);};
  content.IsVisibleChanged+=(s,e)=>{if(!content.IsVisible){last=0;fade(0,0);}};
 }
 Border PictureCard(string name){
  var picture=pins.FirstOrDefault(t=>t.Group==name);
  var area=new Grid();var drop=Box(area,"#12132744",16);drop.Height=heights[name];drop.Margin=new Thickness(5);drop.BorderThickness=new Thickness(1);drop.BorderBrush=Grad("#83FFFFFF","#23FFFFFF",65);
  DropZone(drop,name);PicMenu(drop,name,picture);
  if(picture==null){
   var bg=new LinearGradientBrush();bg.StartPoint=new Point(0,0);bg.EndPoint=new Point(.85,1);
   bg.GradientStops.Add(new GradientStop(B("#B5375683").Color,0));bg.GradientStops.Add(new GradientStop(B("#AC8494CF").Color,.49));bg.GradientStops.Add(new GradientStop(B("#BCEEB3A5").Color,.89));drop.Background=bg;
   var art=new Canvas{Width=236,Height=212,ClipToBounds=true};art.Clip=new RectangleGeometry(new Rect(0,0,236,212),15,15);
   var sun=new System.Windows.Shapes.Ellipse{Width=38,Height=38,Fill=B("#DDFFF2D8")};Canvas.SetLeft(sun,156);Canvas.SetTop(sun,56);art.Children.Add(sun);
   Action<string,string> ridge=(p,c)=>art.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(p),Fill=B(c)});
   ridge("M0 125 L47 74 65 92 91 66 144 121 191 99 236 119 236 214 0 214Z","#93606FA6");
   ridge("M0 119 L47 74 38 98 49 91 65 105 91 66 119 96 99 87 89 96 78 97 55 118Z","#78E0EBFF");
   ridge("M0 104 L55 123 80 114 145 147 202 118 236 101 236 214 0 214Z","#BF394F79");
   ridge("M0 154 Q52 130 129 153 T236 132 L236 214 0 214Z","#D51B3353");
   area.Children.Add(new Viewbox{Child=art,Stretch=Stretch.Fill});
   var words=new StackPanel{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(16,0,10,14)};
   words.Children.Add(FixedTxt("＋  添加图片磁贴",14,white,true));words.Children.Add(FixedTxt("拖入图片，或点击选择",11,muted));area.Children.Add(words);
   drop.Cursor=Cursors.Hand;drop.MouseLeftButtonUp+=(s,e)=>ChooseAt(name);
  }else{
   var content=(Grid)Icon(picture,160,true);
   var im=(Image)content.Children[0];im.Width=CardWidth(spans[name])-2;im.Height=drop.Height-2;
   content.Clip=new RectangleGeometry(new Rect(0,0,CardWidth(spans[name])-2,drop.Height-2),15,15);
   AttachPhotoLight(content);area.Children.Add(content);
  }
  AttachHandles(name,null,drop);
  if(picture!=null){
   Point start=new Point();bool down=false;area.Cursor=Cursors.Arrow;
   area.MouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(stage);down=true;area.CaptureMouse();e.Handled=true;};
   area.MouseMove+=(s,e)=>{if(!down||e.LeftButton!=MouseButtonState.Pressed||(e.GetPosition(stage)-start).Length<6)return;down=false;area.ReleaseMouseCapture();drop.Opacity=.45;holdOpenCount++;
    try{DragDrop.DoDragDrop(area,new DataObject("LumenGroup",name),DragDropEffects.Move);}finally{if(holdOpenCount>0)holdOpenCount--;drop.Opacity=1;ClearGuide();}};
   area.LostMouseCapture+=(s,e)=>down=false;
   area.MouseLeftButtonUp+=(s,e)=>{if(!down)return;down=false;area.ReleaseMouseCapture();e.Handled=true;};
  }
  return drop;
 }

 bool ConfirmPowerAction(string actionName){
  holdOpenCount++;
  try{return LiquidTheme.ShowGlassDialog(IsVisible?this:null,"确认"+actionName+"？","请确保当前工作已保存。","确认"+actionName,"取消",true,settings.Transparency);}
  finally{if(holdOpenCount>0)holdOpenCount--;}
 }

 void RunPowerAction(string label,bool needsConfirm,Action action){
  if(needsConfirm&&settings.PowerMode=="Confirm"){
   if(!ConfirmPowerAction(label))return;
  }
  HideStartWindow();
  action();
 }

 internal ContextMenu BuildAccountMenu(){
  var m=GlassMenu();
  Entry(m,"更改账户设置","\uE77B",delegate{HideStartWindow();LumenPower.OpenUri("ms-settings:yourinfo");});
  Entry(m,"管理 Microsoft 账户","\uE774",delegate{HideStartWindow();LumenPower.OpenUri("https://account.microsoft.com/");});
  Entry(m,"登录选项","\uE8D7",delegate{HideStartWindow();LumenPower.OpenUri("ms-settings:signinoptions");});
  AddSeparator(m);
  Entry(m,"锁定","\uE72E",delegate{RunPowerAction("锁定",false,LumenPower.Lock);});
  Entry(m,"注销","\uF3B1",delegate{RunPowerAction("注销",true,LumenPower.SignOut);});
  return m;
 }

 internal ContextMenu BuildPowerMenu(){
  var m=GlassMenu();
  bool hasSoft=false;
  if(settings.ShowSleep){Entry(m,"睡眠","\uE708",delegate{RunPowerAction("睡眠",false,LumenPower.Sleep);});hasSoft=true;}
  if(settings.ShowHibernate){Entry(m,"休眠","\uE823",delegate{RunPowerAction("休眠",false,LumenPower.Hibernate);});hasSoft=true;}
  if(settings.ShowLock){Entry(m,"锁定","\uE72E",delegate{RunPowerAction("锁定",false,LumenPower.Lock);});hasSoft=true;}
  if(settings.ShowSignOut){Entry(m,"注销","\uF3B1",delegate{RunPowerAction("注销",true,LumenPower.SignOut);});hasSoft=true;}
  if(hasSoft)AddSeparator(m);
  Entry(m,"关机","\uE7E8",delegate{RunPowerAction("关机",true,LumenPower.ShutDown);},true);
  Entry(m,"重启","\uE777",delegate{RunPowerAction("重启",true,LumenPower.Restart);});
  AddSeparator(m);
  Entry(m,"电源和电池设置","\uE713",delegate{HideStartWindow();LumenPower.OpenUri("ms-settings:powersleep");});
  return m;
 }

 void PopupFooterMenu(FrameworkElement target,ContextMenu m){
  m.PlacementTarget=target;
  m.Placement=PlacementMode.Top;
  m.VerticalOffset=-6;
  m.IsOpen=true;
 }

 Grid SessionBar(){
  var foot=Columns(230,0,42,42);
  foot.Margin=new Thickness(4,4,4,0);

  // Account button
  var profile=Columns(38,0);
  var avatar=LumenAccount.Avatar();
  var displayName=LumenAccount.DisplayName();
  accountAvatarCircle=new System.Windows.Shapes.Ellipse{Height=30,Width=30,Stroke=B("#99D8E7FF"),StrokeThickness=1};
  accountAvatarCircle.Fill=avatar!=null?(Brush)new ImageBrush(avatar){Stretch=Stretch.UniformToFill}:B("#484FB6ED");
  At(profile,accountAvatarCircle,0);
  if(avatar==null){
   accountInitialText=Txt(displayName.Length>0?displayName.Substring(0,1):"U",13,white,true);
   accountInitialText.HorizontalAlignment=HorizontalAlignment.Center;
   At(profile,accountInitialText,0);
  }
  accountNameText=Txt(displayName,13,white,true);
  accountNameText.Margin=new Thickness(6,0,6,0);
  At(profile,accountNameText,1);
  var userBtn=Box(profile,"#01FFFFFF",10);
  userButton=userBtn;
  userBtn.Padding=new Thickness(6,3,6,3);
  Hover(userBtn);
  userBtn.MouseLeftButtonUp+=(s,e)=>{e.Handled=true;PopupFooterMenu(userBtn,BuildAccountMenu());};
  At(foot,userBtn,0);

  // Center notice / optional hint text (empty by default)
  notice=Txt("",12,muted);
  notice.HorizontalAlignment=HorizontalAlignment.Center;
  notice.Margin=new Thickness(10,0,10,0);
  At(foot,notice,1);

  // Windows Settings gear button (left-click opens ms-settings:, right-click offers START 属性)
  var gear=Btn("\uE713",delegate{
   HideStartWindow(true);
   LumenPower.OpenUri("ms-settings:");
  },true);
  gearButton=gear;
  gear.Margin=new Thickness(2,3,2,3);
  gear.HorizontalAlignment=HorizontalAlignment.Center;
  gear.VerticalAlignment=VerticalAlignment.Center;
  Tip(gear,"设置",650);
  var gearMenu=GlassMenu();
  Entry(gearMenu,"打开 Windows 设置","\uE713",delegate{HideStartWindow(true);LumenPower.OpenUri("ms-settings:");});
  Entry(gearMenu,"START 属性","\uE90F",OpenProperties);
  gear.ContextMenu=gearMenu;
  At(foot,gear,2);

  // Power button
  Border power=null;
  power=Btn("\uE7E8",delegate{
   if(settings.PowerMode=="NativeDialog"){
    HideStartWindow();
    LumenPower.OpenNativeShutdownDialog();
   }else{
    PopupFooterMenu(power,BuildPowerMenu());
   }
  },true);
  power.Margin=new Thickness(2,3,2,3);
  power.HorizontalAlignment=HorizontalAlignment.Center;
  power.VerticalAlignment=VerticalAlignment.Center;
  Tip(power,"电源",650);
  At(foot,power,3);

  return foot;
 }

 const string GroupTitleSizeKey="GroupTitleFontSize";
 internal void ApplyAppearance(){
  Resources[GroupTitleSizeKey]=(double)settings.GroupTitleFontSize;
  GlassInk.Apply(settings);
  Tune(settings,edge,surface);
  int[] strength={0,16,48,12,0,17,0};
  for(int k=0;k<strength.Length;k++){
   var c=photoLight[k].Color;c.A=(byte)(strength[k]*settings.GlassHighlight/100);photoLight[k].Color=c;
  }
  photoEdge[0].Color=Color.FromArgb((byte)Math.Min(255,190*settings.GlassRim*settings.GlassHighlight/10000),255,255,255);
  if(tintBrush!=null)tintBrush.Color=GlassColor(settings);
  if(tintBrush!=null)tintBrush.Opacity=1-settings.Transparency/100d;
  if(opacitySlider!=null&&opacityLevel!=null){
   syncingOpacity=true;
   opacitySlider.Value=settings.Transparency;
   opacityLevel.Text=settings.Transparency+"%";
   syncingOpacity=false;
  }
  if(opacityControls!=null&&colOpacity!=null){
   opacityControls.Visibility=settings.ShowTopOpacity?Visibility.Visible:Visibility.Collapsed;
   colOpacity.Width=settings.ShowTopOpacity?new GridLength(182):new GridLength(0);
  }
  if(notice!=null&&!noticeActive){
   notice.Text=settings.ShowFooterHints?DefaultHintText:"";
   notice.Foreground=GlassInk.For(muted);
  }
 }

 internal Tile ResolveCloudIdToTile(string cloudId){
  string nc=NormKey(cloudId);
  var app=apps.FirstOrDefault(a=>NormKey(a.Target)==nc||NormKey(a.Target)==@"shell:appsfolder\"+nc);
  if(app!=null)return new Tile(StandaloneGroupKey,Label(app),app.Target,app.Icon);

  string expanded=LumenCloudSync.ExpandKnownFolders(cloudId);
  if(Directory.Exists(expanded)){
   string dirName=Path.GetFileName(expanded.TrimEnd('\\','/'));
   if(string.IsNullOrEmpty(dirName))dirName=expanded;
   return new Tile(StandaloneGroupKey,dirName,expanded,"");
  }
  if(File.Exists(expanded)){
   string fileName=Path.GetFileNameWithoutExtension(expanded);
   if(string.IsNullOrEmpty(fileName))fileName=expanded;
   return new Tile(StandaloneGroupKey,fileName,expanded,expanded);
  }
  return new Tile(StandaloneGroupKey,cloudId,"shell:AppsFolder\\"+cloudId,"");
 }

 internal bool ApplyCloudSyncDelta(List<string> currentIds,string syncRoot,bool validEmpty=false){
  bool changed;
  TrySyncPins(currentIds,syncRoot,validEmpty,false,out changed);
  return changed;
 }

 // Retry the snapshot first so a saved delta cannot re-import a subsequently unpinned tile.
 bool TrySyncPins(List<string> currentIds,string syncRoot,bool validEmpty,bool seedFirst,out bool changed){
  changed=false;
  if(currentIds==null||(!validEmpty&&currentIds.Count==0))return false;
  string syncKey=seedFirst?"nativeSync":"cloudSync";
  Guid pending;
  if(savedLayout!=null && Guid.TryParseExact((string)savedLayout.Attribute(syncKey),"N",out pending)){
   if(!LumenCloudSync.CommitStagedSnapshot(syncRoot,pending))return false;
   savedLayout.SetAttributeValue(syncKey,null);
  }
  bool hadSnapshot;
  var syncedSet=LumenCloudSync.LoadSyncedSnapshot(syncRoot,out hadSnapshot);
  if(syncedSet==null)return false;
  if(!hadSnapshot&&seedFirst)return LumenCloudSync.SaveSyncedSnapshot(syncRoot,currentIds);
  if(hadSnapshot&&syncedSet.SetEquals(currentIds))return true;
  var original=pins.ToList();
  var currentSet=new HashSet<string>(currentIds,StringComparer.OrdinalIgnoreCase);
  string lastAddedName=null;

  for(int i=0;i<currentIds.Count;i++){
   string id=currentIds[i];
   if(hadSnapshot&&syncedSet.Contains(id))continue;
   var resolved=ResolveCloudIdToTile(id);
   if(!IsPinned(resolved)){
    resolved.ImportedId=id;
    pins.Add(resolved);
    changed=true;
    lastAddedName=resolved.Name;
   }
  }

  if(hadSnapshot){
   foreach(string oldId in syncedSet){
    if(currentSet.Contains(oldId))continue;
    // Only a still-unmodified import belongs to the external menu.
    int removed=pins.RemoveAll(p=>IsStandalone(p.Group)&&string.Equals(p.ImportedId,oldId,StringComparison.OrdinalIgnoreCase));
    if(removed>0)changed=true;
   }
  }

  if(changed){
   // Only the layout that committed this delta can promote its staged baseline.
   Guid transaction=Guid.NewGuid();
   string token=transaction.ToString("N");
   if(!LumenCloudSync.SaveSyncedSnapshot(syncRoot,currentIds,transaction)||!Persist(syncKey,token)){
    pins.Clear();pins.AddRange(original);changed=false;
    try{File.Delete(Path.Combine(syncRoot,token+".pending"));}catch(IOException){}catch(UnauthorizedAccessException){}
    return false;
   }
   bool committed=LumenCloudSync.CommitStagedSnapshot(syncRoot,transaction);
   if(committed)savedLayout.SetAttributeValue(syncKey,null);
   Draw();if(query.Text.Length>0||(opened==""&&!byName))Filter();
   if(lastAddedName!=null)Notify("已同步固定："+lastAddedName);
   return committed;
  }
  return LumenCloudSync.SaveSyncedSnapshot(syncRoot,currentIds);
 }

 string nativeStamp;
 bool readingNative;
 DateTime retryNative;
 void SyncNative(bool force){
  if(readingNative||DateTime.UtcNow<retryNative)return;
  string file=nativeLayoutPath;
  if(!File.Exists(file))return;
  string stamp=File.GetLastWriteTimeUtc(file).Ticks.ToString();
  if(!force&&stamp==nativeStamp)return;
  readingNative=true;
  ThreadPool.QueueUserWorkItem(delegate{
   var ids=ReadWindowsLayout();
   Dispatcher.BeginInvoke(new Action(delegate{
    readingNative=false;
    if(exiting||!settings.SyncWindowsStartPins)return;
    if(ids==null){retryNative=DateTime.UtcNow.AddMinutes(1);return;}
    if(stamp!=File.GetLastWriteTimeUtc(file).Ticks.ToString()){
     if(pinChangeTimer!=null)pinChangeTimer.Start();
     return;
    }
    try{
     var folder=Directory.CreateDirectory(Path.Combine(root,"native")).FullName;
     bool changed;
     if(TrySyncPins(ids,folder,true,true,out changed))nativeStamp=stamp;
     else{
      nativeStamp=null;
      retryNative=DateTime.UtcNow.AddMinutes(1);
     }
    }catch{retryNative=DateTime.UtcNow.AddMinutes(1);}
   }));
  });
 }
 internal static List<string> ReadWindowsLayout(){
  string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json");
  try{
   var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
    "-NoLogo -NoProfile -NonInteractive -Command \"Export-StartLayout -ErrorAction Stop -Path '"+path.Replace("'","''")+"'\""){UseShellExecute=false,CreateNoWindow=true};
   using(var proc=Process.Start(psi)){
    if(!proc.WaitForExit(15000)){proc.Kill();return null;}
    if(proc.ExitCode!=0)return null;
   }
   var obj=new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) as Dictionary<string,object>;
   var result=new List<string>();
   foreach(Dictionary<string,object> pin in (object[])obj["pinnedList"]){
    object value;
    if(pin.TryGetValue("desktopAppLink",out value)||pin.TryGetValue("packagedAppId",out value)||pin.TryGetValue("desktopAppId",out value)){
     string id=value as string;
     if(string.IsNullOrWhiteSpace(id))return null;
     result.Add(Environment.ExpandEnvironmentVariables(id));
    }else if(!pin.ContainsKey("secondaryTile"))return null;
   }
   return result;
  }catch{return null;}finally{try{File.Delete(path);}catch{}}
 }

 static bool UsesNativePins(){
  return !SuppressShellHooks&&File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartDocked.dll"))&&
     !object.Equals(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","Start_ShowClassicMode",0),1);
 }
 internal void SyncWindowsPins(bool force){
  if(!settings.SyncWindowsStartPins)return;
  if(UsesNativePins()){SyncNative(force);return;}
  if(cloudSyncTimer!=null)cloudSyncTimer.Interval=TimeSpan.FromSeconds(2);
  byte[] raw=LumenCloudSync.ReadRawTileGridData();
  if(raw==null||raw.Length==0)return;
  string hash=LumenCloudSync.ComputeHash(raw);
  if(!force&&hash==lastCloudHash)return;
  var ids=LumenCloudSync.ParseTileIds(raw);
  bool changed;
  lastCloudHash=TrySyncPins(ids,root,false,false,out changed)?hash:null;
 }

 bool heldMenu,liveGlint;
 internal void OnSettingsChanged(){
  if(propsWindow!=null){
   if(liveGlint!=settings.DynamicGlint){liveGlint=settings.DynamicGlint;Draw();}
   if(heldMenu!=settings.KeepMenuOpen){
    heldMenu=settings.KeepMenuOpen;
    propsWindow.Topmost=heldMenu;
    if(heldMenu){
     if(!IsVisible||isHiding)ShowStartWindow(null);
     propsWindow.Activate();
    }else if(IsVisible&&settings.ResidentInTray)HideStartWindow(false);
   }
  }
  settings.Save(root);
  ApplyAppearance();
  if(shell!=null)shell.ApplySettings(windowHandle);
  if(taskbarGlass!=null)taskbarGlass.ApplyEnabledState();
  if(cloudSyncTimer!=null){
   if(settings.SyncWindowsStartPins&&!cloudSyncTimer.IsEnabled)cloudSyncTimer.Start();
   else if(!settings.SyncWindowsStartPins&&cloudSyncTimer.IsEnabled)cloudSyncTimer.Stop();
  }
  if(settings.SyncWindowsStartPins&&!SuppressShellHooks)SyncWindowsPins(false);
  Topmost=!SuppressShellHooks&&settings.ResidentInTray;
  ShowInTaskbar=!settings.ResidentInTray;
 }

 internal ContextMenu BuildTaskbarMenu(){
  var m=new ContextMenu{Template=menuShell,HasDropShadow=false,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=13,Foreground=B(white)};
  if(menuShell==null){GlassMenu();m.Template=menuShell;}
  m.Opened+=(s,e)=>ApplyPopupGlass(m);
  Entry(m,"层叠窗口(D)","\uE737",LumenTaskbarActions.CascadeWindows);
  Entry(m,"堆叠显示窗口(E)","\uE738",LumenTaskbarActions.TileHorizontally);
  Entry(m,"并排显示窗口(I)","\uE8A9",LumenTaskbarActions.TileVertically);
  Entry(m,"显示桌面(S)","\uE7F4",LumenTaskbarActions.ToggleDesktop);
  AddSeparator(m);
  Entry(m,"任务管理器(K)","\uE9D9",LumenTaskbarActions.OpenTaskManager);
  AddSeparator(m);
  Entry(m,"START 属性","\uE713",OpenProperties);
  if(LumenTaskbarActions.HasExplorerPatcher()){
   Entry(m,"ExplorerPatcher 属性","\uE90F",LumenTaskbarActions.OpenExplorerPatcherProperties);
  }
  Entry(m,"任务栏设置(T)","\uE713",delegate{LumenPower.OpenUri("ms-settings:taskbar");});
  return m;
 }

 [DllImport("user32.dll")] static extern uint GetDpiForSystem();
 void ShowTaskbarContextMenu(Point screenDevicePt){
  if(IsVisible&&!settings.KeepMenuOpen)HideStartWindow(true);
  if(taskbarMenuHost!=null){
   try{taskbarMenuHost.Close();}catch{}
   taskbarMenuHost=null;
  }
  double dpiScale=1.0;
  var src=PresentationSource.FromVisual(this);
  if(src!=null&&src.CompositionTarget!=null){
   dpiScale=src.CompositionTarget.TransformToDevice.M11;
  }else{
   try{uint sysDpi=GetDpiForSystem();if(sysDpi>0)dpiScale=sysDpi/96.0;}catch{}
  }
  if(dpiScale<=0)dpiScale=1.0;

  double dipX=screenDevicePt.X/dpiScale;
  double dipY=screenDevicePt.Y/dpiScale;

  var host=new Window{
   Width=1,
   Height=1,
   Left=dipX,
   Top=dipY,
   WindowStyle=WindowStyle.None,
   AllowsTransparency=true,
   Background=Brushes.Transparent,
   ShowInTaskbar=false,
   Topmost=true,
   ResizeMode=ResizeMode.NoResize
  };
  taskbarMenuHost=host;
  var menu=BuildTaskbarMenu();
  menu.PlacementTarget=host;
  menu.Placement=PlacementMode.Top;
  menu.VerticalOffset=-4;
  menu.Closed+=delegate{
   Dispatcher.BeginInvoke(new Action(delegate{
    if(taskbarMenuHost==host)taskbarMenuHost=null;
    try{host.Close();}catch{}
   }),DispatcherPriority.Background);
  };
  host.Deactivated+=delegate{menu.IsOpen=false;};
  host.Show();
  host.Activate();
  var hHelper=new WindowInteropHelper(host);
  LumenShellIntegration.ForceForeground(hHelper.Handle);
  menu.IsOpen=true;
 }

 string FormatStatus(){
  if(shell==null)return "正在运行（未挂载钩子）";
  return String.Format("Win 键：{0}  ·  开始按钮：{1}  ·  任务栏右键：{2}  ·  快捷键：{3}  ·  托盘：{4}",
   shell.IsKeyboardHookActive?"已接管":"已关闭",
   shell.IsMouseHookActive&&settings.InterceptStartButton?LumenShellIntegration.StartButtonStatus():"已关闭",
   settings.HookTaskbarContextMenu?"已集成":"已关闭",
   shell.RegisteredHotkeyLabel,
   shell.IsTrayVisible?"已显示":"已隐藏");
 }

 internal void OpenProperties(){
  if(!settings.KeepMenuOpen&&settings.ResidentInTray&&IsVisible)HideStartWindow(true);
  if(propsWindow!=null){
   if(propsWindow.WindowState==WindowState.Minimized)propsWindow.WindowState=WindowState.Normal;
   propsWindow.Show();
   propsWindow.Activate();
   return;
  }
  propsWindow=new PropertiesWindow(settings,root,OnSettingsChanged,ExitApplication,FormatStatus);
  propsWindow.Topmost=settings.KeepMenuOpen;
  propsWindow.PreviewGlass=ApplyAppearance;
  heldMenu=settings.KeepMenuOpen; liveGlint=settings.DynamicGlint;
  propsWindow.Closed+=delegate{propsWindow=null;};
  propsWindow.Show();
  propsWindow.Activate();
 }

 internal void ReloadApps(){
  LumenAppScanner.ScanToFiles(root,true);
  launchSigCache.Clear();
  cache=new IconCache();
  waiting.Clear();
  queue.Clear();
  ReadApps();
  UpdateAppIcons();
  ReadCatalog();
  Draw();
  Filter();
  Notify("已重新加载应用列表");
 }

 void StartMenuWatchers(){
  if(appReloadTimer==null){
   appReloadTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromSeconds(2)};
   appReloadTimer.Tick+=delegate{appReloadTimer.Stop();if(!exiting)ReloadApps();};
  }
  string[] dirs=new string[]{
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Windows\Start Menu\Programs"),
   Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),@"Microsoft\Windows\Start Menu\Programs")
  };
  for(int i=0;i<dirs.Length;i++){
   try{
    if(!Directory.Exists(dirs[i]))continue;
    var w=new FileSystemWatcher(dirs[i],"*.lnk"){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite};
    FileSystemEventHandler onEvt=delegate{
     Dispatcher.BeginInvoke(new Action(delegate{
      if(exiting||appReloadTimer==null)return;
      appReloadTimer.Stop();
      appReloadTimer.Start();
     }),DispatcherPriority.Background);
    };
    w.Created+=onEvt;w.Deleted+=onEvt;w.Changed+=onEvt;
    w.Renamed+=delegate{onEvt(null,null);};
    w.EnableRaisingEvents=true;
    appWatchers.Add(w);
   }catch{}
  }
 }

 void WatchNativePins(){
  string directory=Path.GetDirectoryName(nativeLayoutPath);
  if(!Directory.Exists(directory)||!UsesNativePins())return;
  pinChangeTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(800)};
  pinChangeTimer.Tick+=delegate{
   pinChangeTimer.Stop();
   if(!exiting&&settings.SyncWindowsStartPins)SyncWindowsPins(false);
  };
  try{
   var watcher=new FileSystemWatcher(directory,Path.GetFileName(nativeLayoutPath));
   appWatchers.Add(watcher);
   FileSystemEventHandler changed=delegate{
    Dispatcher.BeginInvoke(new Action(delegate{
     if(exiting||!settings.SyncWindowsStartPins)return;
     pinChangeTimer.Stop();
     pinChangeTimer.Start();
    }),DispatcherPriority.Background);
   };
   watcher.Created+=changed;
   watcher.Changed+=changed;
   watcher.Renamed+=delegate{changed(null,null);};
   watcher.EnableRaisingEvents=true;
   cloudSyncTimer.Interval=TimeSpan.FromSeconds(20);
  }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
 }

 void DisposeWatchers(){
  if(pinChangeTimer!=null)pinChangeTimer.Stop();
  if(appReloadTimer!=null){appReloadTimer.Stop();appReloadTimer=null;}
  for(int i=0;i<appWatchers.Count;i++){
   try{appWatchers[i].EnableRaisingEvents=false;appWatchers[i].Dispose();}catch{}
  }
  appWatchers.Clear();
 }

 internal void PositionWindow(Rect? startBtnDeviceRect){
  double dpiX=cachedDpiX>0?cachedDpiX:1.0;
  double dpiY=cachedDpiY>0?cachedDpiY:1.0;
  System.Drawing.Point probePt=startBtnDeviceRect.HasValue
   ?new System.Drawing.Point((int)Math.Round(startBtnDeviceRect.Value.Left+startBtnDeviceRect.Value.Width/2.0),(int)Math.Round(startBtnDeviceRect.Value.Top+startBtnDeviceRect.Value.Height/2.0))
   :System.Windows.Forms.Control.MousePosition;
  var scr=SuppressShellHooks
   ? System.Windows.Forms.Screen.AllScreens.FirstOrDefault(screen=>!screen.Primary)
   : System.Windows.Forms.Screen.FromPoint(probePt);
  if(scr==null)scr=System.Windows.Forms.Screen.PrimaryScreen;
  var devWa=scr.WorkingArea;
  // Move the hidden HWND in physical pixels so WPF receives WM_DPICHANGED
  // before converting the destination work area to logical units.
  if(windowHandle!=IntPtr.Zero){
   if(System.Windows.Forms.Screen.FromHandle(windowHandle).DeviceName!=scr.DeviceName){
    SetWindowPos(windowHandle,IntPtr.Zero,devWa.Left,devWa.Top,0,0,0x0001|0x0004|0x0010);
   }
   RefreshDpi();
   dpiX=cachedDpiX;
   dpiY=cachedDpiY;
  }
  double waLeft=devWa.Left/dpiX;
  double waTop=devWa.Top/dpiY;
  double waRight=devWa.Right/dpiX;
  double waBottom=devWa.Bottom/dpiY;
  double waWidth=Math.Max(200,waRight-waLeft);
  double waHeight=Math.Max(200,waBottom-waTop);

  double scale=Math.Min(1,Math.Min((waWidth-16)/FrameWidth,(waHeight-18)/FrameHeight));
  Width=FrameWidth*scale;
  Height=FrameHeight*scale;
  targetTop=waBottom-Height-10;

  if(settings.WindowPosition=="Left"){
   targetLeft=waLeft+10;
  }else if(settings.WindowPosition=="FollowStart"&&startBtnDeviceRect.HasValue){
   double centerDipX=(startBtnDeviceRect.Value.Left+startBtnDeviceRect.Value.Width/2.0)/dpiX;
   double desired=centerDipX-Width/2.0;
   if(desired<waLeft+8)desired=waLeft+8;
   if(desired+Width>waRight-8)desired=waRight-Width-8;
   targetLeft=desired;
  }else{
   targetLeft=waLeft+(waWidth-Width)/2.0;
  }
  Left=targetLeft;
  Top=targetTop;
 }

 void RefreshDpi(){
  var src=PresentationSource.FromVisual(this);
  if(src!=null&&src.CompositionTarget!=null){
   double dx=src.CompositionTarget.TransformToDevice.M11;
   double dy=src.CompositionTarget.TransformToDevice.M22;
   cachedDpiX=dx>0?dx:1.0;
   cachedDpiY=dy>0?dy:1.0;
  }
 }

 void MoveHwnd(double leftDip,double topDip){
  currentYDip=topDip;
  if(windowHandle!=IntPtr.Zero){
   SetWindowPos(windowHandle,IntPtr.Zero,(int)Math.Round(leftDip*cachedDpiX),(int)Math.Round(topDip*cachedDpiY),0,0,0x0001|0x0004|0x0010);
  }else{
   Left=leftDip;
   Top=topDip;
  }
 }

 void ResetStaggerItems(bool restoreTransforms){
  for(int i=0;i<staggerItems.Count;i++){
   var item=staggerItems[i];
   if(item.Element!=null){
    if(restoreTransforms)item.Element.Opacity=1.0;
   }
   if(restoreTransforms&&item.Transform!=null){
    item.Transform.Y=0;
   }
  }
  if(restoreTransforms)staggerItems.Clear();
 }

 void AddStagger(FrameworkElement el,double delayMs,double durationMs,double startY,double startOp){
  if(el==null)return;
  var tr=el.RenderTransform as TranslateTransform;
  if(tr==null){
   tr=new TranslateTransform();
   el.RenderTransform=tr;
  }
  tr.Y=startY;
  el.Opacity=startOp;
  staggerItems.Add(new StaggerItem{Element=el,Transform=tr,DelayMs=delayMs,DurationMs=durationMs,StartY=startY,StartOpacity=startOp});
  double end=delayMs+durationMs;
  if(end>animTotalMs)animTotalMs=end;
 }

 void PrepareOpenStagger(bool reversing){
  ResetStaggerItems(true);
  animTotalMs=animDurationMs;

  if(reversing){
   double baseOp=Math.Max(0.4,stage.Opacity);
   AddStagger(topBar,0,180,8,baseOp);
   AddStagger(leftHeader,8,185,8,baseOp);
   int firstIdx=Math.Max(0,(int)(appScroll.VerticalOffset/38));
   int endIdx=Math.Min(list.Children.Count,firstIdx+15);
   for(int j=firstIdx;j<endIdx;j++){
    int visIdx=j-firstIdx;
    var rowEl=list.Children[j] as FrameworkElement;
    AddStagger(rowEl,8+visIdx*6,185,10,baseOp);
   }
   for(int laneIdx=0;laneIdx<lanes.Length;laneIdx++){
    int limit=Math.Min(lanes[laneIdx].Count,5);
    for(int rowIdx=0;rowIdx<limit;rowIdx++){
     string key=lanes[laneIdx][rowIdx];
     Border card;
     if(cards.TryGetValue(key,out card)){
      AddStagger(card,10+rowIdx*8+laneIdx*5,190,10,baseOp);
     }
    }
   }
   int sLimit=Math.Min(standaloneCards.Count,16);
   for(int sIdx=0;sIdx<sLimit;sIdx++){
    AddStagger(standaloneCards[sIdx],18+sIdx*5,185,10,baseOp);
   }
   AddStagger(sessionBar,20,185,8,baseOp);
  }else{
   AddStagger(topBar,10,210,10,0.45);
   AddStagger(leftHeader,18,220,14,0.25);
   int firstIdx=Math.Max(0,(int)(appScroll.VerticalOffset/38));
   int endIdx=Math.Min(list.Children.Count,firstIdx+15);
   for(int j=firstIdx;j<endIdx;j++){
    int visIdx=j-firstIdx;
    var rowEl=list.Children[j] as FrameworkElement;
    AddStagger(rowEl,28+visIdx*14,235,20,0.08);
   }
   for(int laneIdx=0;laneIdx<lanes.Length;laneIdx++){
    int limit=Math.Min(lanes[laneIdx].Count,5);
    for(int rowIdx=0;rowIdx<limit;rowIdx++){
     string key=lanes[laneIdx][rowIdx];
     Border card;
     if(cards.TryGetValue(key,out card)){
      double delay=30+rowIdx*26+laneIdx*18;
      AddStagger(card,delay,245,24,0.08);
     }
    }
   }
   int sLimit=Math.Min(standaloneCards.Count,16);
   for(int sIdx=0;sIdx<sLimit;sIdx++){
    AddStagger(standaloneCards[sIdx],140+sIdx*14,230,20,0.08);
   }
   AddStagger(sessionBar,50,220,12,0.25);
  }
  LastStaggerCount=staggerItems.Count;
 }

 void StopWindowAnim(bool restoreStagger){
  closeDeadline.Stop();
  if(animActive){
   CompositionTarget.Rendering-=OnAnimationFrame;
   animActive=false;
   animWatch.Stop();
  }
  main.CacheMode=null;
  ResetStaggerItems(restoreStagger);
 }

 void StopWindowAnim(){StopWindowAnim(true);}

 void OnAnimationFrame(object sender,EventArgs e){
  double elapsed=animWatch.Elapsed.TotalMilliseconds;
  double tWin=Math.Min(1.0,elapsed/animDurationMs);
  double tOp=Math.Min(1.0,elapsed/animOpDurationMs);

  double ease,opEase;
  if(animOpening){
   ease=1.0-Math.Pow(1.0-tWin,5.0);
   opEase=1.0-Math.Pow(1.0-tOp,3.0);
  }else{
   ease=Math.Pow(tWin,2.2);
   opEase=Math.Pow(tOp,1.8);
  }

  double y=animFromY+(animToY-animFromY)*ease;
  MoveHwnd(targetLeft,y);
  stage.Opacity=animFromOp+(animToOp-animFromOp)*opEase;
  contentTranslate.Y=animFromParallax+(animToParallax-animFromParallax)*ease;

  if(animOpening){
   for(int i=0;i<staggerItems.Count;i++){
    var item=staggerItems[i];
    if(elapsed<=item.DelayMs){
     item.Transform.Y=item.StartY;
     item.Element.Opacity=item.StartOpacity;
    }else{
     double u=Math.Min(1.0,(elapsed-item.DelayMs)/item.DurationMs);
     double eVal=1.0-Math.Pow(1.0-u,5.0);
     double uOp=Math.Min(1.0,u/0.58);
     double opE=1.0-Math.Pow(1.0-uOp,3.0);
     item.Transform.Y=Math.Round(item.StartY*(1.0-eVal)*cachedDpiY)/cachedDpiY;
     item.Element.Opacity=item.StartOpacity+(1.0-item.StartOpacity)*opE;
    }
   }
  }

  bool done=animOpening?(elapsed>=animTotalMs):(tWin>=1.0);
  if(done){
   bool wasOpening=animOpening;
   StopWindowAnim(true);
   if(wasOpening){
    MoveHwnd(targetLeft,targetTop);
    Left=targetLeft;
    Top=targetTop;
    stage.Opacity=1.0;
    contentTranslate.Y=0;
    VisibleIcons();
    if(!SuppressShellHooks&&settings.SyncWindowsStartPins)SyncWindowsPins(false);
   }else{
    isHiding=false;
    Hide();
    Left=targetLeft;
    Top=targetTop;
    currentYDip=targetTop;
    stage.Opacity=1.0;
    contentTranslate.Y=0;
   }
  }
 }

 internal void ToggleStartWindow(Rect? startBtnRect){
  if(IsVisible&&!isHiding){
   HideStartWindow(false);
  }else{
   ShowStartWindow(startBtnRect);
  }
 }

 internal void ToggleFromTray(){
  if(IsVisible&&!isHiding){
   HideStartWindow(false);
  }else{
   if((DateTime.UtcNow-lastDeactivateHideUtc).TotalMilliseconds<320)return;
   ShowStartWindow(null);
  }
 }

 internal void OnOutsideClick(){
  if(!exiting&&!isHiding&&!settings.KeepMenuOpen&&settings.HideOnDeactivate&&settings.ResidentInTray&&holdOpenCount==0&&IsVisible){
   lastDeactivateHideUtc=DateTime.UtcNow;
   HideStartWindow(false);
  }
 }

 internal void YieldToNativeStart(){
  if(exiting||!IsVisible||!settings.ResidentInTray)return;
  if(shell!=null)shell.LogMenuIssue("native visible, hiding START");
  HideStartWindow(true);
 }

 internal void ShowStartWindow(Rect? startBtnRect){
  // SourceInitialized attaches input even if Windows Start blocks the first show.
  if(windowHandle==IntPtr.Zero)new WindowInteropHelper(this).EnsureHandle();
  if(shell!=null&&settings.ResidentInTray){
   var native=LumenShellIntegration.VisibleNativeStart();
   if(native!=IntPtr.Zero){
    shell.LogMenuIssue("native already visible, suppressed START "+(startBtnRect.HasValue?"button":"shortcut"));
    shell.DismissNativeStart(native);
    YieldToNativeStart();
    return;
   }
  }
  bool reversing=(IsVisible&&animActive);
  double startY=reversing?currentYDip:(targetTop+38);
  double startOp=reversing?stage.Opacity:0.35;
  double startPar=reversing?contentTranslate.Y:0.0;

  StopWindowAnim(true);
  isHiding=false;

  if(!reversing){
   PositionWindow(startBtnRect);
   startY=targetTop+38;
   Topmost=!SuppressShellHooks&&settings.ResidentInTray;
   ShowInTaskbar=!settings.ResidentInTray;
   if(query.Text.Length>0)query.Clear();
   if(recentDirty){
    recentDirty=false;
    Draw();
    if(query.Text.Length==0&&opened=="")Filter();
   }
   Left=targetLeft;
   Top=startY;
   currentYDip=startY;
   stage.Opacity=startOp;
   contentTranslate.Y=0.0;
   double previousDpiX=cachedDpiX,previousDpiY=cachedDpiY;
   Show();
   if(!SuppressShellHooks)Activate();
   RefreshDpi();
   // WPF can defer the DPI change until the hidden window becomes visible.
   if(previousDpiX!=cachedDpiX||previousDpiY!=cachedDpiY){
    PositionWindow(startBtnRect);
    startY=targetTop+38;
    MoveHwnd(targetLeft,startY);
   }
   if(windowHandle!=IntPtr.Zero){
    if(!glassApplied)glassApplied=Glass(windowHandle);
    if(!SuppressShellHooks)LumenShellIntegration.ForceForeground(windowHandle);
   }
  }else if(!SuppressShellHooks){
   Activate();
   if(windowHandle!=IntPtr.Zero)LumenShellIntegration.ForceForeground(windowHandle);
  }

  if(isHiding||!IsVisible)return;
  animOpening=true;
  animDurationMs=230;
  animOpDurationMs=120;
  animFromY=startY;
  animToY=targetTop;
  animFromOp=startOp;
  animToOp=1.0;
  animFromParallax=startPar;
  animToParallax=0.0;

  // Keep text on the same rendering path during entry and after it settles.
  PrepareOpenStagger(reversing);

  animWatch.Restart();
  animActive=true;
  CompositionTarget.Rendering+=OnAnimationFrame;

  if(!SuppressShellHooks)query.Focus();
 }

 internal void HideStartWindow(){HideStartWindow(false);}

 internal void HideStartWindow(bool immediate){
  if(!settings.ResidentInTray){
   ExitApplication();
   return;
  }
  if(!IsVisible)return;
  foreach(var menu in openMenus.ToArray())menu.IsOpen=false;
  if(immediate){
   StopWindowAnim(true);
   isHiding=false;
   Hide();
   Left=targetLeft;
   Top=targetTop;
   currentYDip=targetTop;
   stage.Opacity=1.0;
   contentTranslate.Y=0;
   return;
  }
  if(isHiding)return;

  double startY=animActive?currentYDip:Top;
  double startOp=stage.Opacity;
  double startPar=contentTranslate.Y;

  // Keep current child transforms while switching to unified parent GPU cache for smooth close
  StopWindowAnim(false);
  isHiding=true;
  RefreshDpi();

  if(contentCache==null)contentCache=new BitmapCache{EnableClearType=true,RenderAtScale=cachedDpiX};
  main.CacheMode=contentCache;

  animOpening=false;
  animDurationMs=160;
  animOpDurationMs=135;
  animFromY=startY;
  animToY=targetTop+34;
  animFromOp=startOp;
  animToOp=0.0;
  animFromParallax=startPar;
  animToParallax=10.0;
  closeDeadline.Start();
  animWatch.Restart();
  animActive=true;
  CompositionTarget.Rendering+=OnAnimationFrame;
 }

 internal void ExitApplication(){
  if(exiting)return;
  exiting=true;
  StopWindowAnim();
  try{settings.Save(root);}catch{}
  if(shell!=null){shell.Dispose();shell=null;}
  if(taskbarGlass!=null){taskbarGlass.Dispose();taskbarGlass=null;}
  if(cloudSyncTimer!=null){cloudSyncTimer.Stop();cloudSyncTimer=null;}
  if(taskbarMenuHost!=null){try{taskbarMenuHost.Close();}catch{}taskbarMenuHost=null;}
  if(propsWindow!=null){try{propsWindow.Close();}catch{}propsWindow=null;}
  if(stopWaitEvent!=null){try{stopWaitEvent.Set();}catch{}}
  if(Application.Current!=null)Application.Current.Shutdown();
 }

 protected override void OnClosing(CancelEventArgs e){
  if(!exiting&&settings.ResidentInTray){
   e.Cancel=true;
   Hide();
   return;
  }
  base.OnClosing(e);
 }

 internal Lumen(){
  settings=LumenSettings.Load(root);GlassInk.Apply(settings);
  settings.SaveFailed=delegate{if(!exiting)Notify("设置未保存");};
  Read();ReadCatalog();
  Title="START";
  var appIcon=LiquidTheme.LoadExeIcon();
  if(appIcon!=null)base.Icon=appIcon;
  WindowStyle=WindowStyle.None;
  ResizeMode=ResizeMode.NoResize;
  Background=Brushes.Transparent;
  FontFamily=new FontFamily("Microsoft YaHei UI");
  UseLayoutRounding=true;
  TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
  TextOptions.SetTextRenderingMode(this,TextRenderingMode.Grayscale);
  WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=0,GlassFrameThickness=new Thickness(-1),ResizeBorderThickness=new Thickness(0),UseAeroCaptionButtons=false});

  if(SuppressShellHooks)ShowActivated=false;
  PositionWindow(null);
  Topmost=!SuppressShellHooks&&settings.ResidentInTray;
  ShowInTaskbar=!settings.ResidentInTray;

  var frame=Box(main,"#76132138",10,20);frame.Width=FrameWidth;frame.Height=FrameHeight;frame.BorderThickness=new Thickness(1);
  tintBrush=new SolidColorBrush(GlassColor(settings)){Opacity=1-settings.Transparency/100d};
  frame.Background=tintBrush;frame.BorderBrush=Rim();
  main.RenderTransform=contentTranslate;
  DropZone(frame,StandaloneGroupKey);stage.Children.Add(frame);stage.Children.Add(guideLayer);Content=new Viewbox{Child=stage};

  SourceInitialized+=(s,e)=>{
   windowHandle=new WindowInteropHelper(this).Handle;
   HwndSource.FromHwnd(windowHandle).CompositionTarget.BackgroundColor=Colors.Transparent;
   int dark=1,round=2,type=3,noTrans=1;
   DwmSetWindowAttribute(windowHandle,3,ref noTrans,4);
   DwmSetWindowAttribute(windowHandle,20,ref dark,4);
   DwmSetWindowAttribute(windowHandle,33,ref round,4);
   var margins=new Margins{l=-1,r=-1,t=-1,b=-1};DwmExtendFrameIntoClientArea(windowHandle,ref margins);
   glassApplied=Glass(windowHandle);
   if(!glassApplied&&DwmSetWindowAttribute(windowHandle,38,ref type,4)!=0)frame.Background=LiquidTheme.OpaqueTint(tintBrush);
   RefreshDpi();
   if(shell!=null)shell.AttachWindow(windowHandle);
  };

  closeDeadline.Tick+=delegate{
   closeDeadline.Stop();
   if(isHiding&&IsVisible&&!exiting)HideStartWindow(true);
  };
  Deactivated+=delegate{
   if(openMenus.Count!=0||holdOpenCount!=0)return;
   Dispatcher.BeginInvoke(new Action(delegate{
    if(!IsActive&&openMenus.Count==0)OnOutsideClick();
   }),DispatcherPriority.Background);
  };

  main.RowDefinitions.Add(new RowDefinition{Height=new GridLength(54)});
  main.RowDefinitions.Add(new RowDefinition());
  main.RowDefinitions.Add(new RowDefinition{Height=new GridLength(42)});

  var top=Columns(255,0,182);
  topBar=top;
  colOpacity=top.ColumnDefinitions[2];
  top.Background=Brushes.Transparent;
  top.MouseLeftButtonDown+=(s,e)=>{if(!e.Handled&&e.LeftButton==MouseButtonState.Pressed)DragMove();};
  var topMenu=GlassMenu();
  Entry(topMenu,"START 属性","\uE713",OpenProperties);
  Entry(topMenu,"新建分组","\uE710",delegate{CreateGroupInteractive(-1,null);});
  Entry(topMenu,"添加图片组件…","\uE91B",Choose);
  AddSeparator(topMenu);
  Entry(topMenu,"退出","\uE7E8",ExitApplication,true);
  top.ContextMenu=topMenu;

  var brand=Row();brand.Margin=new Thickness(12,0,0,12);
  brandIcon=LiquidTheme.CreateBrandStarIcon(20);
  brandIcon.Margin=new Thickness(0,0,8,0);
  brandIcon.VerticalAlignment=VerticalAlignment.Center;
  brandText=Txt("START",20,white,true);
  brandText.VerticalAlignment=VerticalAlignment.Center;
  brand.Children.Add(brandIcon);
  brand.Children.Add(brandText);
  At(top,brand,0);
  var search=Columns(36,0);var lens=Txt("\uE721",15,muted);lens.FontFamily=new FontFamily("Segoe Fluent Icons");lens.HorizontalAlignment=HorizontalAlignment.Center;At(search,lens,0);
  hint=Txt("搜索应用",13,muted);At(search,hint,1);query.Background=Brushes.Transparent;query.BorderThickness=new Thickness(0);query.Foreground=GlassInk.For(white);query.CaretBrush=GlassInk.For(white);query.VerticalContentAlignment=VerticalAlignment.Center;query.FontSize=14;At(search,query,1);
  var sb=Box(search,"#280B192E",18);sb.BorderThickness=new Thickness(1);sb.BorderBrush=B("#42FFFFFF");sb.Margin=new Thickness(4,2,6,15);At(top,sb,1);

  opacityControls=Columns(47,0,43);opacityControls.Margin=new Thickness(10,2,6,15);
  At(opacityControls,Txt("透明度",12,muted),0);
  opacityLevel=Txt(settings.Transparency+"%",12,white);opacityLevel.HorizontalAlignment=HorizontalAlignment.Center;At(opacityControls,opacityLevel,2);
  opacitySlider=new Slider{Style=LiquidTheme.GlassSliderStyle(),Minimum=20,Maximum=90,Value=settings.Transparency,IsSnapToTickEnabled=true,TickFrequency=1,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
  opacitySlider.ValueChanged+=(s,e)=>{
   if(syncingOpacity)return;
   settings.Transparency=(int)Math.Round(opacitySlider.Value);
   tintBrush.Opacity=1-settings.Transparency/100d;
   opacityLevel.Text=settings.Transparency+"%";
  };
  opacityControls.MouseLeftButtonDown+=(s,e)=>{if(e.ClickCount==2&&!opacitySlider.IsMouseOver)opacitySlider.Value=57;e.Handled=true;};
  At(opacityControls,opacitySlider,1);At(top,opacityControls,2);
  Action persistOpacity=()=>{try{settings.Save(root);}catch(Exception){Notify("透明度设置未保存");}};
  opacitySlider.LostMouseCapture+=(s,e)=>persistOpacity();
  Closed+=(s,e)=>{StopWindowAnim();persistOpacity();DisposeWatchers();if(usageTracker!=null){usageTracker.Dispose();usageTracker=null;}if(taskbarGlass!=null){taskbarGlass.Dispose();taskbarGlass=null;}if(shell!=null){shell.Dispose();shell=null;}};

  At(main,top,0);

  body=Columns(255,0,0,0);At(main,body,0,1);
  left=new Grid();left.Margin=new Thickness(0,4,16,4);left.RowDefinitions.Add(new RowDefinition{Height=new GridLength(36)});left.RowDefinitions.Add(new RowDefinition());
  leftHeader=new Grid();
  title=Txt("所有应用",14,white,true);title.Margin=new Thickness(10,0,0,0);At(leftHeader,title,0);
  back=Btn("最近优先",ChangeSort);back.HorizontalAlignment=HorizontalAlignment.Right;At(leftHeader,back,0);
  At(left,leftHeader,0);
  appScroll=Scroll(list);appScroll.ScrollChanged+=(s,e)=>{if(appScroll.ScrollableHeight-appScroll.VerticalOffset<150&&list.Children.Count<filtered.Count)Append();VisibleIcons();};At(left,appScroll,0,1);At(body,left,0);
  lanesGrid=Columns(0,0,0);
  for(int i=0;i<3;i++){
   columns[i]=new StackPanel();
   laneHosts[i]=new Border{Background=Brushes.Transparent,Child=columns[i],VerticalAlignment=VerticalAlignment.Stretch,ContextMenu=BuildBoardMenu(i)};
   At(lanesGrid,laneHosts[i],i);
   HookLane(i);
  }
  standaloneHint=Txt("松开以独立放在此处",12,blue,true);
  standaloneHint.HorizontalAlignment=HorizontalAlignment.Center;
  standaloneHint.VerticalAlignment=VerticalAlignment.Center;
  standaloneHint.Margin=new Thickness(0,8,0,8);
  standaloneHint.Visibility=Visibility.Collapsed;
  standaloneHint.IsHitTestVisible=false;
  var standaloneContent=new Grid();
  standaloneContent.Children.Add(standaloneWrap);
  standaloneContent.Children.Add(standaloneHint);
  standaloneArea=new Border{
   Child=standaloneContent,
   Margin=new Thickness(5,6,5,10),
   MinHeight=44,
   CornerRadius=new CornerRadius(14),
   BorderThickness=new Thickness(1),
   BorderBrush=Brushes.Transparent,
   Background=Brushes.Transparent,
   AllowDrop=true,
   ContextMenu=BuildBoardMenu(-1)
  };
  standaloneArea.DragOver+=(s,e)=>{
   if(e.Data.GetDataPresent("LumenGroup"))return;
   if(e.Data.GetDataPresent("LumenTile")||e.Data.GetDataPresent(DataFormats.FileDrop)){
    e.Effects=DragDropEffects.Copy;
    standaloneArea.Background=B("#1E284060");
    standaloneArea.BorderBrush=B(blue);
    if(standaloneCards.Count==0)standaloneHint.Visibility=Visibility.Visible;
    e.Handled=true;
   }
  };
  standaloneArea.DragLeave+=(s,e)=>{
   standaloneArea.Background=Brushes.Transparent;
   standaloneArea.BorderBrush=Brushes.Transparent;
   standaloneHint.Visibility=Visibility.Collapsed;
  };
  standaloneArea.Drop+=(s,e)=>{
   standaloneArea.Background=Brushes.Transparent;
   standaloneArea.BorderBrush=Brushes.Transparent;
   standaloneHint.Visibility=Visibility.Collapsed;
   if(e.Data.GetDataPresent("LumenGroup"))return;
   e.Handled=true;
   if(e.Data.GetDataPresent("LumenTile")){Add((Tile)e.Data.GetData("LumenTile"),StandaloneGroupKey,null);return;}
   if(e.Data.GetDataPresent(DataFormats.FileDrop)){Import((string[])e.Data.GetData(DataFormats.FileDrop),StandaloneGroupKey,null);}
  };
  boardStack.Children.Add(lanesGrid);
  boardStack.Children.Add(standaloneArea);
  boardScroll=Scroll(boardStack);
  boardScroll.ContextMenu=BuildBoardMenu(-1);
  Grid.SetColumnSpan(boardScroll,3);
  At(body,boardScroll,1);

  var foot=SessionBar();
  sessionBar=foot;
  At(main,foot,0,2);

  TextMenu(query);
  PreviewMouseDown+=(s,e)=>{if(editing!=null&&!editing.IsMouseOver)query.Focus();};
  query.TextChanged+=(s,e)=>Filter();
  PreviewKeyDown+=(s,e)=>{
   if(editing!=null){if(e.Key==Key.Escape){e.Handled=true;cancelTitle=true;query.Focus();}else if(e.Key==Key.Enter){e.Handled=true;query.Focus();}return;}
   if(e.Key==Key.Escape){if(opened!="")ChangeFolder("");else if(active!=null||query.Text!="")Dismiss();else HideStartWindow();}
   else if(e.Key==Key.Down){e.Handled=true;MoveRowSelection(1);}
   else if(e.Key==Key.Up){e.Handled=true;MoveRowSelection(-1);}
   else if(e.Key==Key.Enter){
    if(selectedRowIndex>=0&&selectedRowIndex<filtered.Count){
     var row=filtered[selectedRowIndex];
     if(row.Folder!=null){e.Handled=true;ChangeFolder(row.Folder);}
     else if(row.App!=null){e.Handled=true;Run(row.App);}
    }else if(query.Text!=""){
     var t=filtered.Select(r=>r.App).FirstOrDefault(x=>x!=null);if(t!=null){e.Handled=true;Run(t);}
    }
   }
   else if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control)query.Focus();
   else if(e.Key==Key.OemComma&&Keyboard.Modifiers==ModifierKeys.Control)OpenProperties();
  };

  if(!SuppressShellHooks){
   shell=new LumenShellIntegration(this,Dispatcher,settings,ToggleStartWindow,OpenProperties,ReloadApps,ExitApplication,ToggleFromTray,OnOutsideClick,ShowTaskbarContextMenu);
   taskbarGlass=new LumenTaskbarGlass(Dispatcher,settings);
   SeedInitialRecentFromOpenWindows();
   usageTracker=new LumenUsageTracker(Dispatcher,delegate(ForegroundAppInfo info){
    TrackForeground(info.ExePath,info.Aumid,info.WindowTitle,true);
   });
   usageTracker.WindowPresented+=delegate(IntPtr hwnd){
    if(IsVisible&&!exiting&&LumenShellIntegration.IsNativeStartWindow(hwnd))YieldToNativeStart();
   };
   StartMenuWatchers();
   if(settings.SyncWindowsStartPins)SyncWindowsPins(true);
   cloudSyncTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
   WatchNativePins();
   cloudSyncTimer.Tick+=delegate{if(!exiting&&settings.SyncWindowsStartPins)SyncWindowsPins(false);};
   if(settings.SyncWindowsStartPins)cloudSyncTimer.Start();
  }

  ApplyAppearance();
  Draw();Filter();
  if(settings.ReadOnly)Notify("设置读取失败，本次仅读");
  Loaded+=(s,e)=>{if(!SuppressShellHooks)query.Focus();VisibleIcons();};
 }
}






