using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace PhoneBox.Agent;

/// <summary>System tray icon: status, settings, logs, start with Windows, quit.</summary>
public sealed class Tray : IHostedService
{
    private readonly string SettingsUrl;

    private readonly IHostApplicationLifetime _life;
    private readonly AdbReverse _adb;
    private Thread? _thread;
    private ApplicationContext? _ctx;
    private Control? _invoker;
    private NotifyIcon? _icon;

    public Tray(IHostApplicationLifetime life, AdbReverse adb, AgentEndpoint endpoint)
    {
        SettingsUrl = endpoint.SettingsUrl;
        _life = life;
        _adb = adb;
    }

    public Task StartAsync(CancellationToken ct)
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "tray" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        try { _invoker?.BeginInvoke(() => { if (_icon != null) _icon.Visible = false; _ctx?.ExitThread(); }); } catch { }
        return Task.CompletedTask;
    }

    private void Run()
    {
        EnsureAutostart();
        Application.EnableVisualStyles();
        // Invisible control used to marshal calls onto this UI thread (its handle is created here).
        var host = new Control();
        _ = host.Handle;
        _invoker = host;
        _ctx = new ApplicationContext();

        using var iconStream = AppPaths.Resource("phonebox.ico");
        var status = new ToolStripMenuItem { Enabled = false };
        var autostart = new ToolStripMenuItem("Start with Windows");
        autostart.Click += (_, _) => { ToggleAutostart(); autostart.Checked = File.Exists(AppPaths.StartupShortcut); };

        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Renderer = new GlassMenuRenderer(),
            BackColor = Color.FromArgb(8, 8, 8),
            ForeColor = Color.FromArgb(255, 255, 255),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
            Padding = new Padding(4),
        };
        menu.Items.Add(new ToolStripMenuItem($"HyperDesk {AppPaths.Version}") { Enabled = false });
        menu.Items.Add(status);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Open HyperDesk…", null, (_, _) => OpenAppWindow(SettingsUrl)) { Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add("Open panel on phone", null, async (_, _) => await _adb.OpenPanelAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Edit config.json", null, (_, _) => Open("notepad.exe", AppPaths.ConfigPath));
        menu.Items.Add("Open log", null, (_, _) => Open("notepad.exe", AppPaths.LogPath));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(autostart);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => _life.StopApplication());
        menu.Opening += (_, _) =>
        {
            var paired = PairingSecurityService.GetPairedDevice();
            status.Text = paired != null && ApprovalStore.PhoneConnected
                ? $"Phone connected ({paired.DeviceName} · {paired.Route})"
                : paired != null ? $"Waiting for {paired.DeviceName}" : "No phone paired — scan QR";
            autostart.Checked = File.Exists(AppPaths.StartupShortcut);
        };

        _icon = new NotifyIcon
        {
            Icon = iconStream is null ? SystemIcons.Application : new Icon(iconStream, 32, 32),
            Text = "HyperDesk",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => OpenAppWindow(SettingsUrl);
        _adb.StateChanged += () =>
        {
            try
            {
                var paired = PairingSecurityService.GetPairedDevice();
                var text = paired != null && ApprovalStore.PhoneConnected
                    ? $"HyperDesk — {paired.DeviceName} connected"
                    : "HyperDesk — waiting for phone";
                host.BeginInvoke(() => _icon.Text = text.Length > 63 ? text[..63] : text);
            }
            catch { }
        };

        Application.Run(_ctx);
        _icon.Visible = false;
        _icon.Dispose();
    }

    /// <summary>Opens the Liquid Glass dashboard as a dedicated standalone app window (Edge/Chrome --app), falling back to default browser.</summary>
    public static void OpenAppWindow(string url)
    {
        try
        {
            string[] candidates =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe"),
            ];
            var browser = candidates.FirstOrDefault(File.Exists);
            if (browser is not null)
            {
                var profileDir = Path.Combine(AppPaths.LocalDir, "ui-profile");
                Process.Start(new ProcessStartInfo(browser)
                {
                    Arguments = $"--app={url} --user-data-dir=\"{profileDir}\" --window-size=1280,840",
                    UseShellExecute = false,
                });
                return;
            }
        }
        catch { }
        OpenUrl(url);
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private static void Open(string app, string path)
    {
        try { Process.Start(new ProcessStartInfo(app, $"\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    public static void EnsureAutostart()
    {
        try
        {
            if (!File.Exists(AppPaths.StartupShortcut) && !string.IsNullOrEmpty(Environment.ProcessPath))
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType is not null)
                {
                    dynamic shell = Activator.CreateInstance(shellType)!;
                    dynamic lnk = shell.CreateShortcut(AppPaths.StartupShortcut);
                    lnk.TargetPath = Environment.ProcessPath;
                    lnk.Arguments = "--tray";
                    lnk.WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath);
                    lnk.Description = "HyperDesk agent";
                    lnk.Save();
                }
            }
        }
        catch { }
    }

    /// <summary>Adds/removes a Startup-folder shortcut (only when the user clicks the menu item).</summary>
    private static void ToggleAutostart()
    {
        try
        {
            if (File.Exists(AppPaths.StartupShortcut)) { File.Delete(AppPaths.StartupShortcut); return; }
            var shellType = Type.GetTypeFromProgID("WScript.Shell")!;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic lnk = shell.CreateShortcut(AppPaths.StartupShortcut);
            lnk.TargetPath = Environment.ProcessPath;
            lnk.Arguments = "--tray";
            lnk.WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath);
            lnk.Description = "HyperDesk agent";
            lnk.Save();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not change the startup shortcut: " + ex.Message, "HyperDesk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private sealed class GlassMenuRenderer : ToolStripProfessionalRenderer
    {
        public GlassMenuRenderer() : base(new GlassColorTable()) { RoundedEdges = true; }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Color.FromArgb(50, 255, 255, 255));
            e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var rect = new Rectangle(4, 2, e.Item.Width - 8, e.Item.Height - 4);
            if (e.Item.Selected && e.Item.Enabled)
            {
                using var brush = new SolidBrush(Color.FromArgb(32, 255, 255, 255));
                using var pen = new Pen(Color.FromArgb(90, 255, 255, 255));
                e.Graphics.FillRectangle(brush, rect);
                e.Graphics.DrawRectangle(pen, rect);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.FromArgb(255, 255, 255) : Color.FromArgb(148, 148, 156);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var y = e.Item.Height / 2;
            using var pen = new Pen(Color.FromArgb(32, 255, 255, 255));
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }
    }

    private sealed class GlassColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(8, 8, 8);
        public override Color MenuBorder => Color.FromArgb(50, 255, 255, 255);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Color.FromArgb(32, 255, 255, 255);
    }
}
