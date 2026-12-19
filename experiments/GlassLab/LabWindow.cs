using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Yidu.Glass;

namespace GlassLab;

internal sealed partial class LabWindow : Window
{
    private record Preset(string Title, int Softness, int Transparency, string Base, float Saturation);
    private static readonly Preset[] Materials =
    [
        new("清透", 15, 90, "#D9F4FF", 1.3f),
        new("柔雾", 80, 72, "#F0EEFF", 1.18f),
        new("夜澜", 64, 68, "#0D1938", 1.45f),
        new("对照", 0, 26, "#EDF1FC", 1)
    ];
    private record Sentence(string Chinese, string Japanese, string Pattern, string Explain, string Example);
    private static readonly Sentence[] Samples =
    [
        new("你看，已经能看到海了。","ほら、海が見えてきたね。","～てくる",
            "「見えてきた」表示变化逐渐显现。这里指海面慢慢进入视野。","空が明るくなってきた。　天渐渐亮了。"),
        new("我们在下一站下车吧？","次の駅で降りようか。","意向形 ＋ か",
            "「降りようか」带有商量的语气，邀请对方一起下车。","少し休もうか。　我们休息一下吧？"),
        new("看来要下雨了，带把伞吧。","雨が降りそうだから、傘を持っていこう。","～そうだ",
            "动词连用形接「そうだ」，表示根据眼前的迹象推测即将发生的事。","花が咲きそうだ。　花快开了。")
    ];
    private readonly Preset[] _values = (Preset[])Materials.Clone();
    private GlassLayer? _layer;
    private int _index, _sample;
    private bool _changing, _pending, _compact, _expanded = true;
    private readonly RadialGradientBrush _shine = new()
    {
        RadiusX = .58, RadiusY = .75, Center = new Point(.14,0), GradientOrigin = new Point(.14,0),
        GradientStops = { new GradientStop(Color.FromArgb(77,255,255,255),0),new GradientStop(Colors.Transparent,1) }
    };

