using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yidu.Glass;

namespace GlassLab;

// Explicit developer test only. Compare marker colors in memory, never save desktop images.
internal static class GlassCheck
{
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc,int x,int y);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    public static int Run(Application app, string log)
    {
        File.WriteAllText(log,"Composition test"+Environment.NewLine);
        void Log(string line) => File.AppendAllText(log,line+Environment.NewLine);
        var marker = new Canvas { Background=Brushes.Black };
        for (int x=0;x<440;x+=8)
        {
            var bar = new Border { Background=Brushes.White, Width=4, Height=410 };
            Canvas.SetLeft(bar,x); marker.Children.Add(bar);
        }
        var field = new Border { Background=Brushes.Blue, Width=440, Height=85 };
        Canvas.SetTop(field,148); marker.Children.Add(field);
        var rect=SystemParameters.WorkArea;
        var bottom = new Window { WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, Width=440, Height=410,
            Left=rect.Left+60, Top=rect.Top+55, Content=marker, Topmost=true, ShowInTaskbar=false };
        var sheet = new Border { CornerRadius=new CornerRadius(20), Background=new SolidColorBrush(Color.FromArgb(15,255,255,255)) };
        var front = new Window { WindowStyle=WindowStyle.None, AllowsTransparency=true, Background=Brushes.Transparent,
            ResizeMode=ResizeMode.NoResize, Width=400,Height=200, Topmost=true, Content=sheet,
            Left=bottom.Left+20,Top=bottom.Top+20 };
        int code=1;
        bottom.Loaded += async (_,_) => {
            try
            {
                front.Show();
                await Task.Delay(300);
                using var layer = new GlassLayer(front,sheet);
                uint lastColor=0;
                double Sample(string name, Point? point=null)
                {
                    var pt = point ?? bottom.PointToScreen(new Point(90,75));
                    var swatch = bottom.PointToScreen(new Point(200,181));
                    var dc = GetDC(0);
                    try
                    {
                        var values=Enumerable.Range(0,20).Select(i=>(int)(GetPixel(dc,(int)pt.X+i,(int)pt.Y)&255)).ToArray();
                        var c = GetPixel(dc,(int)swatch.X,(int)swatch.Y);
                        lastColor=c;
                        Log($"{name} range={values.Min()}..{values.Max()} average={values.Average():F0} BGR={c:X6} focused={GetForegroundWindow()==new WindowInteropHelper(front).Handle} error={layer.Error}");
                        return values.Max()-values.Min();
                    }
                    finally { ReleaseDC(0,dc); }
                }
                double raw=Sample("raw");
                foreach (float sigma in new float[]{0,3,12,22})
                {
                    layer.Blur=sigma; layer.Saturation=sigma==0?1:1.4f;
                    layer.Update(); await Task.Delay(450); Sample($"sigma {sigma}");
                }
                bool wasBlue=(lastColor>>16)>200 && (lastColor&255)<60;
                field.Background=Brushes.Red;
                var other=new Window { Width=125,Height=60,Left=bottom.Left+470,Top=bottom.Top,Title="Focus" };
                other.Show(); other.Activate();
                await Task.Delay(550);
                double blurred=Sample("background");
                bool nowRed=(lastColor&255)>200 && (lastColor>>16)<60;
                other.Close();
                front.Hide();
                var lab=new LabWindow {Left=bottom.Left+10, Top=bottom.Top+10};
                lab.Show();
                await Task.Delay(300);
                bool compositionOk=true;
                for(int i=0;i<4;i++)
                {
                    ((RadioButton)lab.Options.Children[i]).IsChecked=true;
                    await Task.Delay(160);
                    Log($"preset {i+1} {lab.Hint.Text} {lab.ActualWidth:0}x{lab.ActualHeight:0}");
                    if(lab.Hint.Text.Contains("不可用")) throw new Exception("Preset unavailable");
                    if(i==0)
                    {
                        var pt = lab.Reading.PointToScreen(new Point(333,64));
                        var clear = Sample("clear preset",pt);
                        var clearColor=lastColor;
                        lab.Transparency.Value=0;
                        await Task.Delay(120);
                        var opaque = Sample("opaque",pt);
                        var opaqueColor=lastColor;
                        lab.Transparency.Value=100;
                        await Task.Delay(140);
                        var glass=Sample("zero tint, system blur",pt);
                        var glassColor=lastColor;
                        lab.Softness.Value=0;
                        await Task.Delay(170);
                        var transparent = Sample("transparent",pt);
                        var toolbar = Sample("transparent controls",lab.Controls.PointToScreen(new Point(180,6)));
                        if(opaque>10 || clear>60 || glass>60 || transparent<230 || toolbar<230 ||
                            (opaqueColor>>16)<=(clearColor>>16) || (clearColor>>16)<=(glassColor>>16) ||
                            lab.Chinese.Opacity!=1 || lab.LightTop.Opacity!=0)
                            throw new Exception("unexpected transparency range");
                        lab.Transparency.Value=90;
                        lab.Softness.Value=15;
                    }
                    if(i==1)
                    {
                        lab.Left+=14;
                        lab.Top+=12;
                        await Task.Delay(200);
                        var gap=Sample("clear gap",lab.Reading.PointToScreen(new Point(90,-6)));
                        // Blank padding to the right of the sample, outside any text glyphs.
                        var inside=Sample("moved glass",lab.Reading.PointToScreen(new Point(333,64)));
                        compositionOk=gap>180 && inside<60;
                    }
                    if(i==1 || i==2)
                    {
                        var bitmap=new RenderTargetBitmap((int)lab.ActualWidth,(int)Math.Ceiling(lab.ActualHeight),96,96,PixelFormats.Pbgra32);
                        bitmap.Render(lab.Body);
                        var encoder=new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var file=File.Create(Path.ChangeExtension(log,$"{i}.png"));
                        encoder.Save(file);
                    }
                }
                lab.Fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                lab.Disclosure.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(180);
                Log($"compact height={lab.ActualHeight}");
                if(raw>150 && blurred<60 && wasBlue && nowRed && compositionOk && layer.Error==null &&
                    !lab.Panel.IsVisible && !lab.Notes.IsVisible) code=0;
                lab.Close();
            }
            catch(Exception e) { Log(e.ToString()); }
            finally { front.Close(); app.Shutdown(code); }
        };
        return app.Run(bottom);
    }
}
