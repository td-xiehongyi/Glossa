using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using D = System.Drawing;

partial class App {
    RegionPicker picker;
    D.Rectangle screenshotBounds;
    bool isScreenshot;
    Expander sourcePanel;
    TextBlock sourceText;
    Button copySource, reselect;

    void BindScreenshotCard(DockPanel layout, WrapPanel row) {
        sourcePanel = (Expander)layout.FindName("OcrSource");
        sourceText = (TextBlock)layout.FindName("OcrBody");
        ocrSection = (DockPanel)layout.FindName("OcrSection");
        copySource = (Button)layout.FindName("CopySource");
        copySource.Click += (s,e) => CopyText(source, copySource);
        reselect = Action("重新框选", BeginScreenshot);
        reselect.Visibility = Visibility.Collapsed;
        row.Children.Add(reselect);
        more = (Button)layout.FindName("More");
        more.Click += (s,e) => {
            bool open = retry.Visibility != Visibility.Visible;
            retry.Visibility = reselect.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            more.ToolTip = open ? "收起操作" : "更多操作";
        };
    }
    void RefreshScreenshotCard() {
        bool haveText = isScreenshot && !String.IsNullOrEmpty(source);
        card.Width = Math.Min(isScreenshot ? 404 : 350, SystemParameters.WorkArea.Width);
        ocrSection.Visibility = copySource.Visibility = sourcePanel.Visibility = haveText ? Visibility.Visible : Visibility.Collapsed;
        sourceText.Text = haveText ? source : "";
        copySource.Content = CopyLabel(copySource);
        retry.Content = isScreenshot && answer != null ? "重新翻译" : "重试";
        more.ToolTip = "更多操作";
        retry.Visibility = reselect.Visibility = Visibility.Collapsed;
    }
    void ClearScreenshot() {
        if (!isScreenshot) return;
        var active = picker;
        picker = null;
        if (active != null) active.Cancel();
        isScreenshot = false;
        screenshotBounds = D.Rectangle.Empty;
        if (card != null) {
            tip.Visibility = Visibility.Visible;
            sourcePanel.IsExpanded = false;
            RefreshScreenshotCard();
        }
    }

    async void BeginScreenshot() {
        bool alreadyPicking = picker != null;
        Dismiss();
        if (alreadyPicking || setting) return;
        isScreenshot = true;
        var cursor = System.Windows.Forms.Cursor.Position;
        anchor = new Point(cursor.X, cursor.Y + 12);
        selectionTop = cursor.Y - 12;
        if (!components.BasicReady) {
            Display("截图翻译需要文字识别组件，请打开引擎设置，安装或补齐基础组件。");
            configure.Visibility = Visibility.Visible;
            return;
        }
        current = new CancellationTokenSource();
        var token = current.Token;
        try {
            var active = new RegionPicker();
            picker = active;
            D.Rectangle area;
            bool escape = RegisterHotKey(sink.Handle, 2, 0x4000, 27);
            try { area = await active.Pick(); }
            finally {
                if (picker == active) {
                    picker = null;
                    if (escape) UnregisterHotKey(sink.Handle, 2);
                }
                if (active.IsVisible) active.Cancel();
            }
            token.ThrowIfCancellationRequested();
            if (area.IsEmpty) { Dismiss(); return; }
            screenshotBounds = area;
            var image = ScreenPixels.Grab(area);
            // Transfer ownership to the background task even when cancellation is already pending.
            var reading = Task.Run(async () => {
                using (image) {
                    token.ThrowIfCancellationRequested();
                    return await ScreenshotOcr.Read(image, argos, token).ConfigureAwait(false);
                }
            });
            Display("正在识别框内文字…");
            SetSpinner(true);
            var text = (await reading).Trim();
            token.ThrowIfCancellationRequested();
            if (text.Length == 0 || text.Length > 4000) {
                Display(text.Length == 0 ? "未识别到清晰文字，请放大内容或重新框选。" :
                    "识别内容超过 4000 个字符，请分段框选。");
                reselect.Visibility = Visibility.Visible;
                return;
            }
            source = text;
            target = LocalTranslator.Target(source);
            RunTranslation();
        } catch (Exception ex) {
            if (token.IsCancellationRequested) return;
            Display("截图翻译失败。" + ex.Message);
            reselect.Visibility = Visibility.Visible;
            configure.Visibility = Visibility.Visible;
        }
    }

