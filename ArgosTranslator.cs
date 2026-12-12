using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;

sealed class ArgosTranslator : IDisposable {
    readonly string Root, Python;
    internal ArgosTranslator() : this(ComponentSetup.Default.TranslationRoot) { }
    internal ArgosTranslator(string root) {
        Root = root;
        Python = Path.Combine(root, "runtime", "python.exe");
        if (!File.Exists(Python)) Python = Path.Combine(root, "venv", "Scripts", "python.exe");
    }
    readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    readonly object sync = new object();
    Process worker;
    bool disposed;

    internal bool RuntimeInstalled { get { return File.Exists(Python); } }
    internal bool Installed(string direction) {
        var dir = Path.Combine(Root, "models", direction);
        return File.Exists(Path.Combine(dir, "model", "model.bin"))
            && File.Exists(Path.Combine(dir, "model", "config.json"))
            && File.Exists(Path.Combine(dir, "model", "shared_vocabulary.json"))
            && File.Exists(Path.Combine(dir, "sentencepiece.model"));
    }

    Process GetWorker() {
        lock (sync) {
            if (disposed) throw new ObjectDisposedException("ArgosTranslator");
            if (worker != null && !worker.HasExited) return worker;
            if (worker != null) { worker.Dispose(); worker = null; }
            string encoded;
            using (var resource = typeof(ArgosTranslator).Assembly.GetManifestResourceStream("argos_worker.py"))
            using (var buffer = new MemoryStream()) {
                resource.CopyTo(buffer);
                encoded = Convert.ToBase64String(buffer.ToArray());
            }
            // Keep the helper in the executable so portable builds use the matching protocol.
            var start = new ProcessStartInfo(Python, "-I -B -u -c \"import base64;exec(base64.b64decode('" + encoded + "'))\"") {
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

    public Task<string> Translate(string source, string target, CancellationToken token) {
        var direction = target == "中文" ? "en_zh" : "zh_en";
        if (!RuntimeInstalled || !Installed(direction))
            throw new InvalidOperationException("缺少 Argos 运行环境或该方向的语言包，请在设置中查看安装状态。");
        return Request(new {direction = direction, text = source}, token);
    }

    internal Task<string> CheckOcr(CancellationToken token) {
        // Test a generated line. Never capture the screen or use the clipboard.
        const int width = 280, height = 80;
        var pixels = new byte[width * height];
        using (var image = new System.Drawing.Bitmap(width, height))
        using (var g = System.Drawing.Graphics.FromImage(image))
        using (var font = new System.Drawing.Font("Arial", 44, System.Drawing.GraphicsUnit.Pixel)) {
            g.Clear(System.Drawing.Color.White);
            g.DrawString("HELLO", font, System.Drawing.Brushes.Black, 15, 10);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) pixels[y * width + x] = image.GetPixel(x, y).R;
        }
        return Recognize(pixels, width, height, token);
    }

    internal Task<string> Recognize(byte[] pixels, int width, int height, CancellationToken token) {
        if (width < 1 || height < 1 || pixels == null || (long)width * height != pixels.Length || pixels.Length > 16777216)
            throw new ArgumentException("框选区域无效或过大，请重新框选。");
        return Request(new {ocr = true, width, height}, token, pixels);
    }

    async Task<string> Request(object request, CancellationToken token, byte[] pixels = null) {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try {
            token.ThrowIfCancellationRequested();
            var process = GetWorker();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(pixels == null ? TimeSpan.FromMinutes(3) : TimeSpan.FromSeconds(30));
                using (timeout.Token.Register(() => Stop(process))) {
                    try {
                        var json = new JavaScriptSerializer();
                        var line = json.Serialize(request) + "\n";
                        var bytes = Encoding.UTF8.GetBytes(line);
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
                        if (timeout.IsCancellationRequested) {
                            lock (sync) {
                                if (worker == process) { Stop(process); worker = null; process.Dispose(); }
                            }
                        }
                        token.ThrowIfCancellationRequested();
                        if (timeout.IsCancellationRequested) throw new TimeoutException(pixels == null ?
                            "Argos 翻译超时，请缩短选区后重试。" : "文字识别超时，请缩小框选区域。");
                    }
                }
            }
        } finally { gate.Release(); }
    }

    public void Dispose() {
        lock (sync) {
            disposed = true;
            if (worker != null) { Stop(worker); worker.Dispose(); worker = null; }
        }
    }
}
