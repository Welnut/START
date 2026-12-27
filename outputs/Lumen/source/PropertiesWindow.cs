using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;

internal static class GlassInk
{
    static readonly SolidColorBrush primary=new SolidColorBrush(Colors.White), secondary=new SolidColorBrush(), accent=new SolidColorBrush(), danger=new SolidColorBrush();
    public static SolidColorBrush For(string token){
        switch(token){
          case LiquidTheme.White:return primary;
          case "#B8FFFFFF":case LiquidTheme.Muted:return secondary;
          case LiquidTheme.Accent:return accent;
          case LiquidTheme.DangerText:return danger;
          default:return LiquidTheme.B(token);
        }
    }
    static double Linear(byte channel){
        double v=channel/255d;
        return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);
    }
    public static void Apply(LumenSettings settings){
        var c=Lumen.GlassColor(settings);
        double luminance=.2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
        bool dark=settings.TextMode=="Dark"||(settings.TextMode=="Auto"&&luminance>=.18);
        primary.Color=dark?Color.FromRgb(10,19,32):Color.FromRgb(247,251,255);
        secondary.Color=dark?Color.FromRgb(29,43,58):Color.FromRgb(219,231,245);
        accent.Color=dark?Color.FromRgb(0,61,87):Color.FromRgb(157,232,255);
        danger.Color=dark?Color.FromRgb(120,15,20):Color.FromRgb(255,210,206);
    }
}

