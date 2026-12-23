using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// Only embedded, pinned packages can be installed. No shell, pip or machine-wide changes.
internal sealed class ComponentSetup {
    internal sealed class Package {
        public string id {get;set;}
        public string label {get;set;}
        public long size {get;set;}
        public string sha256 {get;set;}
        public string url {get;set;}
    }
    internal static readonly ComponentSetup Default = new ComponentSetup(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glossa"));
    internal readonly string Home;
    readonly Package[] basic;
    internal readonly Package Ollama;
    readonly string activeFile, cache;
    internal ComponentSetup(string home) {
        Home = Path.GetFullPath(home);
        activeFile = Path.Combine(Home, "basic.txt");
        cache = Path.Combine(Home, "downloads");
        using (var stream = typeof(ComponentSetup).Assembly.GetManifestResourceStream("components.json"))
        using (var reader = new StreamReader(stream)) {
            var all = new JavaScriptSerializer().Deserialize<Package[]>(reader.ReadToEnd());
            basic = all.Where(p => p.id != "ollama").ToArray();
            Ollama = all.Single(p => p.id == "ollama");
        }
    }
    internal string TranslationRoot {
        get {
            Guid id;
            if (Guid.TryParseExact(AtomicFile.ReadSetting(activeFile).Trim(), "N", out id)) {
                var root = Path.Combine(Home, "basic", id.ToString("N"));
                if (File.Exists(Path.Combine(root, "runtime", "python.exe"))) return root;
            }
            return Path.Combine(Home, "argos");
        }
    }
    static readonly string[] RuntimeFiles = {
        "python.exe", "python313.dll", "python313.zip", "msvcp140.dll", "tesseract50.dll",
        "leptonica-1.82.0.dll", @"ctranslate2\ctranslate2.dll", @"sentencepiece\__init__.py"
    };
    internal bool BasicReady {
        get {
            var root = TranslationRoot;
            return ArgosTranslator.HasPackage(root,"en_zh") && ArgosTranslator.HasPackage(root,"zh_en")
                && RuntimeFiles.All(name => File.Exists(Path.Combine(root, "runtime", name)))
                && basic.Where(p => p.id == "eng" || p.id == "chi_sim")
                    .All(p => HasSize(Path.Combine(root, "tessdata", p.id + ".traineddata"), p.size));
        }
    }
    internal string PrivateOllama { get { return Path.Combine(Home, "ollama-" + Ollama.sha256.Substring(0, 12), "ollama.exe"); } }

    internal static string Size(long bytes) {
        return bytes >= 1000000000 ? (bytes / 1000000000.0).ToString("0.##") + " GB" :
            (bytes / 1000000.0).ToString("0.#") + " MB";
    }
    internal static void CheckSpace(string path, long required) {
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path)));
        if (drive.AvailableFreeSpace < required)
            throw new IOException(drive.Name + " 空间不足，请至少留出 " + Size(required) + "。");
    }

    string Cached(Package p) { return Path.Combine(cache, p.sha256); }
    IEnumerable<string> Sources(Package p) {
        yield return Cached(p);
        if (p.id == "en_zh" || p.id == "zh_en")
            yield return Path.Combine(Home, "argos", "packages", Path.GetFileName(p.url));
    }
    static bool HasSize(string path, long size) {
        try { return File.Exists(path) && new FileInfo(path).Length == size; }
        catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
    }
    internal long FullDownload { get { return basic.Sum(p => p.size); } }
    internal long EstimatedDownload {
        get { return basic.Where(p => !Sources(p).Any(s => HasSize(s, p.size))).Sum(p => p.size); }
    }
    internal static bool Verified(string path, Package p, CancellationToken token) {
        if (!HasSize(path, p.size)) return false;
        using (var file = File.OpenRead(path))
        using (var sha = SHA256.Create()) {
            var buffer = new byte[256 * 1024];
            int n;
            while ((n = file.Read(buffer, 0, buffer.Length)) > 0) {
                token.ThrowIfCancellationRequested();
                sha.TransformBlock(buffer, 0, n, buffer, 0);
            }
            sha.TransformFinalBlock(buffer, 0, 0);
            return String.Equals(BitConverter.ToString(sha.Hash).Replace("-", ""), p.sha256, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Called on a background thread. Dispose the response on cancel even on Framework
    // versions where cancellation doesn't interrupt a pending network stream read.
    async Task<string> Fetch(Package p, Action<long> report, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var existing = Sources(p).FirstOrDefault(file => Verified(file, p, token));
        if (existing != null) { report(p.size); return existing; }
        CheckSpace(Home, p.size);
        Directory.CreateDirectory(cache);
        var target = Cached(p);
        var part = target + "." + Guid.NewGuid().ToString("N") + ".part";
        try {
            if (ServicePointManager.SecurityProtocol != 0)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) })
            using (var response = await http.GetAsync(p.url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false)) {
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidDataException("下载地址不是 HTTPS。");
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (token.Register(() => input.Dispose()))
                using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    if (input.CanTimeout) input.ReadTimeout = 45000;
                    var bytes = new byte[128 * 1024];
                    long done = 0, last = 0;
                    int n;
                    while ((n = input.Read(bytes, 0, bytes.Length)) > 0) {
                        token.ThrowIfCancellationRequested();
                        done += n;
                        if (done > p.size) throw new InvalidDataException("下载内容超过预期大小。");
                        file.Write(bytes, 0, n);
                        if (done - last >= 512 * 1024 || done == p.size) { report(done); last = done; }
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            if (!Verified(part, p, token)) throw new InvalidDataException("文件不完整或 SHA-256 校验失败。");
            AtomicFile.Commit(part, target);
            return target;
        } catch (Exception e) {
            token.ThrowIfCancellationRequested();
            var reason = e is OperationCanceledException ? "连接超时" : e.Message;
            throw new IOException(p.label + " 下载失败，检查网络后重试。" + reason, e);
        } finally { if (File.Exists(part)) File.Delete(part); }
    }

    internal static void Extract(string archive, string destination, string prefix, CancellationToken token) {
        var root = Path.GetFullPath(destination).TrimEnd('\\') + "\\";
        var buf = new byte[81920];
        using (var zip = ZipFile.OpenRead(archive)) {
            foreach (var entry in zip.Entries) {
                token.ThrowIfCancellationRequested();
                if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal) || entry.Name.Length == 0) continue;
                var relative = entry.FullName.Substring(prefix.Length).Replace('/', '\\');
                var path = Path.GetFullPath(Path.Combine(root, relative));
                if (relative.Contains(":") || Path.IsPathRooted(relative) || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("组件压缩包路径无效。");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var input = entry.Open())
                using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    int n;
                    while ((n = input.Read(buf, 0, buf.Length)) > 0) {
                        token.ThrowIfCancellationRequested();
                        output.Write(buf, 0, n);
                    }
                }
            }
        }
    }

    static void Unpack(Package p, string file, string root, CancellationToken token) {
        var runtime = Path.Combine(root, "runtime");
        switch (p.id) {
            case "eng": case "chi_sim":
                var data = Directory.CreateDirectory(Path.Combine(root, "tessdata"));
                File.Copy(file, Path.Combine(data.FullName, p.id + ".traineddata"));
                break;
            case "en_zh": case "zh_en":
                Extract(file, Path.Combine(root, "models", p.id), "translate-" + p.id + "-1_9/", token);
                break;
            default:
                Extract(file, runtime, p.id == "tesseract" ? "x64/" : "", token);
                if (p.id == "numpy") {
                    // The pinned Windows wheel bundles the C++ runtime alongside OpenBLAS.
                    var msvc = Directory.GetFiles(Path.Combine(runtime, "numpy.libs"), "msvcp140-*.dll").Single();
                    File.Copy(msvc, Path.Combine(runtime, "msvcp140.dll"));
                }
                break;
        }
    }

    internal static async Task Probe(string root, CancellationToken token) {
        using (var argos = new ArgosTranslator(root)) {
            var zh = await argos.Translate("The library will open tomorrow morning.", "中文", token).ConfigureAwait(false);
            var en = await argos.Translate("图书馆明天上午开放。", "英文", token).ConfigureAwait(false);
            if (!zh.Contains("图书馆") || en.IndexOf("library", StringComparison.OrdinalIgnoreCase) < 0)
                throw new InvalidDataException("中英双向试译未通过。");
            var result = await argos.CheckOcr(token).ConfigureAwait(false);
            if (result != "HELLO") throw new InvalidDataException("文字识别自检未通过。");
        }
    }

    // Only remove an unpublished generation created in this call, never an existing install.
    static void RemoveStage(string parent, string stage) {
        Guid id;
        if (!Guid.TryParseExact(Path.GetFileName(stage), "N", out id) ||
            !String.Equals(Path.GetDirectoryName(Path.GetFullPath(stage)), Path.GetFullPath(parent), StringComparison.OrdinalIgnoreCase)) return;
        try { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
        catch (IOException) {} catch (UnauthorizedAccessException) {}
    }
    internal sealed class StorageInfo {
        internal long ActiveBytes, UnusedBasicBytes, LegacyArgosBytes, CacheBytes;
        internal long ReclaimableBytes { get { return UnusedBasicBytes + LegacyArgosBytes + CacheBytes; } }
    }
    string ActiveGenerationId() {
        Guid id;
        if (Guid.TryParseExact(AtomicFile.ReadSetting(activeFile).Trim(), "N", out id)) {
            string name = id.ToString("N");
            if (File.Exists(Path.Combine(Home, "basic", name, "runtime", "python.exe"))) return name;
        }
        return null;
    }
    static long DirectoryBytes(string path) {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        try {
            foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories)) {
                try { total += new FileInfo(file).Length; }
                catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
        } catch (IOException) {} catch (UnauthorizedAccessException) {}
        return total;
    }
    internal StorageInfo InspectStorage() {
        var info = new StorageInfo();
        string activeId = ActiveGenerationId();
        var basicDir = Path.Combine(Home, "basic");
        if (Directory.Exists(basicDir)) {
            foreach (var dir in Directory.GetDirectories(basicDir)) {
                long bytes = DirectoryBytes(dir);
                if (activeId != null && String.Equals(Path.GetFileName(dir), activeId, StringComparison.OrdinalIgnoreCase))
                    info.ActiveBytes += bytes;
                else info.UnusedBasicBytes += bytes;
            }
        }
        var legacyDir = Path.Combine(Home, "argos");
        long legacyBytes = DirectoryBytes(legacyDir);
        if (activeId != null && BasicReady) info.LegacyArgosBytes = legacyBytes;
        else info.ActiveBytes += legacyBytes;
        info.CacheBytes = DirectoryBytes(cache);
        return info;
    }
    internal long CleanReclaimable() {
        long before = InspectStorage().ReclaimableBytes;
        string activeId = ActiveGenerationId();
        if (activeId != null) CleanUnusedGenerations(activeId);
        if (Directory.Exists(cache)) {
            foreach (var file in Directory.GetFiles(cache)) {
                try { File.Delete(file); }
                catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
        }
        if (activeId != null && BasicReady) {
            var legacyDir = Path.Combine(Home, "argos");
            if (Directory.Exists(legacyDir)) {
                try { Directory.Delete(legacyDir, true); }
                catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
        }
        long after = InspectStorage().ReclaimableBytes;
        return Math.Max(0, before - after);
    }
    internal void CleanUnusedGenerations(string activeId) {
        var parent = Path.Combine(Home, "basic");
        if (!Directory.Exists(parent)) return;
        foreach (var dir in Directory.GetDirectories(parent)) {
            var name = Path.GetFileName(dir);
            if (!String.Equals(name, activeId, StringComparison.OrdinalIgnoreCase)) RemoveStage(parent, dir);
        }
    }
    void Forget(Package p) {
        try { File.Delete(Cached(p)); }
        catch (IOException) {} catch (UnauthorizedAccessException) {}
    }

    internal async Task InstallBasic(Action<string, int> report, CancellationToken token) {
        if (!Environment.Is64BitOperatingSystem) throw new PlatformNotSupportedException("基础组件需要 Windows x64。");
        CheckSpace(Home, 420000000 + EstimatedDownload);
        var id = Guid.NewGuid().ToString("N");
        var parent = Path.Combine(Home, "basic");
        var stage = Path.Combine(parent, id);
        long total = FullDownload, done = 0;
        bool published = false;
        try {
            foreach (var p in basic) {
                report("正在检查 " + p.label, (int)(90 * done / total));
                var file = await Fetch(p, bytes => report("正在准备 " + p.label + "  ·  " + Size(bytes) + " / " + Size(p.size),
                    (int)(90 * (done + bytes) / total)), token).ConfigureAwait(false);
                done += p.size;
                report("正在安装 " + p.label, (int)(90 * done / total));
                Unpack(p, file, stage, token);
            }
            report("正在试译中英文并检查文字识别…", 95);
            await Probe(stage, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            AtomicFile.Save(activeFile, id);
            published = true;
            CleanUnusedGenerations(id);
            foreach (var p in basic) Forget(p);
            report("基础组件已就绪", 100);
        } finally { if (!published) RemoveStage(parent, stage); }
    }

    internal async Task InstallOllama(Action<string,int> report, CancellationToken token) {
        var target = Path.GetDirectoryName(PrivateOllama);
        if (File.Exists(PrivateOllama)) return;
        var file = await Fetch(Ollama, bytes => report("正在下载 Ollama  ·  " + Size(bytes) + " / " + Size(Ollama.size),
            (int)(100 * bytes / Ollama.size)), token).ConfigureAwait(false);
        report("正在解压独立运行环境…", -1);
        var stage = Path.Combine(Home, Guid.NewGuid().ToString("N"));
        try {
            Extract(file, stage, "", token);
            if (!File.Exists(Path.Combine(stage, "ollama.exe"))) throw new InvalidDataException("运行环境不完整。");
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, target);
            Forget(Ollama);
        } finally { RemoveStage(Home, stage); }
    }
}