    bool PlaceScreenshot() {
        var hwnd = new WindowInteropHelper(card).Handle;
        D.Rectangle rect;
        try { rect = ScreenPixels.CardRectangle(hwnd); }
        catch (Win32Exception) { return false; }
        if (rect.Width < 1 || rect.Height < 1 || card.ActualWidth <= 0) return false;
        D.Rectangle work;
        try { work = ScreenPixels.WorkArea(screenshotBounds); }
        catch (Win32Exception) { return false; }
        bool above;
        double scale = rect.Width / card.ActualWidth;
        var location = ScreenshotOcr.Place(screenshotBounds, work, rect.Size, scale, out above);
        tip.Visibility = location.Y < screenshotBounds.Bottom && location.Y + rect.Height > screenshotBounds.Top
            ? Visibility.Hidden : Visibility.Visible;
        DockPanel.SetDock(tip, above ? Dock.Bottom : Dock.Top);
        tip.RenderTransform = above ? new System.Windows.Media.ScaleTransform(1, -1) : System.Windows.Media.Transform.Identity;
        tip.RenderTransformOrigin = new Point(.5,.5);
        double left = (screenshotBounds.Left - location.X) / scale + 13;
        tip.Margin = new Thickness(Math.Max(12, Math.Min(left, card.ActualWidth - 38)),0,0,0);
        return rect.Location == location || ScreenPixels.MoveCard(hwnd, location);
    }
}

internal static class ScreenshotOcr {
    internal static D.Point Place(D.Rectangle region, D.Rectangle work, D.Size size, double scale, out bool above) {
        int gap = (int)Math.Ceiling(7 * scale);
        int x = region.Left - (int)Math.Round(6 * scale);
        int y = region.Bottom + gap;
        bool belowFits = y + size.Height <= work.Bottom;
        bool aboveFits = region.Top - gap - size.Height >= work.Top;
        above = !belowFits && (aboveFits || region.Top-work.Top > work.Bottom-region.Bottom);
        if (above) y = region.Top - gap - size.Height;
        if (!belowFits && !aboveFits) {
            if (region.Right + gap + size.Width <= work.Right) {
                x = region.Right + gap;
                y = region.Top;
            } else if (region.Left - gap - size.Width >= work.Left) {
                x = region.Left - gap - size.Width;
                y = region.Top;
            }
        }
        return new D.Point(Math.Max(work.Left, Math.Min(x, work.Right-size.Width)),
            Math.Max(work.Top, Math.Min(y, work.Bottom-size.Height)));
    }

    internal static Task<string> Read(D.Bitmap image, ArgosTranslator engine, CancellationToken token) {
        int factor = image.Height <= 72 && image.Width <= 1000 ? 3 :
            image.Height <= 420 && image.Width <= 1900 ? 2 : 1;
        D.Bitmap scaled = null;
        try {
            if (factor > 1) {
                scaled = new D.Bitmap(image.Width * factor, image.Height * factor, D.Imaging.PixelFormat.Format32bppRgb);
                using (var g = D.Graphics.FromImage(scaled)) {
                    g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = D.Drawing2D.PixelOffsetMode.Half;
                    g.DrawImage(image, new D.Rectangle(0,0,scaled.Width,scaled.Height),
                        new D.Rectangle(0,0,image.Width,image.Height), D.GraphicsUnit.Pixel);
                }
            }
            var bitmap = scaled ?? image;
            int width = bitmap.Width, height = bitmap.Height;
            var pixels = new byte[checked(width * height)];
            var line = new byte[width * 4];
            var data = bitmap.LockBits(new D.Rectangle(0,0,width,height), D.Imaging.ImageLockMode.ReadOnly, D.Imaging.PixelFormat.Format32bppRgb);
            try {
                for (int y = 0; y < height; y++) {
                    token.ThrowIfCancellationRequested();
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), line, 0, line.Length);
                    for (int x = 0, i = 0; x < width; x++, i += 4)
                        pixels[y * width + x] = (byte)((line[i] * 29 + line[i+1] * 150 + line[i+2] * 77 + 128) >> 8);
                }
            } finally { bitmap.UnlockBits(data); }
            return engine.Recognize(pixels, width, height, token);
        } finally { if (scaled != null) scaled.Dispose(); }
    }
}