public static class LiquidTheme
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int l, r, t, b; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy { public int state, flags, color, anim; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Composition { public int attribute; public IntPtr data; public int size; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int len);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins margins);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref Composition c);

    private static Style _glassSliderStyle;

    public static FrameworkElement CreateBrandStarIcon(double size)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        var strokeBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0.15, 0.0),
            EndPoint = new Point(0.85, 1.0)
        };
        strokeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.0));
        strokeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 224, 245, 255), 0.55));
        strokeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 140, 224, 255), 1.0));

        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 12,1.6 C 12.85,8.9 15.1,11.15 22.4,12 C 15.1,12.85 12.85,15.1 12,22.4 C 11.15,15.1 8.9,12.85 1.6,12 C 8.9,11.15 11.15,8.9 12,1.6 Z"),
            Stroke = strokeBrush,
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Fill = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255))
        };
        canvas.Children.Add(path);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = canvas
        };
    }

    public static ImageSource LoadExeIcon()
    {
        try
        {
            const int size = 64;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                // Soft deep-blue backdrop circle/squircle so the white-cyan line star pops on both light and dark taskbars
                var bgRect = new Rect(4, 4, size - 8, size - 8);
                var bgBrush = new LinearGradientBrush(
                    Color.FromRgb(29, 55, 92),
                    Color.FromRgb(10, 20, 38),
                    new Point(0, 0),
                    new Point(1, 1));
                var rimBrush = new LinearGradientBrush(
                    Color.FromArgb(220, 232, 248, 255),
                    Color.FromArgb(145, 132, 216, 255),
                    new Point(0, 0),
                    new Point(1, 1));
                dc.DrawRoundedRectangle(bgBrush, new Pen(rimBrush, 2.0), bgRect, 14, 14);

                var geo = Geometry.Parse("M 32,12 C 33.8,26.4 37.6,30.2 52,32 C 37.6,33.8 33.8,37.6 32,52 C 30.2,37.6 26.4,33.8 12,32 C 26.4,30.2 30.2,26.4 32,12 Z");
                var strokeBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0.15, 0.0),
                    EndPoint = new Point(0.85, 1.0)
                };
                strokeBrush.GradientStops.Add(new GradientStop(Color.FromRgb(255, 255, 255), 0.0));
                strokeBrush.GradientStops.Add(new GradientStop(Color.FromRgb(224, 245, 255), 0.55));
                strokeBrush.GradientStops.Add(new GradientStop(Color.FromRgb(140, 224, 255), 1.0));

                var starPen = new Pen(strokeBrush, 3.2)
                {
                    LineJoin = PenLineJoin.Round,
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round
                };
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), starPen, geo);
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }
        catch
        {
            return null;
        }
    }

    public const string Accent = "#FF9DE8FF";
    public const string White = "#FFF7FBFF";
    public const string Muted = "#FFD3DEED";
    public const string DangerText = "#FFFFD2CE";

    public static SolidColorBrush B(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    public static LinearGradientBrush Rim()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(.04, 0), EndPoint = new Point(.91, 1) };
        string[] colors = { "#DBFFFFFF", "#5295DDFF", "#19FFFFFF", "#34CEAFFF", "#B2D9FAFF" };
        double[] stops = { 0, .18, .52, .83, 1 };
        for (int i = 0; i < 5; i++) b.GradientStops.Add(new GradientStop(B(colors[i]).Color, stops[i]));
        b.Freeze();
        return b;
    }

    public static double ClampTintOpacity(int transparency)
    {
        double op = 1.0 - transparency / 100.0;
        if (op < 0.25) op = 0.25;
        if (op > 0.80) op = 0.80;
        return op;
    }

    public static bool ApplyGlass(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        var a = new AccentPolicy { state = 3, flags = 0, color = 0x00000000 };
        var c = new Composition { attribute = 19, size = Marshal.SizeOf(a) };
        c.data = Marshal.AllocHGlobal(c.size);
        try
        {
            Marshal.StructureToPtr(a, c.data, false);
            return SetWindowCompositionAttribute(h, ref c) != 0;
        }
        catch { return false; }
        finally { Marshal.FreeHGlobal(c.data); }
    }

    public static SolidColorBrush OpaqueTint(SolidColorBrush source){
        var solid=new SolidColorBrush(source.Color);
        System.Windows.Data.BindingOperations.SetBinding(solid,SolidColorBrush.ColorProperty,new System.Windows.Data.Binding("Color"){Source=source,Mode=System.Windows.Data.BindingMode.OneWay});
        return solid;
    }
    public static void SetupGlassWindow(Window w, Border outer, SolidColorBrush tint)
    {
        w.WindowStyle = WindowStyle.None;
        w.ResizeMode = ResizeMode.NoResize;
        w.AllowsTransparency = false;
        w.Background = Brushes.Transparent;
        w.FontFamily = new FontFamily("Microsoft YaHei UI");
        w.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);

        WindowChrome.SetWindowChrome(w, new WindowChrome
        {
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });

        outer.CornerRadius = new CornerRadius(10);
        outer.BorderBrush = Rim();
        outer.BorderThickness = new Thickness(1);
        outer.Background = tint;

        w.SourceInitialized += delegate
        {
            var h = new WindowInteropHelper(w).Handle;
            var src = HwndSource.FromHwnd(h);
            if (src != null && src.CompositionTarget != null)
            {
                src.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
            int dark = 1, round = 2, type = 3;
            try { DwmSetWindowAttribute(h, 20, ref dark, 4); } catch { }
            try { DwmSetWindowAttribute(h, 33, ref round, 4); } catch { }
            var margins = new Margins { l = -1, r = -1, t = -1, b = -1 };
            try { DwmExtendFrameIntoClientArea(h, ref margins); } catch { }
            if (!ApplyGlass(h))
            {
                int res = -1;
                try { res = DwmSetWindowAttribute(h, 38, ref type, 4); } catch { }
                if (res != 0)
                {
                    outer.Background = OpaqueTint(tint);
                }
            }
        };
    }

    public static Style GlassSliderStyle()
    {
        if (_glassSliderStyle == null)
        {
            _glassSliderStyle = (Style)System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='Slider'>
  <Setter Property='Focusable' Value='False'/>
  <Setter Property='Height' Value='24'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Slider'>
        <Grid VerticalAlignment='Center' Background='Transparent'>
          <Border Height='4' CornerRadius='2' Background='#34FFFFFF' VerticalAlignment='Center'/>
          <Track x:Name='PART_Track' VerticalAlignment='Center'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Height='4' CornerRadius='2,0,0,2' Background='#B87CE0FF' VerticalAlignment='Center'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='Slider.IncreaseLarge' Focusable='False'>
                <RepeatButton.Template>
                  <ControlTemplate TargetType='RepeatButton'>
                    <Border Background='Transparent' Height='18'/>
                  </ControlTemplate>
                </RepeatButton.Template>
              </RepeatButton>
            </Track.IncreaseRepeatButton>
            <Track.Thumb>
              <Thumb Cursor='Hand'>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Grid Width='18' Height='18'>
                      <Ellipse x:Name='glow' Width='18' Height='18' Fill='#309DE8FF' Opacity='0'/>
                      <Ellipse x:Name='dot' Width='14' Height='14' Fill='#FFF7FBFF' Stroke='#CC9DE8FF' StrokeThickness='1.5'/>
                    </Grid>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='glow' Property='Opacity' Value='1'/>
                      </Trigger>
                      <Trigger Property='IsDragging' Value='True'>
                        <Setter TargetName='glow' Property='Opacity' Value='1'/>
                        <Setter TargetName='dot' Property='Width' Value='12'/>
                        <Setter TargetName='dot' Property='Height' Value='12'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");
        }
        return _glassSliderStyle;
    }

    public static Border MakeGlassButton(string label, Action onClick, bool primary, bool danger)
    {
        string bg = danger ? "#44FF6868" : (primary ? "#425EC0F8" : "#1CFFFFFF");
        string hover = danger ? "#5CFF6868" : (primary ? "#5872CCFF" : "#30FFFFFF");
        string fg = danger ? DangerText : White;
        string border = danger ? "#80FFAAA5" : (primary ? "#90B8EAFF" : "#38FFFFFF");

        var t = new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            Foreground = B(fg),
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var b = new Border
        {
            Child = t,
            Background = B(bg),
            BorderBrush = B(border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 7, 14, 7),
            Cursor = Cursors.Hand
        };
        b.MouseEnter += delegate { b.Background = B(hover); };
        b.MouseLeave += delegate { b.Background = B(bg); };
        b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
        {
            e.Handled = true;
            onClick();
        };
        return b;
    }

    public static bool ShowGlassDialog(Window owner, string title, string message, string okLabel, string cancelLabel, bool danger, int transparency)
    {
        var dlg = new Window
        {
            Width = 370,
            SizeToContent = SizeToContent.Height,
            Title = title,
            ShowInTaskbar = false,
            Topmost = (owner == null || owner.Topmost)
        };
        if (owner != null && owner.IsVisible)
        {
            dlg.Owner = owner;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        var tint = new SolidColorBrush(Color.FromRgb(24, 36, 56))
        {
            Opacity = Math.Max(0.45, ClampTintOpacity(transparency))
        };
        var outer = new Border { Padding = new Thickness(22, 18, 22, 18) };
        SetupGlassWindow(dlg, outer, tint);

        var stack = new StackPanel();
        var head = new TextBlock
        {
            Text = title,
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = B(White),
            TextWrapping = TextWrapping.Wrap,
            Background = Brushes.Transparent
        };
        head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) dlg.DragMove();
        };
        stack.Children.Add(head);

        var msg = new TextBlock
        {
            Text = message,
            FontSize = 12.5,
            Foreground = B(Muted),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 19,
            Margin = new Thickness(0, 8, 0, 20)
        };
        stack.Children.Add(msg);

        var btns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        if (!string.IsNullOrEmpty(cancelLabel))
        {
            var cancel = MakeGlassButton(cancelLabel, delegate { dlg.DialogResult = false; }, false, false);
            btns.Children.Add(cancel);
        }
        var ok = MakeGlassButton(okLabel, delegate { dlg.DialogResult = true; }, !danger, danger);
        if (!string.IsNullOrEmpty(cancelLabel)) ok.Margin = new Thickness(10, 0, 0, 0);
        btns.Children.Add(ok);
        stack.Children.Add(btns);

        outer.Child = stack;
        dlg.Content = outer;
        dlg.PreviewKeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; dlg.DialogResult = false; }
            else if (e.Key == Key.Enter) { e.Handled = true; dlg.DialogResult = true; }
        };
        return dlg.ShowDialog() == true;
    }
}

