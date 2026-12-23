using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using D = System.Drawing;

sealed class ArgosTranslator : IDisposable {
    readonly string Root, Python;
    readonly TimeSpan idleTimeout;
    readonly Timer idleTimer;
    internal ArgosTranslator() : this(ComponentSetup.Default.TranslationRoot) { }
    internal ArgosTranslator(string root) : this(root, TimeSpan.FromMinutes(5)) { }
    internal ArgosTranslator(string root, TimeSpan idleTimeout) {
        Root = root;
        this.idleTimeout = idleTimeout;
        Python = Path.Combine(root, "runtime", "python.exe");
        if (!File.Exists(Python)) Python = Path.Combine(root, "venv", "Scripts", "python.exe");
        idleTimer = new Timer(OnIdle, null, Timeout.Infinite, Timeout.Infinite);
    }
    readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    readonly object sync = new object();
    Process worker;
    bool disposed;

    internal bool WorkerRunning { get { lock (sync) return worker != null && !worker.HasExited; } }

    void DisarmIdle() {
        lock (sync) {
            if (!disposed) idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }
    void ArmIdle() {
        if (idleTimeout <= TimeSpan.Zero) return;
        lock (sync) {
            if (!disposed && worker != null && !worker.HasExited)
                idleTimer.Change(idleTimeout, Timeout.InfiniteTimeSpan);
        }
    }
    void OnIdle(object state) {
        if (!gate.Wait(0)) return;
        try {
            lock (sync) {
                if (!disposed) CloseWorker();
            }
        } finally { gate.Release(); }
    }

    internal bool Available(string direction) { return File.Exists(Python) && HasPackage(Root, direction); }
    internal static bool HasPackage(string root, string direction) {
        var dir = Path.Combine(root, "models", direction);
        return File.Exists(Path.Combine(dir, "model", "model.bin"))
            && File.Exists(Path.Combine(dir, "model", "config.json"))
            && File.Exists(Path.Combine(dir, "model", "shared_vocabulary.json"))
            && File.Exists(Path.Combine(dir, "sentencepiece.model"));
    }

    static readonly Lazy<string> WorkerCode = new Lazy<string>(() => {
        using (var stream = typeof(ArgosTranslator).Assembly.GetManifestResourceStream("argos_worker.py"))
        using (var reader = new BinaryReader(stream))
            return Convert.ToBase64String(reader.ReadBytes(checked((int)stream.Length)));
    });

    Process GetWorker() {
        lock (sync) {
            if (disposed) throw new ObjectDisposedException("ArgosTranslator");
            if (worker != null && !worker.HasExited) return worker;
            CloseWorker();
            // Keep the helper in the executable so portable builds use the matching protocol.
            var start = new ProcessStartInfo(Python, "-I -B -u -c \"import base64;exec(base64.b64decode('" + WorkerCode.Value + "'))\"") {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root,
                RedirectStandardInput = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            worker = Process.Start(start);
            return worker;
        }
    }

    static void Stop(Process p) {
        try { if (!p.HasExited) p.Kill(); }
        catch (InvalidOperationException) { }
    }

    // The caller holds sync. A cancelled request may only release its own worker.
    void CloseWorker() {
        if (worker == null) return;
        Stop(worker);
        worker.Dispose();
        worker = null;
    }

    public Task<string> Translate(string source, string target, CancellationToken token) {
        var direction = target == "中文" ? "en_zh" : "zh_en";
        if (!Available(direction))
            throw new InvalidOperationException("缺少 Argos 运行环境或该方向的语言包，请在设置中查看安装状态。");
        return Request(new {direction = direction, text = source}, token);
    }

    internal Task<string> CheckOcr(CancellationToken token) {
        // Test a generated line. Never capture the screen or use the clipboard.
        const int width = 280, height = 80;
        using (var image = new D.Bitmap(width, height, D.Imaging.PixelFormat.Format32bppRgb)) {
            using (var g = D.Graphics.FromImage(image))
            using (var font = new D.Font("Arial", 44, D.GraphicsUnit.Pixel)) {
                g.Clear(D.Color.White);
                g.DrawString("HELLO", font, D.Brushes.Black, 15, 10);
            }
            return Recognize(image, token);
        }
    }

    // The self-test and live OCR share the exact grayscale byte protocol.
    internal Task<string> Recognize(D.Bitmap bitmap, CancellationToken token) {
        int width = bitmap.Width, height = bitmap.Height;
        if ((long)width * height > 16777216)
            throw new ArgumentException("框选区域无效或过大，请重新框选。");
        var pixels = new byte[width * height];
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
        return Request(new {ocr = true, width, height}, token, pixels);
    }

    async Task<string> Request(object request, CancellationToken token, byte[] pixels = null) {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try {
            DisarmIdle();
            token.ThrowIfCancellationRequested();
            var process = GetWorker();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(pixels == null ? TimeSpan.FromMinutes(3) : TimeSpan.FromSeconds(30));
                using (timeout.Token.Register(() => Stop(process))) {
                    try {
                        var json = new JavaScriptSerializer();
                        var bytes = Encoding.UTF8.GetBytes(json.Serialize(request) + "\n");
                        var input = process.StandardInput.BaseStream;
                        await input.WriteAsync(bytes, 0, bytes.Length, timeout.Token).ConfigureAwait(false);
                        if (pixels != null)
                            await input.WriteAsync(pixels, 0, pixels.Length, timeout.Token).ConfigureAwait(false);
                        await input.FlushAsync(timeout.Token).ConfigureAwait(false);
                        var reply = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                        if (reply == null) throw new IOException("Argos 进程已退出，请检查运行环境后重试。");
                        var result = json.Deserialize<Dictionary<string,string>>(reply);
                        if (result.ContainsKey("error")) throw new InvalidOperationException(result["error"]);
                        return result["text"];
                    } finally {
                        if (timeout.IsCancellationRequested)
                            lock (sync) if (worker == process) CloseWorker();
                        token.ThrowIfCancellationRequested();
                        if (timeout.IsCancellationRequested) throw new TimeoutException(pixels == null ?
                            "Argos 翻译超时，请缩短选区后重试。" : "文字识别超时，请缩小框选区域。");
                    }
                }
            }
        } finally {
            ArmIdle();
            gate.Release();
        }
    }

    public void Dispose() {
        lock (sync) { disposed = true; idleTimer.Dispose(); CloseWorker(); }
    }
}
