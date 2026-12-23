using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using D = System.Drawing;

partial class App {
    RegionPicker picker;
    D.Rectangle screenshotBounds;
    bool isScreenshot;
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
        AnchorAtCursor();
        if (!components.BasicReady) {
            Display("截图翻译需要文字识别组件，请打开引擎设置，安装或补齐基础组件。");
            configure.Visibility = Visibility.Visible;
            return;
        }
        var token = NewRequest();
        try {
            var active = new RegionPicker();
            picker = active;
            D.Rectangle area;
            bool escape = RegisterEscape();
            try { area = await active.Pick(); }
            finally {
                if (picker == active) {
                    picker = null;
                    if (escape) UnregisterHotKey(sink.Handle, EscapeId);
                }
                if (active.IsVisible) active.Cancel();
            }
            token.ThrowIfCancellationRequested();
            if (area.IsEmpty) { Dismiss(); return; }
            screenshotBounds = area;
            string text;
            using (var image = ScreenPixels.Grab(area)) {
                Display("正在识别框内文字…");
                SetSpinner(true);
                text = (await Task.Run(() => ScreenshotOcr.Read(image, argos, token), token)).Trim();
            }
            token.ThrowIfCancellationRequested();
            if (text.Length == 0 || text.Length > 4000) {
                Display(text.Length == 0 ? "未识别到清晰文字，请放大内容或重新框选。" :
                    "识别内容超过 4000 个字符，请分段框选。");
                reselect.Visibility = Visibility.Visible;
                return;
            }
            TranslateSource(text);
        } catch (Exception ex) {
            if (token.IsCancellationRequested) return;
            Display("截图翻译失败。" + ex.Message);
            reselect.Visibility = configure.Visibility = Visibility.Visible;
        }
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
        if (factor == 1) return engine.Recognize(image, token);
        using (var scaled = new D.Bitmap(image.Width * factor, image.Height * factor, D.Imaging.PixelFormat.Format32bppRgb)) {
            using (var g = D.Graphics.FromImage(scaled)) {
                g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = D.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(image, new D.Rectangle(0,0,scaled.Width,scaled.Height),
                    new D.Rectangle(0,0,image.Width,image.Height), D.GraphicsUnit.Pixel);
            }
            // Recognize copies the pixels before returning its asynchronous request.
            return engine.Recognize(scaled, token);
        }
    }
}