public class PropertiesWindow : Window, System.Windows.Forms.IWin32Window
{
    private const string Accent = LiquidTheme.Accent;
    private const string White = LiquidTheme.White;
    private const string Muted = LiquidTheme.Muted;
    private const string DangerText = LiquidTheme.DangerText;

    private readonly LumenSettings _settings;
    private readonly string _root;
    private readonly Action _onChanged;
    private readonly Action _onExit;
    private readonly Func<string> _statusProvider;

    private readonly List<Border> _navButtons = new List<Border>();
    private readonly StackPanel _content = new StackPanel();
    private readonly ScrollViewer _scroll;
    private readonly SolidColorBrush _windowTint;
    private readonly Border _outer;
    private int _activeCategory;

    private static SolidColorBrush B(string hex) { return LiquidTheme.B(hex); }
    private static LinearGradientBrush Rim() { return LiquidTheme.Rim(); }
    private static double ClampTintOpacity(int transparency) { return LiquidTheme.ClampTintOpacity(transparency); }

    private static Brush CardFill()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(.10, 0), EndPoint = new Point(.90, 1) };
        string[] colors = { "#22F1F8FF", "#0CEAF6FF", "#09102436", "#1677A1DB" };
        double[] pos = { 0, .28, .68, 1 };
        for (int i = 0; i < 4; i++) b.GradientStops.Add(new GradientStop(B(colors[i]).Color, pos[i]));
        b.Freeze();
        return b;
    }

    private static Brush CardRim()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(.04, 0), EndPoint = new Point(.95, 1) };
        string[] colors = { "#88FFFFFF", "#2C95DDFF", "#18FFFFFF", "#5ED9FAFF" };
        double[] pos = { 0, .30, .70, 1 };
        for (int i = 0; i < 4; i++) b.GradientStops.Add(new GradientStop(B(colors[i]).Color, pos[i]));
        b.Freeze();
        return b;
    }

    private static TextBlock Txt(string text, double size, string color, bool bold)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = GlassInk.For(color),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
    }

    public PropertiesWindow(
        LumenSettings settings,
        string root,
        Action onChanged,
        Action onExit,
        Func<string> statusProvider)
    {
        _settings = settings; GlassInk.Apply(settings);
        _root = root;
        saveGlass.Tick+=delegate{FlushGlass();};
        Closed+=delegate{FlushGlass();};
        _onChanged = onChanged;
        _onExit = onExit;
        _statusProvider = statusProvider;

        Title = "START 属性";
        var appIcon = LiquidTheme.LoadExeIcon();
        if (appIcon != null) Icon = appIcon;
        Width = 760;
        Height = 540;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Topmost = false;
        AllowsTransparency = false;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });

        _windowTint = new SolidColorBrush(Lumen.GlassColor(_settings))
        {
            Opacity = ClampTintOpacity(_settings.Transparency)
        };
        _outer = new Border();
        LiquidTheme.SetupGlassWindow(this, _outer, _windowTint);

        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left navigation rail (translucent glass panel)
        var rail = new Border
        {
            Background = B("#180B182A"),
            BorderBrush = B("#26FFFFFF"),
            BorderThickness = new Thickness(0, 0, 1, 0),
            CornerRadius = new CornerRadius(9, 0, 0, 9)
        };
        var railStack = new StackPanel { Margin = new Thickness(12, 18, 12, 16) };
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(10, 0, 0, 20),
            Background = Brushes.Transparent,
            Cursor = Cursors.Arrow
        };
        brand.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
        };
        var brandIcon = LiquidTheme.CreateBrandStarIcon(18);
        brandIcon.Margin = new Thickness(0, 0, 8, 0);
        brandIcon.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(brandIcon);
        var brandLabel = Txt("START 属性", 16, White, true);
        brandLabel.VerticalAlignment = VerticalAlignment.Center;
        brand.Children.Add(brandLabel);
        railStack.Children.Add(brand);

        string[] navTitles = new string[] { "开始菜单", "外观", "电源与账户", "关于与维护" };
        string[] navGlyphs = new string[] { "\uE80F", "\uE790", "\uE7E8", "\uE946" };

        for (int i = 0; i < navTitles.Length; i++)
        {
            int idx = i;
            var btn = CreateNavButton(navGlyphs[i], navTitles[i], delegate { SelectCategory(idx); });
            _navButtons.Add(btn);
            railStack.Children.Add(btn);
        }

        rail.Child = railStack;
        Grid.SetColumn(rail, 0);
        rootGrid.Children.Add(rail);

        // Right pane
        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Use sibling hit targets so pressing the close glyph never starts DragMove.
        var titleBar = new Grid();
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        var dragRegion = new Border { Background = Brushes.Transparent };
        dragRegion.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            e.Handled = true;
            DragMove();
        };
        titleBar.Children.Add(dragRegion);

        // Button handles mouse capture and cancels a press released outside the target.
        var closeBtn = new Button
        {
            Width = 34,
            Height = 28,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Cursor = Cursors.Hand,
            Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
                    <Border Background='{TemplateBinding Background}' CornerRadius='7'>
                        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                    </Border>
                </ControlTemplate>")
        };
        var closeGlyph = new TextBlock
        {
            Text = "\uE8BB",
            FontFamily = new FontFamily("Segoe Fluent Icons"),
            FontSize = 12,
            Foreground = GlassInk.For(Muted),
            IsHitTestVisible = false
        };
        closeBtn.Content = closeGlyph;
        System.Windows.Automation.AutomationProperties.SetName(closeBtn, "关闭属性窗口");
        closeBtn.MouseEnter += delegate { closeBtn.Background = B("#40FF6B6B"); closeGlyph.Foreground = GlassInk.For(White); };
        closeBtn.MouseLeave += delegate { closeBtn.Background = Brushes.Transparent; closeGlyph.Foreground = GlassInk.For(Muted); };
        closeBtn.Click += delegate { Close(); };
        Grid.SetColumn(closeBtn, 1);
        titleBar.Children.Add(closeBtn);
        Grid.SetRow(titleBar, 0);
        rightGrid.Children.Add(titleBar);

        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(24, 0, 18, 22)
        };
        try
        {
            var sbStyle = (Style)System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='ScrollBar'>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Width' Value='8'/>
  <Setter Property='MinWidth' Value='8'/>
  <Setter Property='Margin' Value='2,6,4,6'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent'>
          <Track x:Name='PART_Track' IsDirectionReversed='True' Focusable='False'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>
            </Track.DecreaseRepeatButton>
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='bar' CornerRadius='4' Background='#45FFFFFF' Margin='1,0,1,0'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='bar' Property='Background' Value='#75FFFFFF'/>
                      </Trigger>
                      <Trigger Property='IsDragging' Value='True'>
                        <Setter TargetName='bar' Property='Background' Value='#A0FFFFFF'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>
            </Track.IncreaseRepeatButton>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");
            _scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), sbStyle);
        }
        catch { }
        _scroll.Content = _content;
        Grid.SetRow(_scroll, 1);
        rightGrid.Children.Add(_scroll);

        Grid.SetColumn(rightGrid, 1);
        rootGrid.Children.Add(rightGrid);

        _outer.Child = rootGrid;
        Content = _outer;

        PreviewKeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };

        Activated += delegate {
            if (!Lumen.SuppressShellHooks && _activeCategory == 0 &&
                _settings.AutoStart != LumenShortcut.GetAutoStart()) SelectCategory(0);
        };
        SelectCategory(0);
    }

    private Border CreateNavButton(string glyph, string title, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var ico = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe Fluent Icons"),
            FontSize = 15,
            Width = 26,
            Foreground = GlassInk.For(Muted),
            VerticalAlignment = VerticalAlignment.Center
        };
        var lbl = Txt(title, 13, Muted, false);
        row.Children.Add(ico);
        row.Children.Add(lbl);

        var border = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent,
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 2, 0, 2),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand
        };
        border.MouseEnter += delegate
        {
            if (_navButtons.IndexOf(border) != _activeCategory)
                border.Background = B("#1AFFFFFF");
        };
        border.MouseLeave += delegate
        {
            if (_navButtons.IndexOf(border) != _activeCategory)
                border.Background = Brushes.Transparent;
        };
        border.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
        {
            e.Handled = true;
            onClick();
        };
        return border;
    }

    public int ActiveCategory { get { return _activeCategory; } }

    public void SelectCategory(int index)
    {
        if (index < 0 || index >= _navButtons.Count) return;
        _activeCategory = index;

        for (int i = 0; i < _navButtons.Count; i++)
        {
            bool active = (i == index);
            var b = _navButtons[i];
            b.Background = active ? B("#3482CEFF") : Brushes.Transparent;
            b.BorderBrush = active ? B("#78C8EEFF") : Brushes.Transparent;
            var sp = (StackPanel)b.Child;
            ((TextBlock)sp.Children[0]).Foreground = active ? GlassInk.For(Accent) : GlassInk.For(Muted);
            var lbl = (TextBlock)sp.Children[1];
            lbl.Foreground = active ? GlassInk.For(White) : GlassInk.For(Muted);
            lbl.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        _content.Children.Clear();
        _scroll.ScrollToTop();

        if (index == 0) BuildStartMenuPage();
        else if (index == 1) BuildAppearancePage();
        else if (index == 2) BuildPowerAccountPage();
        else BuildAboutPage();
    }

    private void NotifyChanged()
    {
        if (_onChanged != null) _onChanged();
    }

    private void AddPageHeader(string title, string subtitle)
    {
        var head = Txt(title, 20, White, true);
        head.Margin = new Thickness(0, 0, 0, 4);
        _content.Children.Add(head);
        var sub = Txt(subtitle, 12, Muted, false);
        sub.Margin = new Thickness(0, 0, 0, 14);
        _content.Children.Add(sub);
    }

    private Border MakeCard(string title, string desc, UIElement rightControl)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        left.Children.Add(Txt(title, 13, White, true));
        if (!string.IsNullOrEmpty(desc))
        {
            var d = Txt(desc, 11.5, Muted, false);
            d.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(d);
        }
        Grid.SetColumn(left, 0);
        g.Children.Add(left);

        if (rightControl != null)
        {
            var holder = new Border { Child = rightControl, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(holder, 1);
            g.Children.Add(holder);
        }

        var card = new Border
        {
            Child = g,
            Background = CardFill(),
            BorderBrush = CardRim(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(15, 12, 15, 12),
            Margin = new Thickness(0, 0, 0, 8)
        };
        return card;
    }

    private Border MakeToggle(bool initial, Action<bool> onToggle)
    {
        bool state = initial;
        var track = new Border
        {
            Width = 44,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Padding = new Thickness(2)
        };
        var thumb = new Ellipse
        {
            Width = 18,
            Height = 18,
            VerticalAlignment = VerticalAlignment.Center
        };
        track.Child = thumb;

        Action paint = delegate
        {
            track.Background = state ? B("#883FAFE8") : B("#2E0C1728");
            track.BorderBrush = state ? B("#CC9DE8FF") : B("#48FFFFFF");
            thumb.Fill = state ? B(White) : B(Muted);
            thumb.HorizontalAlignment = state ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        };
        paint();

        track.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
        {
            e.Handled = true;
            state = !state;
            paint();
            onToggle(state);
        };
        return track;
    }

    private Border MakeButton(string label, Action onClick, bool primary, bool danger)
    {
        var button=LiquidTheme.MakeGlassButton(label, onClick, primary, danger);
        ((TextBlock)button.Child).Foreground=GlassInk.For(danger?DangerText:White);
        return button;
    }

    private StackPanel MakePillSelector(string[] labels, string[] values, string current, Action<string> onSelect)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var pills = new List<Border>();

        Action<string> paint = delegate(string sel)
        {
            for (int i = 0; i < pills.Count; i++)
            {
                bool active = (values[i] == sel);
                var p = pills[i];
                p.Background = active ? B("#3E5EC0F8") : B("#16FFFFFF");
                p.BorderBrush = active ? B("#90B8EAFF") : B("#2CFFFFFF");
                var t = (TextBlock)p.Child;
                t.Foreground = active ? GlassInk.For(White) : GlassInk.For(Muted);
                t.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        };

        for (int i = 0; i < labels.Length; i++)
        {
            string val = values[i];
            var p = new Border
            {
                Child = Txt(labels[i], 12, Muted, false),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(11, 6, 11, 6),
                Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0),
                Cursor = Cursors.Hand
            };
            p.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                paint(val);
                onSelect(val);
            };
            pills.Add(p);
            panel.Children.Add(p);
        }

        paint(current);
        return panel;
    }

    private void AddToggleCard(string title, string desc, bool value, Action<bool> setter)
    {
        var toggle = MakeToggle(value, delegate(bool v)
        {
            setter(v);
            NotifyChanged();
        });
        var card = MakeCard(title, desc, toggle);
        _content.Children.Add(card);
    }

    private void BuildStartMenuPage()
    {
        AddPageHeader("开始菜单", "配置 START 与 Windows 开始菜单、快捷键及系统整合方式。");

        AddToggleCard(
            "接管 Win 键",
            "单按 Win 键切换 START；Win 组合键及 Shift + Win 保留原功能。",
            _settings.InterceptWinKey,
            delegate(bool v) { _settings.InterceptWinKey = v; });

        AddToggleCard(
            "接管任务栏开始按钮",
            "左键打开 START；右键仍打开 Win + X，Shift + 左键打开系统开始菜单。",
            _settings.InterceptStartButton,
            delegate(bool v) { _settings.InterceptStartButton = v; });

        AddToggleCard(
            "任务栏右键菜单集成「START 属性」",
            "右键点击任务栏空白处显示含「START 属性」的菜单；Shift + 右键打开原系统菜单。",
            _settings.HookTaskbarContextMenu,
            delegate(bool v) { _settings.HookTaskbarContextMenu = v; });

        AddToggleCard(
            "同步资源管理器「固定到开始菜单」",
            "自动同步在文件夹/应用中通过右键「固定到开始菜单」添加或取消的项目。",
            _settings.SyncWindowsStartPins,
            delegate(bool v) { _settings.SyncWindowsStartPins = v; });

        AddToggleCard(
            "全局快捷键",
            "优先注册 Ctrl + Alt + L，若被占用则自动回退到 Ctrl + Alt + Space。",
            _settings.EnableGlobalHotkey,
            delegate(bool v) { _settings.EnableGlobalHotkey = v; });

        AddToggleCard(
            "后台静默常驻",
            "关闭窗口后常驻内存，保持秒开与开始菜单接管可用。",
            _settings.ResidentInTray,
            delegate(bool v) { _settings.ResidentInTray = v; });

        AddToggleCard(
            "显示系统托盘图标",
            "默认关闭，像系统组件一样静默集成；右键任务栏空白处「START 属性」可随时打开设置。",
            _settings.ShowTrayIcon,
            delegate(bool v) { _settings.ShowTrayIcon = v; });

        AddToggleCard(
            "失去焦点时自动隐藏",
            "点击桌面或其他应用窗口时自动收起 START。",
            _settings.HideOnDeactivate,
            delegate(bool v) { _settings.HideOnDeactivate = v; });

        AddToggleCard(
            "启动应用后自动隐藏",
            "点击磁贴或应用列表启动软件后自动收起 START。",
            _settings.HideOnLaunch,
            delegate(bool v) { _settings.HideOnLaunch = v; });

        string exePath = Assembly.GetExecutingAssembly().Location;
        if (!Lumen.SuppressShellHooks) _settings.AutoStart = LumenShortcut.GetAutoStart();
        AddToggleCard(
            "开机自动启动",
            "登录 Windows 后在后台静默启动。",
            _settings.AutoStart,
            delegate(bool v)
            {
                if (LumenShortcut.SetAutoStart(v, exePath)) _settings.AutoStart = v;
                else SelectCategory(0);
            });

        bool hasShortcut = LumenShortcut.HasStartMenuShortcut();
        string desc = hasShortcut ? "已添加到系统开始菜单程序列表。" : "尚未创建开始菜单快捷方式。";
        Border actionBtn = null;
        actionBtn = MakeButton(hasShortcut ? "移除快捷方式" : "添加到开始菜单", delegate
        {
            try
            {
                if (LumenShortcut.HasStartMenuShortcut())
                    LumenShortcut.RemoveStartMenuShortcut();
                else
                    LumenShortcut.CreateStartMenuShortcut(exePath);
                SelectCategory(0);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "START");
            }
        }, !hasShortcut, false);
        _content.Children.Add(MakeCard("开始菜单快捷方式", desc, actionBtn));
    }


    IntPtr System.Windows.Forms.IWin32Window.Handle {get{return new WindowInteropHelper(this).Handle;}}
    internal Action PreviewGlass;
    private readonly System.Windows.Threading.DispatcherTimer saveGlass = new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(350)};
    private void FlushGlass()
    {
        if(!saveGlass.IsEnabled)return;
        saveGlass.Stop();
        _settings.Save(_root);
    }
    private void GlassRow(string title,int start,int initial,Action<int> set,Action refresh)
    {
        AddSliderRow(title,start,start+200,start+100,initial,"%",set,refresh);
    }

    private void AddSliderRow(string title,int start,int end,int reset,int initial,string suffix,Action<int> set,Action refresh)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var label=Txt(initial+suffix,12,Accent,true);
        label.Width=48;
        label.TextAlignment=TextAlignment.Center;
        var bar=new Slider{Style=LiquidTheme.GlassSliderStyle(),Minimum=start,Maximum=end,Value=initial,Width=170,IsSnapToTickEnabled=true,TickFrequency=1,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
        bar.ValueChanged+=delegate{
            int v=(int)Math.Round(bar.Value);
            label.Text=v+suffix;
            set(v);refresh();
        };
        row.Children.Add(bar);row.Children.Add(label);
        row.Children.Add(MakeButton("重置",delegate{bar.Value=reset;},false,false));
        _content.Children.Add(MakeCard(title,null,row));
    }

    private void BuildAppearancePage()
    {
        AddPageHeader("外观", "玻璃材质");
        var edge=Lumen.NewEdge();
        var surface=Lumen.NewSurface();
        var sample=new Border{CornerRadius=new CornerRadius(13),BorderThickness=new Thickness(1),Margin=new Thickness(0,0,0,8),Padding=new Thickness(14,10,14,10),Child=Txt("✧    START    /    磁贴预览",13,White,true),Background=surface,BorderBrush=edge};
        _content.Children.Add(sample);
        Action render=delegate{
            GlassInk.Apply(_settings);
            ((TextBlock)sample.Child).FontSize=_settings.GroupTitleFontSize;
            Lumen.Tune(_settings,edge,surface);
            _windowTint.Color=Lumen.GlassColor(_settings);
            if(PreviewGlass!=null)PreviewGlass();
        };
        render();
        Lumen.FollowLight(sample,surface,_settings.DynamicGlint);
        Action refresh=delegate{
            render();
            saveGlass.Stop();saveGlass.Start();
        };

        var textModes=MakePillSelector(new[]{"随底色","深色","浅色"},new[]{"Auto","Dark","Light"},_settings.TextMode,
            delegate(string mode){_settings.TextMode=mode;refresh();});
        _content.Children.Add(MakeCard("文字颜色","白色背景选深色，深色背景选浅色。",textModes));
        AddSliderRow("分组标题字号", LumenSettings.MinGroupTitleFontSize, LumenSettings.MaxGroupTitleFontSize,
            LumenSettings.DefaultGroupTitleFontSize, _settings.GroupTitleFontSize, "", v=>_settings.GroupTitleFontSize=v, refresh);
        AddToggleCard("保持开始菜单打开","调节时可拖开属性窗口。按 Win 键可手动收起。",_settings.KeepMenuOpen,delegate(bool v){_settings.KeepMenuOpen=v;});
        var palette=new StackPanel{Orientation=Orientation.Horizontal};
        var hex=new TextBox{Text=_settings.GlassBase,Width=79,FontFamily=new FontFamily("Consolas"),FontSize=13,Foreground=Brushes.White,CaretBrush=Brushes.White,Background=B("#AA10151E"),BorderBrush=B("#50FFFFFF"),Padding=new Thickness(6,4,2,4),VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,6,0)};
        var chips=new Dictionary<string,Border>();
        Action mark=delegate{
            foreach(var kv in chips)kv.Value.BorderBrush=B(kv.Key==_settings.GlassBase?"#FFFFFFFF":"#66FFFFFF");
        };
        foreach(string code in new[]{"#101115","#182438","#123B39","#413455","#552F40","#584033"}){
            string color=code;
            var chip=new Border{Background=B(color),Width=23,Height=23,CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(2),Margin=new Thickness(0,0,4,0),Cursor=Cursors.Hand,VerticalAlignment=VerticalAlignment.Center};
            chip.MouseLeftButtonUp+=delegate{hex.Text=color;};
            chips.Add(color,chip);palette.Children.Add(chip);
        }
        mark();
        hex.TextChanged+=delegate{
            string color=LumenSettings.ParseBase(hex.Text);
            hex.BorderBrush=B(color==null?"#FFFF937C":"#50FFFFFF");
            if(color==null||color==_settings.GlassBase)return;
            _settings.GlassBase=color;mark();refresh();
        };
        hex.LostKeyboardFocus+=delegate{hex.Text=_settings.GlassBase;};
        hex.KeyDown+=(sender,e)=>{if(e.Key==Key.Enter){hex.Text=_settings.GlassBase;hex.SelectAll();e.Handled=true;}};
        palette.Children.Add(hex);
        var pick=MakeButton("选色",delegate{
            using(var dlg=new System.Windows.Forms.ColorDialog()){
                dlg.FullOpen=true;
                dlg.Color=System.Drawing.ColorTranslator.FromHtml(_settings.GlassBase);
                if(dlg.ShowDialog(this)==System.Windows.Forms.DialogResult.OK)
                        hex.Text="#"+(dlg.Color.ToArgb()&0xFFFFFF).ToString("X6");

            }
        },false,false);
        pick.Margin=new Thickness(0,0,5,0);palette.Children.Add(pick);
        palette.Children.Add(MakeButton("重置",delegate{hex.Text=LumenSettings.DefaultBase;},false,false));
        _content.Children.Add(MakeCard("玻璃底色",null,palette));

        var opacityPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var valueLabel = Txt(_settings.Transparency + "%", 12.5, Accent, true);
        valueLabel.Width = 42;
        valueLabel.TextAlignment = TextAlignment.Right;
        valueLabel.Margin = new Thickness(0, 0, 10, 0);

        var slider = new Slider
        {
            Style = LiquidTheme.GlassSliderStyle(),
            Minimum = 20,
            Maximum = 90,
            Value = _settings.Transparency,
            Width = 170,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            IsMoveToPointEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        slider.ValueChanged += delegate
        {
            int v = (int)Math.Round(slider.Value);
            _settings.Transparency = v;
            _windowTint.Opacity = ClampTintOpacity(v);
            valueLabel.Text = v + "%";
            refresh();
        };

        var resetBtn = MakeButton("重置 57%", delegate { slider.Value = 57; }, false, false);
        opacityPanel.Children.Add(slider);
        opacityPanel.Children.Add(valueLabel);
        opacityPanel.Children.Add(resetBtn);
        _content.Children.Add(MakeCard("背景透明度", null, opacityPanel));
        GlassRow("色调   冷 → 暖",-100,_settings.GlassTone,v=>_settings.GlassTone=v,refresh);
        GlassRow("表面高光",0,_settings.GlassHighlight,v=>_settings.GlassHighlight=v,refresh);
        GlassRow("边缘亮度",0,_settings.GlassRim,v=>_settings.GlassRim=v,refresh);
        GlassRow("磁贴底色",0,_settings.GlassTile,v=>_settings.GlassTile=v,refresh);
        AddToggleCard("动态高光","分组和图片磁贴随指针泛光，亮度由表面高光调节。",_settings.DynamicGlint,delegate(bool v){
            _settings.DynamicGlint=v;
            SelectCategory(1);
        });

        var posSelector = MakePillSelector(
            new string[] { "居中", "靠左", "跟随开始按钮" },
            new string[] { "Center", "Left", "FollowStart" },
            _settings.WindowPosition,
            delegate(string val)
            {
                _settings.WindowPosition = val;
                NotifyChanged();
            });
        _content.Children.Add(MakeCard("窗口弹出位置", "从开始按钮唤出时，“跟随开始按钮”会自动对齐按钮上方。", posSelector));

        AddToggleCard(
            "显示顶部透明度滑块",
            "默认隐藏，保持顶部栏简洁。",
            _settings.ShowTopOpacity,
            delegate(bool v) { _settings.ShowTopOpacity = v; });

        AddToggleCard(
            "显示底部操作提示小字",
            "默认隐藏；临时操作反馈仍会在底部中央短暂提示。",
            _settings.ShowFooterHints,
            delegate(bool v) { _settings.ShowFooterHints = v; });

        AddToggleCard(
            "任务栏动态透明与液态玻璃",
            "桌面无最大化/全屏窗口时任务栏纯透明无边框；有最大化或全屏窗口时切换为磨砂液态玻璃，系统托盘同步液态玻璃。",
            _settings.DynamicTaskbarGlass,
            delegate(bool v) { _settings.DynamicTaskbarGlass = v; });
    }

    private void BuildPowerAccountPage()
    {
        AddPageHeader("电源与账户", "自定义左下角账户与右下角电源按钮的行为与菜单项。");

        var modeSelector = MakePillSelector(
            new string[] { "经典电源菜单", "操作前确认", "原生关机对话框" },
            new string[] { "Menu", "Confirm", "NativeDialog" },
            _settings.PowerMode,
            delegate(string val)
            {
                _settings.PowerMode = val;
                NotifyChanged();
            });
        _content.Children.Add(MakeCard("电源按钮模式", "“操作前确认”会在关机、重启或注销前弹出二次确认框。", modeSelector));

        AddToggleCard(
            "显示「睡眠」",
            "在电源菜单中显示睡眠选项。",
            _settings.ShowSleep,
            delegate(bool v) { _settings.ShowSleep = v; });

        AddToggleCard(
            "显示「休眠」",
            "在电源菜单中显示休眠选项。",
            _settings.ShowHibernate,
            delegate(bool v) { _settings.ShowHibernate = v; });

        AddToggleCard(
            "显示「锁定」",
            "在电源菜单中显示锁定屏幕选项。",
            _settings.ShowLock,
            delegate(bool v) { _settings.ShowLock = v; });

        AddToggleCard(
            "显示「注销」",
            "在电源菜单中显示注销当前用户选项。",
            _settings.ShowSignOut,
            delegate(bool v) { _settings.ShowSignOut = v; });

        var quickBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var powerSettingsBtn = MakeButton("Windows 电源设置", delegate { LumenPower.OpenUri("ms-settings:powersleep"); }, false, false);
        var acctSettingsBtn = MakeButton("Windows 账户设置", delegate { LumenPower.OpenUri("ms-settings:yourinfo"); }, false, false);
        acctSettingsBtn.Margin = new Thickness(8, 0, 0, 0);
        quickBtns.Children.Add(powerSettingsBtn);
        quickBtns.Children.Add(acctSettingsBtn);
        _content.Children.Add(MakeCard("系统设置入口", "直接跳转到 Windows 系统电源或账户页面。", quickBtns));
    }

    private void BuildAboutPage()
    {
        AddPageHeader("关于与维护", "查看运行状态、数据目录或快速恢复系统默认开始菜单。");

        string statusText = _statusProvider != null ? _statusProvider() : "运行中";
        _content.Children.Add(MakeCard("运行状态", statusText, null));

        var openDirBtn = MakeButton("打开数据目录", delegate
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _root + "\"") { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "START"); }
        }, false, false);
        _content.Children.Add(MakeCard("数据目录", _root, openDirBtn));

        var resetBtn = MakeButton("恢复默认属性", delegate
        {
            if (LiquidTheme.ShowGlassDialog(this, "恢复默认属性？", "将所有属性恢复为默认值。\n你的磁贴、分组与常用统计不会丢失。", "恢复默认", "取消", false, _settings.Transparency))
            {
                if (!LumenShortcut.SetAutoStart(false, Assembly.GetExecutingAssembly().Location)) return;
                _settings.ResetDefaults();
                GlassInk.Apply(_settings); _windowTint.Opacity = ClampTintOpacity(_settings.Transparency); _windowTint.Color=Lumen.GlassColor(_settings);

                NotifyChanged();
                SelectCategory(3);
            }
        }, false, false);
        _content.Children.Add(MakeCard("重置属性", "仅恢复本窗口中的配置项，保留磁贴与分组布局。", resetBtn));

        var restoreBtn = MakeButton("恢复原系统开始菜单", delegate
        {
            if (!LumenShortcut.SetAutoStart(false, Assembly.GetExecutingAssembly().Location)) return;
            _settings.DisableAllTakeover();

            NotifyChanged();
            LiquidTheme.ShowGlassDialog(this, "已恢复原系统开始菜单", "已关闭 Win 键接管、开始按钮接管、任务栏右键集成和开机自启。\nWindows 原版开始菜单已立即恢复。", "知道了", null, false, _settings.Transparency);
            SelectCategory(3);
        }, true, false);
        _content.Children.Add(MakeCard("恢复原系统开始菜单", "立即取消所有接管与开机自启，不卸载、不删除数据。", restoreBtn));

        var exitBtn = MakeButton("彻底退出 START", delegate
        {
            if (_onExit != null) _onExit();
        }, false, true);
        _content.Children.Add(MakeCard("退出程序", "卸载全局钩子并完全退出 START。", exitBtn));
    }
}





