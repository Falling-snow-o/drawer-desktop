using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BoxRun;

internal static class Cleanup
{
    public static HashSet<string> DrawerNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var reg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".boxrun", "boxes.json");
            if (!File.Exists(reg)) return names;
            using var doc = JsonDocument.Parse(File.ReadAllText(reg));
            if (doc.RootElement.TryGetProperty("boxes", out var boxes))
                foreach (var b in boxes.EnumerateArray())
                    if (b.TryGetProperty("name", out var n) && n.GetString() is { } s)
                        names.Add(s);
        }
        catch { }
        return names;
    }

    public static bool AnyDrawerRunning()
    {
        var names = DrawerNames();
        return names.Count > 0 && WslRunning().Any(names.Contains);
    }

    /// <summary>停掉所有抽屉；只剩抽屉时关闭 WSL 虚拟机。返回是否执行了 wsl --shutdown。</summary>
    public static bool StopAllDrawers()
    {
        try
        {
            var names = DrawerNames();
            foreach (var name in WslRunning())
                if (names.Contains(name))
                    RunWsl(6000, "--terminate", name);

            var left = WslRunning();
            var onlyDrawers = left.All(n => names.Contains(n));
            if (onlyDrawers)
            {
                RunWsl(8000, "--shutdown");
                return true;
            }
        }
        catch { }
        return false;
    }

    private static void RunWsl(int timeoutMs, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("wsl.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.Unicode,
                StandardErrorEncoding = System.Text.Encoding.Unicode
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit(timeoutMs);
        }
        catch { }
    }

    public static List<string> WslRunning()
    {
        var list = new List<string>();
        try
        {
            var psi = new ProcessStartInfo("wsl.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.Unicode
            };
            psi.ArgumentList.Add("-l");
            psi.ArgumentList.Add("--running");
            psi.ArgumentList.Add("-q");
            using var p = Process.Start(psi);
            if (p == null) return list;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            foreach (var part in text.Split('\n'))
            {
                var s = part.Replace("\0", "").Trim();
                if (s.Length > 0) list.Add(s);
            }
        }
        catch { }
        return list;
    }
}
