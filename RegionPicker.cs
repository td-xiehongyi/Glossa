using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using D = System.Drawing;

// Screen rectangles are physical pixels, including negative virtual desktop origins.
// Keep temporary DPI changes out of WPF's layout and the rest of the application.
internal static class ScreenPixels {
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public NativeRect Screen, Work; public uint Flags; }
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] static extern int GetSystemMetrics(int index);
    [DllImport("user32", SetLastError=true)] static extern bool GetPhysicalCursorPos(out D.Point point);
    [DllImport("user32", SetLastError=true)] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);
    [DllImport("user32")] static extern IntPtr MonitorFromRect(ref NativeRect rect, uint flags);
    [DllImport("user32", SetLastError=true)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("dwmapi")] static extern int DwmFlush();
    [DllImport("user32", SetLastError=true)] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    internal static D.Rectangle CardRectangle(IntPtr hwnd) {
        NativeRect rect;
        using (new PixelScope()) {
            if (!GetWindowRect(hwnd, out rect)) throw new Win32Exception();
            return D.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }
    }
    internal static bool MoveCard(IntPtr hwnd, D.Point location) {
        using (new PixelScope())
            return SetWindowPos(hwnd, IntPtr.Zero, location.X, location.Y, 0, 0, 0x15);
    }

    sealed class PixelScope : IDisposable {
        readonly IntPtr previous;
        internal PixelScope() {
            try {
                previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
                if (previous == IntPtr.Zero) previous = SetThreadDpiAwarenessContext(new IntPtr(-3));
            } catch (EntryPointNotFoundException) { }
        }
        public void Dispose() {
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }
    }

    internal static D.Rectangle Desktop() {
        using (new PixelScope()) return new D.Rectangle(GetSystemMetrics(76), GetSystemMetrics(77),
            GetSystemMetrics(78), GetSystemMetrics(79));
    }
    internal static D.Point CursorPosition() {
        D.Point p;
        if (!GetPhysicalCursorPos(out p)) throw new Win32Exception();
        return p;
    }
    internal static D.Rectangle WorkArea(D.Rectangle area) {
        var rc = new NativeRect {Left=area.Left, Top=area.Top, Right=area.Right, Bottom=area.Bottom};
        var info = new MonitorInfo {Size=Marshal.SizeOf(typeof(MonitorInfo))};
        using (new PixelScope()) {
            if (!GetMonitorInfo(MonitorFromRect(ref rc, 2), ref info)) throw new Win32Exception();
            return D.Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
        }
    }
    internal static void Cover(Window window, D.Rectangle bounds) {
        var handle = new WindowInteropHelper(window).Handle;
        using (new PixelScope()) {
            if (!SetWindowPos(handle, new IntPtr(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x40))
                throw new Win32Exception();
        }
    }
    internal static D.Bitmap Grab(D.Rectangle rect) {
        if (rect.Width < 4 || rect.Height < 4) throw new ArgumentException("选区太小，请重新框选。");
        if ((long)rect.Width * rect.Height > 16777216 || rect.Width > 16384 || rect.Height > 16384)
            throw new ArgumentException("选区过大，请分段框选。");
        if (!Desktop().Contains(rect)) throw new InvalidOperationException("显示器布局已变化，请重新框选。");
        // The live dimmer has been closed. Wait for composition, then copy only the selected pixels.
        DwmFlush();
        using (new PixelScope()) {
            var bitmap = new D.Bitmap(rect.Width, rect.Height, D.Imaging.PixelFormat.Format32bppRgb);
            try {
                using (var graphics = D.Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(rect.Location, D.Point.Empty, rect.Size, D.CopyPixelOperation.SourceCopy);
                return bitmap;
            } catch { bitmap.Dispose(); throw; }
        }
    }
}

internal sealed class RegionPicker : Window {
    readonly D.Rectangle bounds;
    readonly Canvas canvas = new Canvas();
    readonly RectangleGeometry outside = new RectangleGeometry();
    readonly RectangleGeometry hole = new RectangleGeometry();
    readonly Border outline = new Border {
        BorderBrush = new SolidColorBrush(Color.FromRgb(82, 216, 255)), BorderThickness = new Thickness(2),
        Visibility = Visibility.Hidden
    };
    readonly TextBlock label = new TextBlock {Foreground=Brushes.White, FontSize=13, FontWeight=FontWeights.SemiBold};
    readonly Border hint;
    readonly TaskCompletionSource<D.Rectangle> result = new TaskCompletionSource<D.Rectangle>();
    D.Point start;
    bool dragging, finished;

    internal RegionPicker() {
        bounds = ScreenPixels.Desktop();
        Title = "译澈 · 框选翻译";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Nonzero alpha keeps empty parts of the layered window hit-testable.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Left = Top = 0; Width = Height = 1;
        canvas.Children.Add(new System.Windows.Shapes.Path {
            Data = new CombinedGeometry(GeometryCombineMode.Exclude, outside, hole),
            Fill = new SolidColorBrush(Color.FromArgb(112, 9, 21, 36)), IsHitTestVisible = false
        });
        canvas.Children.Add(outline);
        hint = new Border {Child=label, Padding=new Thickness(11,6,11,6), CornerRadius=new CornerRadius(6),
            Background=new SolidColorBrush(Color.FromArgb(239,18,47,69)), IsHitTestVisible=false};
        canvas.Children.Add(hint);
        Content = canvas;
        SizeChanged += (s,e) => UpdateRegion();
        MouseMove += (s,e) => UpdateRegion();
        MouseLeftButtonDown += (s,e) => {
            if (finished) return;
            try { start = ScreenPixels.CursorPosition(); }
            catch (Win32Exception) { Cancel(); return; }
            dragging = CaptureMouse();
            if (!dragging) { Cancel(); return; }
            UpdateRegion();
        };
        MouseLeftButtonUp += (s,e) => {
            if (!dragging || finished) return;
            try {
                var rect = Normalize(start, ScreenPixels.CursorPosition(), bounds);
                Finish(rect.Width < 4 || rect.Height < 4 ? D.Rectangle.Empty : rect);
            } catch (Win32Exception) { Cancel(); }
        };
        LostMouseCapture += (s,e) => { if (dragging) Cancel(); };
        MouseRightButtonDown += (s,e) => { e.Handled = true; Cancel(); };
        PreviewKeyDown += (s,e) => { if (e.Key == Key.Escape) {e.Handled = true; Cancel();} };
        Deactivated += (s,e) => Cancel();
        Closed += (s,e) => { if (!finished) {finished=true; result.TrySetResult(D.Rectangle.Empty);} };
    }
    internal Task<D.Rectangle> Pick() {
        Show();
        if (!finished) {
            ScreenPixels.Cover(this, bounds);
            Activate();
            UpdateLayout();
            UpdateRegion();
        }
        return result.Task;
    }
    internal void Cancel() { Finish(D.Rectangle.Empty); }
    void Finish(D.Rectangle area) {
        if (finished) return;
        finished = true;
        dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Close();
        result.TrySetResult(area);
    }
    internal static D.Rectangle Normalize(D.Point a, D.Point b, D.Rectangle desktop) {
        return D.Rectangle.Intersect(desktop, D.Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),
            Math.Max(a.X,b.X),Math.Max(a.Y,b.Y)));
    }
    internal static Rect ToCanvas(D.Rectangle rect, D.Rectangle desktop, double width, double height) {
        double sx = width / desktop.Width, sy = height / desktop.Height;
        return new Rect((rect.Left - desktop.Left) * sx, (rect.Top - desktop.Top) * sy, rect.Width * sx, rect.Height * sy);
    }
    void UpdateRegion() {
        if (finished || canvas.ActualWidth <= 1 || canvas.ActualHeight <= 1) return;
        D.Point p;
        try { p = ScreenPixels.CursorPosition(); } catch (Win32Exception) { Cancel(); return; }
        double w = canvas.ActualWidth, h = canvas.ActualHeight;
        outside.Rect = new Rect(0, 0, w, h);
        var region = Normalize(dragging ? start : p, p, bounds);
        var rect = ToCanvas(region, bounds, w, h);
        if (dragging) {
            hole.Rect = rect;
            outline.Visibility = Visibility.Visible;
            outline.Width = rect.Width + 4; outline.Height = rect.Height + 4;
            Canvas.SetLeft(outline, rect.Left - 2); Canvas.SetTop(outline, rect.Top - 2);
            label.Text = region.Width + " × " + region.Height + " px   ·   松开翻译";
        } else label.Text = "拖动框选翻译   ·   Esc 或右键取消";
        hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = hint.DesiredSize;
        Canvas.SetLeft(hint, Math.Max(4, Math.Min(w-size.Width-4, rect.Left + (dragging ? 0 : 18))));
        double y = dragging ? rect.Top-size.Height-8 : rect.Top+20;
        if (y < 4) y = rect.Bottom+8;
        Canvas.SetTop(hint, Math.Max(4, Math.Min(h-size.Height-4, y)));
    }
}
