using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// In-memory loopback substitute. No request can reach the user's Ollama.
public sealed class ModelSetupFixture : HttpMessageHandler {
    public int Pulls;
    public bool Installed;
    public volatile int DialogResult;
    public bool BodyChecked;

    static HttpResponseMessage Json(string text) {
        return new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(text, Encoding.UTF8, "application/json")
        };
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
        if (request.RequestUri.AbsolutePath == "/api/tags")
            return Json(Installed ? "{\"models\":[{\"name\":\"qwen2.5:7b\"}]}" : "{\"models\":[]}");
        if (request.Method != HttpMethod.Post || request.RequestUri.AbsolutePath != "/api/pull")
            throw new InvalidOperationException("Unexpected model request");
        string body = await request.Content.ReadAsStringAsync();
        BodyChecked = body.Contains("\"model\":\"qwen2.5:7b\"") && body.Contains("\"stream\":true");
        if (++Pulls == 1) return Json("{\"error\":\"fixture interruption\"}\n");
        Installed = true;
        return Json("{\"status\":\"pulling\",\"completed\":10,\"total\":20}\n{\"status\":\"success\"}\n");
    }

    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window, int msg, IntPtr wParam, IntPtr lParam);

    // Only the mock test host's exact modal dialog is eligible for a response.
    public void Answer(bool accept) {
        DialogResult = 0;
        int id = Process.GetCurrentProcess().Id;
        Task.Run(() => {
            for (int i=0; i<200; i++) {
                IntPtr h = FindWindow("#32770", "安装可选的本地模型");
                uint pid;
                if (h != IntPtr.Zero && GetWindowThreadProcessId(h, out pid) != 0 && pid == id) {
                    int choice = accept ? 1 : 2;
                    DialogResult = PostMessage(h, 0x111, new IntPtr(choice), IntPtr.Zero) ? choice : -1;
                    return;
                }
                Thread.Sleep(25);
            }
            DialogResult = -1;
        });
    }
}
