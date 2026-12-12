using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using D=System.Drawing;

// Run on a real Windows desktop. Only drag inside the test's known foreground windows.
// The default run never copies. Only -TestClipboard replaces the clipboard with sample text.
public static class ScreenshotFixture {
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags S = BindingFlags.NonPublic | BindingFlags.Static;
    static Application app;
    static Type type, pixels;
    static Window sample;
    static string problem, preview;
    static bool testClipboard;
    static uint sequence;
    static D.Point original;
    static D.Rectangle region;
    [DllImport("user32")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32")] static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32")] static extern bool CloseClipboard();
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern IntPtr WindowFromPhysicalPoint(D.Point p);
    [DllImport("user32")] static extern bool SetPhysicalCursorPos(int x,int y);
    [DllImport("user32")] static extern void mouse_event(uint f, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    static object Field(string key) {return type.GetField(key,F).GetValue(app);}
    static void Set(string key,object value) {type.GetField(key,F).SetValue(app,value);}
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static object Call(string method){return type.GetMethod(method,F).Invoke(app,null);}
    static bool Focused(Window w) {return w!=null && w.IsVisible && GetForegroundWindow()==new WindowInteropHelper(w).Handle;}
    static D.Rectangle Bounds(Window w){
        return (D.Rectangle)pixels.GetMethod("CardRectangle",S).Invoke(null,new object[]{new WindowInteropHelper(w).Handle});
    }
    static D.Point Cursor() {return (D.Point)pixels.GetMethod("CursorPosition",S).Invoke(null,null);}
    static void Key(byte code,bool up){keybd_event(code,0,up?2u:0u,UIntPtr.Zero);}
    static void Tap(string key){((Button)Field(key)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));}
    static async Task Wait(Func<bool> ready,string why,int timeout=5000) {
        var sw=Stopwatch.StartNew();
        while(!ready()){
            if(sw.ElapsedMilliseconds>timeout)throw new Exception("Timeout: "+why);
            await Task.Delay(30);
        }
    }
    // A second thread holds the clipboard without touching its contents.
    sealed class BusyClipboard : IDisposable {
        readonly ManualResetEvent acquired=new ManualResetEvent(false), release=new ManualResetEvent(false);
        readonly Thread thread;
        bool opened;
        public BusyClipboard() {
            thread=new Thread(()=>{
                opened=OpenClipboard(IntPtr.Zero);
                acquired.Set();
                if(!opened)return;
                try {release.WaitOne(5000);} finally {CloseClipboard();}
            });
            thread.IsBackground=true;
            thread.Start();
            if(!acquired.WaitOne(1500) || !opened){Dispose();throw new Exception("cannot create test clipboard contention");}
        }
        public void Dispose(){
            release.Set();thread.Join();acquired.Dispose();release.Dispose();
        }
    }
    static string Label(string name){return (string)((Button)Field(name)).Content;}
    static async Task CheckPaste(string button,string expected){
        await Wait(()=>Label(button)=="已复制","copy feedback on "+button,3500);
        uint after=GetClipboardSequenceNumber();
        Check(sequence!=after && GetClipboardOwner()==((HwndSource)Field("sink")).Handle,"clipboard is not owned by this test");
        using(var editor=new System.Windows.Forms.TextBox {Multiline=true}){
            editor.CreateControl();
            editor.Paste();
            Check(editor.Text==expected.Replace("\r\n","\n").Replace("\n","\r\n"),"pasted text mismatch on "+button);
        }
        Check(GetClipboardSequenceNumber()==after,"unexpected clipboard change during paste");
        sequence=after;
    }
    static async Task CheckCopyActions(string source,string answer){
        Tap("copySource");await CheckPaste("copySource",source);
        Tap("copy");await CheckPaste("copy",answer);
        Check(Label("copySource")=="复制原文","old success marker survived the next click");
        Console.WriteLine("PASS real paste of recognized source and translated answer");
        using(new BusyClipboard()){
            var elapsed=Stopwatch.StartNew();
            Tap("copySource");
            Check(elapsed.ElapsedMilliseconds<300 && Label("copySource")=="重试中…","clipboard busy blocked the UI");
            await Task.Delay(260);
        }
        await CheckPaste("copySource",source);
        using(new BusyClipboard()){
            Tap("copySource");Tap("copy");
            await Task.Delay(130);
        }
        await CheckPaste("copy",answer);
        await Task.Delay(300);
        Check(sequence==GetClipboardSequenceNumber(),"stale copy overwrote newer click");
        using(new BusyClipboard()){
            Tap("copySource");
            await Wait(()=>Label("copySource")=="剪贴板忙","bounded retry",4000);
        }
        Check(sequence==GetClipboardSequenceNumber(),"busy clipboard unexpectedly changed");
        Tap("copySource");await CheckPaste("copySource",source);
        Console.WriteLine("PASS temporary lock, last click wins, timeout, manual retry");
    }
    static async Task<Window> Begin(bool useKey) {
        sample.Activate();
        await Task.Delay(80);
        if(useKey || !Focused(sample)) {
            // Windows can deny a foreground request. Click only our own visible blank margin.
            var handle=new WindowInteropHelper(sample).Handle;
            var p=region.Location;
            Check(Bounds(sample).Contains(region) && WindowFromPhysicalPoint(p)==handle,"test surface obstructed");
            Check(SetPhysicalCursorPos(p.X,p.Y),"position to focus sample");
            await Task.Delay(80);
            Check(Cursor()==p && WindowFromPhysicalPoint(p)==handle,"sample not at cursor");
            mouse_event(2,0,0,0,UIntPtr.Zero);
            mouse_event(4,0,0,0,UIntPtr.Zero);
            // Finish the activation click before sending the shortcut to the UI thread.
            await Task.Delay(240);
        }
        await Wait(()=>Focused(sample),"focus test window");
        Check(Bounds(sample).Contains(region) && WindowFromPhysicalPoint(region.Location)==new WindowInteropHelper(sample).Handle &&
            WindowFromPhysicalPoint(new D.Point(region.Right,region.Bottom))==new WindowInteropHelper(sample).Handle,"sample moved");
        if(useKey){
            Check(((bool[])Field("actionRegistered"))[2],"Ctrl+Shift+J unavailable");
            Key(17,false);Key(16,false);Key(74,false);Key(74,true);Key(16,true);Key(17,true);
        } else Call("BeginScreenshot");
        await Wait(()=>Field("picker")!=null && Focused((Window)Field("picker")),"focus overlay");
        var overlay=(Window)Field("picker");
        await Task.Delay(140);
        Check(overlay.IsVisible && Focused(overlay) && Field("picker")==overlay,"picker lost focus before drag");
        var desk=(D.Rectangle)pixels.GetMethod("Desktop",S).Invoke(null,null);
        Check(desk==Bounds(overlay),"Overlay bounds: "+Bounds(overlay)+" desktop: "+desk);
        var canvas=(Canvas)overlay.Content;
        Check(canvas.ActualWidth>100 && canvas.ActualHeight>100,"empty dimmer");
        var hint=(TextBlock)((Border)canvas.Children[2]).Child;
        Check(hint.IsVisible && hint.Text.Contains("Esc"),"missing drag hint");
        return overlay;
    }
    static async Task Drag(Window w,bool reverse) {
        var a=new D.Point(region.Left,region.Top);
        var b=new D.Point(region.Right,region.Bottom);
        if(reverse){var temp=a;a=b;b=temp;}
        Check(Focused(w),"focus before drag");
        Check(SetPhysicalCursorPos(a.X,a.Y),"pointer start");
        await Task.Delay(60);
        Check(Cursor()==a && Focused(w),"pointer moved before drag");
        mouse_event(2,0,0,0,UIntPtr.Zero);
        try {
            await Wait(()=>w.IsMouseCaptured,"left mouse capture",900);
            Check(SetPhysicalCursorPos(b.X,b.Y),"pointer end");
            await Task.Delay(130);
            Check(w.IsMouseCaptured && Focused(w) && Bounds(sample).Contains(region),"drag left test window");
            Check(Cursor()==b,"pointer moved during drag");
            var canvas=(Canvas)w.Content;
            var mask=((System.Windows.Shapes.Path)canvas.Children[0]).Data;
            var box=((CombinedGeometry)mask).Geometry2.Bounds;
            Check(canvas.Children[1].IsVisible && Math.Abs(box.Width*Bounds(w).Width/canvas.ActualWidth-region.Width)<1 &&
                  Math.Abs(box.Height*Bounds(w).Height/canvas.ActualHeight-region.Height)<1 &&
                  !mask.FillContains(new Point(box.X+box.Width/2,box.Y+box.Height/2)) && mask.FillContains(new Point(5,5)),
                  "selection outline and mask");
            Check(((TextBlock)((Border)canvas.Children[2]).Child).Text.StartsWith(region.Width+" × "+region.Height+" px"),"selection dimensions");
        } finally {mouse_event(4,0,0,0,UIntPtr.Zero);}
    }
    static void RenderCard(Window w) {
        if(String.IsNullOrEmpty(preview)) return;
        w.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth),(int)Math.Ceiling(w.ActualHeight),96,96,PixelFormats.Pbgra32);
        bmp.Render(w);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var file=File.Create(preview))enc.Save(file);
    }
    static async Task Scenario() {
        var text=new TextBlock {Text="The library will open tomorrow morning.",
            FontSize=22, FontFamily=new FontFamily("Segoe UI"),Foreground=Brushes.Black,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var grid=new Grid {Background=Brushes.White};
        grid.Children.Add(text);
        grid.Children.Add(new TextBlock{Text="NOT IN THE SELECTION",FontSize=16,
            Margin=new Thickness(15,10,0,0),VerticalAlignment=VerticalAlignment.Top});
        sample=new Window {Title="Glossa test · generated text", WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize,
            Width=600,Height=200, WindowStartupLocation=WindowStartupLocation.CenterScreen,
            ShowInTaskbar=false, Topmost=true, Content=grid};
        sample.Show();
        await Task.Delay(320);
        var bounds=Bounds(sample);
        region=new D.Rectangle(bounds.X+bounds.Width/16,bounds.Y+bounds.Height/3,
                               7*bounds.Width/8,bounds.Height/3);
        sequence=GetClipboardSequenceNumber();
        var sw=Stopwatch.StartNew();
        var overlay=await Begin(true);
        Console.WriteLine("Desktop: "+Bounds(overlay)+"; test region: "+region);
        await Drag(overlay,true);
        sw.Restart();
        await Wait(()=>Field("answer")!=null || (Field("card")!=null && ((Window)Field("card")).IsVisible &&
            !((bool)Field("spinning")) && (Field("source")==null || ((Button)Field("retry")).IsVisible)),
            "translation answer",60000);
        var card=(Window)Field("card");
        var source=(string)Field("source");
        var answer=(string)Field("answer");
        Console.WriteLine("Result in "+sw.ElapsedMilliseconds+" ms: "+source+" -> "+((TextBlock)Field("body")).Text);
        Check((D.Rectangle)Field("screenshotBounds")==region,"incorrect capture rectangle");
        Check(source==text.Text && answer!=null && answer.Contains("图书馆"),"screen OCR or translation mismatch");
        Check(card.IsVisible && !Bounds(card).IntersectsWith(region),"card overlaps captured text");
        Check(!((Expander)Field("sourcePanel")).IsExpanded && ((Button)Field("copySource")).IsVisible,"source not collapsed or missing action");
        Check(sequence==GetClipboardSequenceNumber(),"clipboard changed before click");
        ((Expander)Field("sourcePanel")).IsExpanded=true;
        await Task.Delay(180);
        Check(((TextBlock)Field("sourceText")).Text==source && ((TextBlock)Field("sourceText")).IsVisible,"original hidden or wrong");
        Check(!Bounds(card).IntersectsWith(region),"expanded card overlaps test region");
        RenderCard(card);
        Console.WriteLine("PASS global shortcut, mask, size, reverse drag, only selected text, card placement and expander");
        if(testClipboard)await CheckCopyActions(source,answer);
        Check(((Button)Field("more")).IsVisible && !((Button)Field("retry")).IsVisible,"secondary actions should start closed");
        Tap("more");
        card.UpdateLayout();
        Check(((Button)Field("retry")).IsVisible && (string)((Button)Field("retry")).Content=="重新翻译","retranslate action");
        var first=Field("current");
        text.Text=""; // Retranslate the recognized source, not another screenshot.
        Tap("retry");
        await Wait(()=>Field("answer")!=null,"retranslate",60000);
        Check(Field("current")!=first && (string)Field("source")==source && (string)Field("answer")==answer,"original lost");
        Console.WriteLine("PASS retranslate without recapture");
        if(testClipboard){
            using(new BusyClipboard()){
                Tap("copy");
                Call("Dismiss");
            }
            await Task.Delay(180);
            Check(sequence==GetClipboardSequenceNumber(),"dismissed copy changed clipboard");
        } else Call("Dismiss");
        Check(card.Width==350 && ((Expander)Field("sourcePanel")).Visibility==Visibility.Collapsed &&
              ((TextBlock)Field("sourceText")).Text=="","screenshot state leaked");
        Set("source","The library will open tomorrow morning.");
        Set("target","中文");
        Call("RunTranslation");
        await Wait(()=>Field("answer")!=null,"regular translation after screenshot",60000);
        Check((string)((Button)Field("copy")).Content=="复制" && !((Button)Field("copySource")).IsVisible &&
              !((Button)Field("retry")).IsVisible && !((Expander)Field("sourcePanel")).IsVisible &&
              ((string)Field("answer")).Contains("图书馆"),"regular translation inherited screenshot controls");
        if(testClipboard){
            Tap("copy");await CheckPaste("copy",(string)Field("answer"));
            Console.WriteLine("PASS dismissed retry cancelled, regular translation pasted");
        }
        Call("Dismiss");
        Console.WriteLine("PASS regular translation after screenshot");
        overlay=await Begin(false);
        Check(Focused(overlay),"escape focus");
        Key(27,false);Key(27,true);
        await Wait(()=>Field("picker")==null,"escape");
        Check(!card.IsVisible && Field("source")==null,"escape retained text");
        overlay=await Begin(false);
        SetPhysicalCursorPos(region.Left,region.Top);
        await Task.Delay(80);
        Check(Focused(overlay),"right click focus");
        mouse_event(8,0,0,0,UIntPtr.Zero);mouse_event(16,0,0,0,UIntPtr.Zero);
        await Wait(()=>Field("picker")==null,"right-click");
        Check(!card.IsVisible,"right-click started OCR");
        overlay=await Begin(false);
        Call("BeginScreenshot");
        await Wait(()=>Field("picker")==null,"toggle off");
        Check(!card.IsVisible && !overlay.IsVisible,"second trigger kept the overlay");
        Console.WriteLine("PASS Esc, right click and second trigger");
        await Task.Delay(80);
        await Drag(await Begin(false),false);
        await Wait(()=>((Button)Field("reselect")).IsVisible,"blank area");
        Check(Field("source")==null && ((TextBlock)Field("body")).Text.Contains("未识别"),"Unexpected blank OCR");
        text.Text="图书馆明天上午开放。";
        text.FontFamily=new FontFamily("Microsoft YaHei");
        await Task.Delay(90);
        Tap("reselect");
        await Wait(()=>Field("picker")!=null && Focused((Window)Field("picker")),"reselect");
        await Task.Delay(160);
        await Drag((Window)Field("picker"),false);
        await Wait(()=>Field("answer")!=null || ((Button)Field("reselect")).IsVisible,"Chinese translation",60000);
        Console.WriteLine("Reselection: "+(string)Field("source")+" -> "+((TextBlock)Field("body")).Text);
        Check((string)Field("target")=="英文" && ((string)Field("source")).Contains("图书馆") &&
            ((string)Field("answer")??"").ToLowerInvariant().Contains("library"),"Chinese translation");
        Check(!((Expander)Field("sourcePanel")).IsExpanded,"expanded source leaked into new screenshot");
        if(testClipboard) {
            Tap("copySource");await CheckPaste("copySource",(string)Field("source"));
            Tap("copy");await CheckPaste("copy",(string)Field("answer"));
            Console.WriteLine("PASS collapsed Chinese source and English translation pasted");
        }
        Console.WriteLine("PASS blank area, reselect and Chinese to English");
        Call("Dismiss");
        text.Text="The library will open tomorrow morning.";
        await Task.Delay(80);
        await Drag(await Begin(false),false);
        await Wait(()=>Field("picker")==null,"cancel in flight");
        Call("Dismiss");
        await Task.Delay(450);
        Check(!card.IsVisible && Field("source")==null && Field("answer")==null,"stale result appeared");
        Console.WriteLine("PASS dismiss during recognition");
        var store=Field("components");
        var empty=store.GetType().GetConstructor(F,null,new Type[]{typeof(string)},null)
            .Invoke(new object[]{Path.GetDirectoryName((string)Field("config"))});
        Set("components",empty);
        Call("BeginScreenshot");
        await Wait(()=>((Button)Field("configure")).IsVisible,"missing component prompt");
        Check(Field("picker")==null && Field("source")==null && ((TextBlock)Field("body")).Text.Contains("安装"),"missing setup link");
        Call("Dismiss");
        Set("components",store);
        Console.WriteLine("PASS missing OCR offers setup before capture");
    }
    public static void Run(string exe,string output,string config,bool allowClipboard) {
        type=Assembly.LoadFrom(exe).GetType("App",true);
        pixels=type.Assembly.GetType("ScreenPixels",true);
        app=(Application)Activator.CreateInstance(type);
        original=Cursor();preview=output;
        Set("config",config);
        testClipboard=allowClipboard;
        app.Startup+=async (s,e)=>{
            try {await Task.Delay(250);await Scenario();}
            catch(Exception ex){problem=ex.ToString();}
            finally {
                if(Field("picker")!=null)Call("Dismiss");
                if(sample!=null)sample.Close();
                SetPhysicalCursorPos(original.X,original.Y);
                app.Shutdown();
            }
        };
        app.Run();
        Console.WriteLine("Clipboard sequence at exit: "+GetClipboardSequenceNumber());
        if(problem!=null)throw new Exception(problem);
    }
}