    public LabWindow()
    {
        InitializeComponent();
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, work.Width);
        Left = work.Right - Width - 26;
        Top = work.Top + Math.Max(0,(work.Height-566)/2);
        _compact = work.Height < 595;
        _expanded = work.Height >= 410;
        LightTop.Background = LightBottom.Background = _shine;
        SourceInitialized += (_,_) => _layer = new GlassLayer(this,Controls,Reading);
        Loaded += (_,_) => QueueGlass();
        DpiChanged += (_,_) => QueueGlass();
        Body.SizeChanged += (_,_) => QueueGlass();
        ((RadioButton)Options.Children[_index]).IsChecked = true;
        DisplaySample();
        SetCompact();
    }

    private void Choose(object sender, RoutedEventArgs args)
    {
        _index = Options.Children.IndexOf((RadioButton)sender);
        LoadPreset();
    }

    private void LoadPreset()
    {
        _changing = true;
        var p = _values[_index];
        Softness.IsEnabled = _index != 3;
        Softness.Opacity = Softness.IsEnabled ? 1 : .4;
        Softness.Value = p.Softness;
        Transparency.Value = p.Transparency;
        _changing = false;
        bool dark = _index == 2;
        void Set(string key, string day, string night) =>
            Resources[key] = new SolidColorBrush(Parse(dark ? night : day));
        Set("Ink","#131D36","#FAFBFF");
        Set("Muted","#34405B","#D8E4FF");
        Set("Accent","#3D38A2","#C0D1FF");
        Set("Active","#CEFFFFFF","#5F748CBD");
        Set("Edge","#A4FFFFFF","#4ACFDFFF");
        Set("TrackColor","#36263757","#50D4DFFF");
        Pin.Background = Topmost ? (Brush)Resources["Active"] : Brushes.Transparent;
        TitleTag.Text = _compact ? p.Title : "玻璃实验室";
        ApplyLook();
    }

    private static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);

    private void Adjust(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_changing || !IsInitialized) return;
        _values[_index] = _values[_index] with { Softness=(int)Softness.Value, Transparency=(int)Transparency.Value };
        ApplyLook();
    }

    private void ApplyLook()
    {
        var p = _values[_index];
        BlurValue.Text = _index == 3 ? "关闭" : p.Softness + "%";
        TransparencyValue.Text = p.Transparency + "%";
        var color = Parse(p.Base);
        double density = (100-p.Transparency)/100.0;
        // Fade the overlapping control and highlight layers too, without fading the text.
        double strength = Math.Min(1,density/.5);
        Resources["Wash"] = new SolidColorBrush(_index==2 ? Parse("#35263858") : Parse("#4CFFFFFF"))
            { Opacity = strength };
        Brush Fill(bool toolbar)
        {
            // One alpha step keeps the clear panel draggable on layered Windows.
            double alpha = density + (toolbar ? strength*(1-density)*.16 : 0);
            if (_index==3) return new SolidColorBrush(color) { Opacity=Math.Max(1d/255,alpha) };
            double edge = (1-alpha)*strength;
            Color Stop(double a) => Color.FromArgb((byte)Math.Clamp(Math.Round(a*255),1,255), color.R,color.G,color.B);
            return new LinearGradientBrush {
                StartPoint=new Point(0,0),EndPoint=new Point(.88,1),
                GradientStops={ new GradientStop(Stop(alpha + edge*.12),0),
                    new GradientStop(Stop(alpha),.48),new GradientStop(Stop(alpha+edge*.06),1) }
            };
        }
        Controls.Background=Fill(true);
        Reading.Background=Fill(false);
        LightTop.Opacity=LightBottom.Opacity=strength * (_index switch { 3=>0,2=>.37,1=>.72,_=>1 });
        QueueGlass();
    }

    private void QueueGlass()
    {
        if (_layer==null || _pending) return;
        _pending=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _pending=false;
            var p = _values[_index];
            _layer.Enabled = _index!=3 && p.Softness>0;
            // HostBackdrop is already blurred. Zero bypasses it entirely.
            _layer.Blur = MathF.Round(p.Softness * p.Softness * .0025f);
            _layer.Saturation = p.Saturation;
            _layer.Update();
            Hint.Text = _layer.Error ?? (_index==3 ? "普通半透明 · 无背景模糊" : "1 – 4 切换材质　·　M 精简");
            if (_layer.Error != null) TitleTag.Text = "模糊不可用";
        });
    }

    private void DisplaySample()
    {
        var row=Samples[_sample];
        Chinese.Text=row.Chinese;
        Japanese.Text=row.Japanese;
        Pattern.Text=row.Pattern;
        Explain.Text=row.Explain;
        Example.Text=row.Example;
        Counter.Text=$"{_sample+1:D2} / {Samples.Length:D2}";
        Arrow.Text=_expanded ? "\uE70E" : "\uE70D";
        Notes.Visibility=_expanded ? Visibility.Visible : Visibility.Collapsed;
        QueueGlass();
    }

    private void SetCompact()
    {
        Panel.Visibility=_compact ? Visibility.Collapsed : Visibility.Visible;
        Fold.Content=_compact ? "调节" : "精简";
        TitleTag.Text=_compact ? _values[_index].Title : "玻璃实验室";
        QueueGlass();
    }

    private void FollowLight(object sender, MouseEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var x = e.GetPosition(this).X / ActualWidth;
        _shine.Center = _shine.GradientOrigin = new Point(x,0);
    }
    private void KeyInput(object sender, KeyEventArgs e)
    {
        int id = e.Key switch
        {
            >= Key.D1 and <= Key.D4 => e.Key-Key.D1,
            >= Key.NumPad1 and <= Key.NumPad4 => e.Key-Key.NumPad1,
            _ => -1
        };
        if (id>=0) ((RadioButton)Options.Children[id]).IsChecked=true;
        else if (e.Key==Key.Escape) Close();
        else if (e.Key==Key.M) Compact(sender,e);
        else return;
        e.Handled=true;
    }
    private void DragPanel(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton==MouseButtonState.Pressed) DragMove();
    }
    private void Previous(object sender, RoutedEventArgs e) { _sample=(_sample+Samples.Length-1)%Samples.Length; DisplaySample(); }
    private void Next(object sender, RoutedEventArgs e) { _sample=(_sample+1)%Samples.Length; DisplaySample(); }
    private void ToggleNotes(object sender, RoutedEventArgs e) { _expanded=!_expanded; DisplaySample(); }
    private void Compact(object sender, RoutedEventArgs e) { _compact=!_compact; SetCompact(); }
    private void Reset(object sender, RoutedEventArgs e) { _values[_index]=Materials[_index]; LoadPreset(); }
    private void TogglePin(object sender, RoutedEventArgs e)
    {
        Topmost=!Topmost;
        Pin.Background=Topmost ? (Brush)Resources["Active"] : Brushes.Transparent;
        Pin.ToolTip=Topmost ? "取消置顶" : "窗口置顶";
        QueueGlass();
    }
    private void Minimize(object sender, RoutedEventArgs e) => WindowState=WindowState.Minimized;
    private void Exit(object sender, RoutedEventArgs e) => Close();
}
