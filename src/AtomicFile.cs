using System;
using System.IO;

// Write a complete file beside the original before publishing it.
internal static class AtomicFile {
    // Missing or inaccessible preferences use defaults. User-authored files report errors separately.
    internal static string ReadSetting(string path) {
        try { return File.Exists(path) ? File.ReadAllText(path) : ""; }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }
    internal static void Commit(string temp, string path) {
        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
    }
    internal static void Save(string path, string text) { Write(path, temp => File.WriteAllText(temp, text)); }
    internal static void Write(string path, Action<string> write) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            write(temp);
            Commit(temp, path);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
