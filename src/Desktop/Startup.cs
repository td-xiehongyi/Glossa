using System;
using System.IO;
using Microsoft.Win32;

internal static class AutoStart {
    internal const string DefaultKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ValueName = "Glossa";

    internal static string ExecutablePath {
        get { return Path.GetFullPath(System.Windows.Forms.Application.ExecutablePath); }
    }

    internal static string FormatCommand(string exePath) {
        return "\"" + Path.GetFullPath(exePath) + "\"";
    }

    internal static bool IsEnabled(string keyPath = DefaultKey) {
        try {
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath, false)) {
                if (key == null) return false;
                var raw = key.GetValue(ValueName) as string;
                if (String.IsNullOrWhiteSpace(raw)) return false;
                string trimmed = raw.Trim();
                if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[trimmed.Length - 1] == '"')
                    trimmed = trimmed.Substring(1, trimmed.Length - 2);
                return File.Exists(trimmed);
            }
        } catch (Exception) { return false; }
    }

    internal static void SetEnabled(bool enabled, string exePath = null, string keyPath = DefaultKey) {
        using (var key = Registry.CurrentUser.CreateSubKey(keyPath)) {
            if (key == null) throw new UnauthorizedAccessException("无法打开当前用户的启动项注册表。");
            if (enabled) key.SetValue(ValueName, FormatCommand(exePath ?? ExecutablePath), RegistryValueKind.String);
            else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
        }
    }
}
