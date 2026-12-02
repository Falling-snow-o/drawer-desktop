using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Globalization;

namespace BoxRun;
public partial class MainWindow
{

    private void InitTray()
    {
        try
        {
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath),
                Text = "Drawer Desktop",
                Visible = true
            };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("显示窗口", null, (_, _) => RestoreFromTray());
            menu.Items.Add("释放内存（停止所有抽屉）", null, async (_, _) =>
            {
                if (!Cleanup.AnyDrawerRunning())
                {
                    MessageBox.Show("现在没有正在运行的抽屉。", "释放内存");
                    return;
                }
                var ok = MessageBox.Show("停止所有抽屉并释放内存？", "释放内存",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (ok != MessageBoxResult.Yes) return;
                var shutdown = await System.Threading.Tasks.Task.Run(() => Cleanup.StopAllDrawers());
                Log("[内存] " + (shutdown ? "已停止所有抽屉并关闭 WSL" : "已停止所有抽屉；检测到其它 WSL 发行版，未关闭 WSL"));
                MessageBox.Show(shutdown
                    ? "已停止所有抽屉，WSL 内存已释放。"
                    : "已停止所有抽屉。检测到其它 WSL 发行版（如 Docker），未关闭 WSL 虚拟机。", "释放内存");
            });
            menu.Items.Add("退出（停止所有抽屉）", null, (_, _) => { _reallyExit = true; Close(); });
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (_, _) => RestoreFromTray();
        }
        catch { }
    }


    public void ShowFromTray() => RestoreFromTray();


    private void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        Activate();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);


    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private class MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
        public MemoryStatusEx() { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MemoryStatusEx)); }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx lpBuffer);

    private static double FreeMemoryGb()
    {
        try
        {
            var m = new MemoryStatusEx();
            if (GlobalMemoryStatusEx(m)) return m.ullAvailPhys / 1024.0 / 1024.0 / 1024.0;
        }
        catch { }
        return 99;
    }

    private void TryAcrylic()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            int v = 3;
            if (DwmSetWindowAttribute(hwnd, 38, ref v, 4) == 0)
            {
                Background = Brushes.Transparent;
                if (Content is Panel root) root.Opacity = 0.92;
            }
        }
        catch { }
    }


    private async void IdleTick(object sender, EventArgs e)
    {
        if (_busy || SelectedBox == null || IdleChk.IsChecked != true) return;
        bool running = _hasInfo && _info.TryGetProperty("running", out var r) && r.ValueKind == JsonValueKind.True;
        if (!running) return;
        if ((DateTime.Now - _lastActive).TotalMinutes < 5) return;

        // 桌面 / 图形窗口开着时不要自动停，否则会变成灰黑屏
        try
        {
            var box = SelectedBox;
            var raw = await CaptureAsync("api", "gui-active", box);
            using var doc = JsonDocument.Parse(ExtractJson(raw));
            if (doc.RootElement.TryGetProperty("active", out var a) && a.ValueKind == JsonValueKind.True)
            {
                _lastActive = DateTime.Now;   // 重新计时，5 分钟后再看
                return;
            }
        }
        catch { }

        Log("空闲 5 分钟，自动停止");
        await RunActionAsync("down", SelectedBox);
    }


    private void FullBtn_Click(object sender, RoutedEventArgs e) => ToggleFull();


    private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        // 点 X 关闭：有抽屉在跑时先问要不要停掉并释放内存
        if (!_reallyExit)
        {
            if (!Cleanup.AnyDrawerRunning())
            {
                _reallyExit = true;
            }
            else
            {
                var choice = MessageBox.Show(this,
                    "关闭窗口会停止所有抽屉并释放内存。\n\n是：停止抽屉并退出\n否：最小化到托盘（抽屉继续运行）",
                    "关闭 Drawer", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (choice == MessageBoxResult.Cancel) { e.Cancel = true; return; }
                if (choice == MessageBoxResult.No)
                {
                    e.Cancel = true;
                    Hide();
                    ShowInTaskbar = false;
                    return;
                }
                _reallyExit = true;
            }
        }

        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
        StopClipboardSync();

        if (_busy) { e.Cancel = true; MessageBox.Show(this, "还有操作在执行，等它结束再关。", "Drawer Desktop"); return; }

        try { _client?.Dispose(); } catch { }

        // 真正退出时：停掉所有正在运行的抽屉，并在没有其它发行版时关掉 WSL 虚拟机
        Cleanup.StopAllDrawers();
    }
}
