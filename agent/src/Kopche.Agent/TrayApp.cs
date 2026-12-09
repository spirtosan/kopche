using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Kopche.Core.Config;
using Kopche.Core.Hosting;

namespace Kopche.Agent;

/// <summary>Tray icon + menu. No windows (game-friendly).</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly AgentHost _host;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _status;
    private readonly ToolStripMenuItem _dryRun;
    private readonly SynchronizationContext _ui;
    private readonly ToolStripMenuItem _devices;
    private PairWindow? _pairWindow;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _showWait;
    private readonly DateTime _started = DateTime.UtcNow;

    /// <summary>Set by a second copy started by hand: show the "already running" balloon.</summary>
    public const string ShowEventName = @"Local\Kopche.Agent.Show";

    /// <param name="quiet">Started by Windows at sign-in: no "Kopche is running" balloon.</param>
    /// <param name="restarted">Started by "Restart Kopche": a "Kopche restarted" balloon instead.</param>
    public TrayApp(AgentHost host, bool showPairing = false, bool quiet = false, bool restarted = false)
    {
        _host = host;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _status = new ToolStripMenuItem { Enabled = false };
        _dryRun = new ToolStripMenuItem(Strings.Get("MenuDryRun")) { CheckOnClick = true, Checked = host.Options.DryRun };
        _dryRun.CheckedChanged += (_, _) => host.Options.DryRun = _dryRun.Checked;

        var menu = new ContextMenuStrip();
        // M18: a file was broken at start-up and moved aside; this stays at the top until the next start.
        if (host.Options.StartupRescues.Count > 0)
        {
            var problem = new ToolStripMenuItem("⚠ " + Strings.Get("MenuStartupProblem"), null, (_, _) => ShowStartupProblems());
            problem.Font = new Font(problem.Font, FontStyle.Bold);
            menu.Items.Add(problem);
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(_status);
        menu.Items.Add(new ToolStripMenuItem(Strings.Get("StatusListening", host.Port)) { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        if (host.EditorUrl is { } editUrl)
        {
            var edit = new ToolStripMenuItem(Strings.Get("MenuEditKeys"), null, (_, _) => Open(editUrl));
            edit.Font = new Font(edit.Font, FontStyle.Bold); // also what a double-click on the icon does
            menu.Items.Add(edit);
            // The editor's Settings page: risky actions on/off, language, Restart.
            menu.Items.Add(Strings.Get("MenuSettings"), null, (_, _) => Open(WithView(editUrl, "settings")));
            // M22: only while the USB cable has no adb (the Settings page offers Google's).
            if (host.Services.GetService(typeof(Kopche.Core.Network.UsbHelper)) is Kopche.Core.Network.UsbHelper usb)
            {
                var usbItem = new ToolStripMenuItem(Strings.Get("MenuUsbSetup"), null, (_, _) => Open(WithView(editUrl, "settings")));
                menu.Items.Add(usbItem);
                menu.Opening += (_, _) => usbItem.Visible = usb.Status == "missing";
            }
        }
        menu.Items.Add(Strings.Get("MenuPair"), null, (_, _) => ShowPairWindow());
        if (host.GuideUrl is { } guideUrl) menu.Items.Add(Strings.Get("MenuGuide"), null, (_, _) => Open(guideUrl));
        _devices = new ToolStripMenuItem(Strings.Get("MenuDevices"));
        _devices.DropDownOpening += (_, _) => RebuildDevices();
        _devices.DropDownItems.Add(new ToolStripMenuItem(Strings.Get("MenuNoDevices")) { Enabled = false });
        menu.Items.Add(_devices);
        if (host.Services.GetService(typeof(Kopche.Core.Backup.BackupService)) is Kopche.Core.Backup.BackupService backups)
        {
            var bk = new ToolStripMenuItem(Strings.Get("MenuBackups"));
            bk.DropDownItems.Add(Strings.Get("MenuSavePoint"), null, async (_, _) =>
            {
                try
                {
                    await Task.Run(() => backups.SaveNowAsync(null));
                    _icon.ShowBalloonTip(3000, "Kopche", Strings.Get("PointSaved"), ToolTipIcon.None);
                }
                catch (Exception e) { Serilog.Log.Warning(e, "Save restore point failed"); MessageBox.Show(e.Message, "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            });
            if (host.EditorUrl is { } pointsUrl)
                bk.DropDownItems.Add(Strings.Get("MenuRestorePoints"), null, (_, _) => Open(WithView(pointsUrl, "backups")));
            bk.DropDownItems.Add(new ToolStripSeparator());
            bk.DropDownItems.Add(Strings.Get("MenuExport"), null, (_, _) => Export(backups));
            bk.DropDownItems.Add(Strings.Get("MenuImport"), null, (_, _) => Import(backups));
            if (backups.Obs != null)
            {
                bk.DropDownItems.Add(Strings.Get("MenuPutBackObs"), null, (_, _) => PutBackObs(backups));
                host.TrayOpen = item =>
                {
                    if (item != "putback-obs") return false;
                    _ui.Post(_ => PutBackObs(backups), null);
                    return true;
                };
            }
            if (host.Services.GetService(typeof(Kopche.Core.Backup.AutoCopy)) is Kopche.Core.Backup.AutoCopy autoCopy)
            {
                bk.DropDownItems.Add(new ToolStripSeparator());
                var auto = new ToolStripMenuItem(Strings.Get("MenuAutoCopy"), null, (_, _) => ChooseAutoCopy(autoCopy));
                bk.DropDownItems.Add(auto);
                bk.DropDownOpening += (_, _) => auto.Checked = autoCopy.Folder != null;
                autoCopy.Missed += folder => _ui.Post(_ => _icon.ShowBalloonTip(8000, "Kopche", Strings.Get("AutoCopyMissed", folder), ToolTipIcon.Warning), null);
            }
            menu.Items.Add(bk);
        }
        menu.Items.Add(new ToolStripSeparator());
        if (host.Services.GetService(typeof(StartAtLogin)) is StartAtLogin autoStart)
        {
            var startItem = new ToolStripMenuItem(Strings.Get("MenuStartWithWindows")) { Checked = autoStart.IsOn };
            startItem.Click += (_, _) =>
            {
                try { autoStart.Set(!autoStart.IsOn); }
                catch (Exception e) { Serilog.Log.Warning(e, "Start with Windows: could not change the Run key"); }
                startItem.Checked = autoStart.IsOn;
            };
            // Read again on every open: it can also be switched off in Task Manager â†’ Startup apps.
            menu.Opening += (_, _) => startItem.Checked = autoStart.IsOn;
            menu.Items.Add(startItem);
        }
        menu.Items.Add(_dryRun);
        menu.Items.Add(Strings.Get("MenuOpenConfig"), null, (_, _) => Open(host.Options.ConfigDir));
        menu.Items.Add(Strings.Get("MenuOpenLogs"), null, (_, _) => Open(host.Options.LogsDir));
        // CPU temperature needs the elevated helper: this asks (UAC) again, also after an earlier "no".
        menu.Items.Add(Strings.Get("MenuCpuTemp"), null, (_, _) =>
            ((Kopche.Core.Platform.ISensorSetup?)host.Services.GetService(typeof(Kopche.Core.Platform.ISensorSetup)))?.Offer(askAgain: true));
        menu.Items.Add(new ToolStripSeparator());
        // A new copy with the same start options; a settings.json with a mistake is said, not restarted into.
        menu.Items.Add(Strings.Get("MenuRestart"), null, (_, _) =>
        {
            if (host.RequestRestart(Locale) is { } problem)
                MessageBox.Show(problem, "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        });
        menu.Items.Add(Strings.Get("MenuQuit"), null, (_, _) => ExitThread());

        _icon = new NotifyIcon { Icon = MakeIcon(), ContextMenuStrip = menu, Visible = true };
        if (host.EditorUrl is { } url) _icon.DoubleClick += (_, _) => Open(url);
        host.Server.SessionsChanged += () => _ui.Post(_ => UpdateStatus(), null);
        host.QuitRequested += () => _ui.Post(_ => ExitThread(), null); // /test/quit uses the same path as the menu
        host.RestartRequested += () => _ui.Post(_ => ExitThread(), null); // Program then starts the new copy
        UpdateStatus();
        if (host.Options.StartupRescues.Count > 0)
        {
            // Shown even at sign-in: the person needs to know a file of theirs was moved aside. A click shows it all.
            var first = Kopche.Core.Config.ConfigRescue.Text(host.Options.StartupRescues[0], Locale);
            _icon.BalloonTipClicked += (_, _) => ShowStartupProblems();
            _icon.ShowBalloonTip(15000, "Kopche", first.Length > 250 ? first[..249] + "…" : first, ToolTipIcon.Warning);
        }
        else if (restarted)
            _icon.ShowBalloonTip(3000, "Kopche", Strings.Get("BalloonRestarted"), ToolTipIcon.None);
        else if (!quiet)
            _icon.ShowBalloonTip(3000, "Kopche", Strings.Get("BalloonStarted", Kopche.Core.Network.NetworkInfo.LanAddresses().FirstOrDefault() ?? "127.0.0.1", host.Port), ToolTipIcon.None);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => _ui.Post(_ =>
        {
            // Two copies started together at sign-in (Run key + an old Startup shortcut): stay quiet.
            if (DateTime.UtcNow - _started > TimeSpan.FromMinutes(2))
                _icon.ShowBalloonTip(3000, "Kopche", Strings.Get("AlreadyRunning"), ToolTipIcon.None);
        }, null), null, Timeout.Infinite, executeOnlyOnce: false);
        if (showPairing) ShowPairWindow();
        host.TrayPicture = path =>
        {
            var done = new TaskCompletionSource<bool>();
            _ui.Post(_ => { try { SaveMenuPicture(path); done.SetResult(true); } catch (Exception e) { done.SetException(e); } }, null);
            return done.Task.Wait(5000) && done.Task.Result;
        };
    }

    /// <summary>The tray menu as a picture (guide screenshots, tools/guide-shots.ps1): drawn without opening it.</summary>
    private void SaveMenuPicture(string path)
    {
        var menu = _icon.ContextMenuStrip!;
        UpdateStatus();
        _dryRun.Checked = _host.Options.DryRun;
        menu.CreateControl();
        menu.PerformLayout();
        var size = menu.PreferredSize;
        menu.Size = size;
        using var bmp = new Bitmap(size.Width, size.Height);
        menu.DrawToBitmap(bmp, new Rectangle(Point.Empty, size));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    /// <summary>"…/edit?lang=bg#secret" → "…/edit?lang=bg&amp;view=backups#secret" (the secret stays in the hash).</summary>
    internal static string WithView(string url, string view)
    {
        var hash = url.IndexOf('#');
        var (head, tail) = hash < 0 ? (url, "") : (url[..hash], url[hash..]);
        return head + (head.Contains('?') ? "&" : "?") + "view=" + view + tail;
    }

    /// <summary>M18: every file that was moved aside at start-up, then "Open the Kopche folder?".</summary>
    private void ShowStartupProblems()
    {
        var text = string.Join("\n\n", _host.Options.StartupRescues.Select(r => Kopche.Core.Config.ConfigRescue.Text(r, Locale)));
        if (MessageBox.Show(text + "\n\n" + Strings.Get("AskOpenFolder"), "Kopche", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            Open(_host.Options.ConfigDir);
    }

    private static string Locale => System.Globalization.CultureInfo.CurrentUICulture.Name;

    /// <summary>Tray → Backups → Automatic backup copy…: a cloud folder found on this PC, another folder, or off.</summary>
    private void ChooseAutoCopy(Kopche.Core.Backup.AutoCopy autoCopy)
    {
        var page = new TaskDialogPage
        {
            Caption = "Kopche", Heading = Strings.Get("AutoCopyHeading"),
            Text = Strings.Get("AutoCopyText", autoCopy.Folder ?? Strings.Get("AutoCopyOff")),
            AllowCancel = true,
        };
        var suggested = new Dictionary<TaskDialogButton, string>();
        foreach (var (name, folder) in Kopche.Core.Backup.AutoCopy.Suggestions())
        {
            var b = new TaskDialogButton(name);
            suggested[b] = folder;
            page.Buttons.Add(b);
        }
        var choose = new TaskDialogButton(Strings.Get("AutoCopyChoose"));
        var off = new TaskDialogButton(Strings.Get("AutoCopyTurnOff"));
        page.Buttons.Add(choose);
        if (autoCopy.Folder != null) page.Buttons.Add(off);
        page.Buttons.Add(TaskDialogButton.Cancel);
        var answer = TaskDialog.ShowDialog(page);
        string? target = null;
        if (answer == off) { autoCopy.SetFolder(null); return; }
        if (suggested.TryGetValue(answer, out var f)) target = f;
        else if (answer == choose)
        {
            using var pick = new FolderBrowserDialog { Description = Strings.Get("AutoCopyHeading"), UseDescriptionForTitle = true, SelectedPath = autoCopy.Folder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            if (pick.ShowDialog() != DialogResult.OK) return;
            target = pick.SelectedPath;
        }
        if (target == null) return;
        try { Directory.CreateDirectory(target); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(Strings.Get("ExportFailed", e.Message), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        Task.Run(() => autoCopy.SetFolder(target));   // the first copy is written now, off the tray's thread
        _icon.ShowBalloonTip(4000, "Kopche", Strings.Get("AutoCopyOn", target), ToolTipIcon.None);
    }

    private void Export(Kopche.Core.Backup.BackupService backups)
    {
        var page = new TaskDialogPage
        {
            Caption = "Kopche", Heading = Strings.Get("ExportHeading"), Text = Strings.Get("ExportText"),
            Verification = new TaskDialogVerificationCheckBox(Strings.Get("ExportPoints")),
            Buttons = { new TaskDialogButton(Strings.Get("ExportButton")), TaskDialogButton.Cancel },
            AllowCancel = true,
        };
        if (TaskDialog.ShowDialog(page) == TaskDialogButton.Cancel) return;
        using var save = new SaveFileDialog
        {
            FileName = Kopche.Core.Backup.BackupService.ExportFileName(DateTimeOffset.Now), Filter = Strings.Get("FileFilter"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), OverwritePrompt = true,
        };
        if (save.ShowDialog() != DialogResult.OK) return;
        try
        {
            backups.ExportTo(save.FileName, page.Verification.Checked);
            _icon.ShowBalloonTip(3000, "Kopche", Strings.Get("ExportDone", Path.GetFileName(save.FileName)), ToolTipIcon.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Strings.Get("ExportFailed", e.Message), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async void Import(Kopche.Core.Backup.BackupService backups)
    {
        using var pick = new OpenFileDialog { Filter = Strings.Get("FileFilter"), InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (pick.ShowDialog() != DialogResult.OK) return;
        Kopche.Core.Backup.ArchiveContents contents;
        try { contents = Kopche.Core.Backup.BackupService.Open(await File.ReadAllBytesAsync(pick.FileName)); }
        catch (Kopche.Core.Backup.BackupException e) { MessageBox.Show(Kopche.Core.Backup.BackupService.ErrorText(e, Locale), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        catch (IOException e) { MessageBox.Show(e.Message, "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        var page = new TaskDialogPage
        {
            Caption = "Kopche", Heading = Strings.Get("ImportHeading"),
            Text = Strings.Get("ImportText", Kopche.Core.Backup.BackupService.Describe(contents, Locale)),
            Buttons = { new TaskDialogButton(Strings.Get("ImportButton")), new TaskDialogButton(Strings.Get("ImportMerge")), TaskDialogButton.Cancel },
            AllowCancel = true,
        };
        if (contents.Points.Count > 0) page.Verification = new TaskDialogVerificationCheckBox(Strings.Get("ImportPoints", contents.Points.Count)) { Checked = true };
        var choice = TaskDialog.ShowDialog(page);
        if (choice == TaskDialogButton.Cancel) return;
        if (choice.Text == Strings.Get("ImportMerge"))
        {
            // M21: the PC editor shows the file's tabs and keys to tick.
            if (_host.EditorUrl is { } url) Open(WithView(url, "import&token=" + Kopche.Core.Editor.BackupWeb.Offer(contents)));
            return;
        }
        try
        {
            var withPoints = page.Verification?.Checked == true;
            await Task.Run(() => backups.ImportAsync(contents, withPoints));
            _icon.ShowBalloonTip(4000, "Kopche", Strings.Get("ImportDone"), ToolTipIcon.None);
        }
        catch (Kopche.Core.Backup.BackupException e) { MessageBox.Show(Kopche.Core.Backup.BackupService.ErrorText(e, Locale), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    /// <summary>
    /// Tray → Backups → Put back OBS…: the newest restore point or weekly copy with OBS in it (or a file), after an OBS
    /// reinstall. OBS must be closed: while it runs, the person is asked to close it and try again.
    /// </summary>
    private async void PutBackObs(Kopche.Core.Backup.BackupService backups)
    {
        var copyFolder = (_host.Services.GetService(typeof(Kopche.Core.Backup.AutoCopy)) as Kopche.Core.Backup.AutoCopy)?.Folder;
        var found = await Task.Run(() => backups.NewestObs(copyFolder, Locale));
        var page = new TaskDialogPage { Caption = "Kopche", Heading = Strings.Get("ObsBackHeading"), AllowCancel = true };
        var useFound = new TaskDialogButton(Strings.Get("ObsBackThis"));
        var pickFile = new TaskDialogButton(Strings.Get("ObsBackFile"));
        if (found != null)
        {
            var when = found.Created.LocalDateTime.ToString("g", System.Globalization.CultureInfo.CurrentCulture);
            page.Text = Strings.Get("ObsBackText", found.Label, when, found.Files);
            page.Buttons.Add(useFound);
        }
        else page.Text = Strings.Get("ObsBackNone");
        page.Buttons.Add(pickFile);
        page.Buttons.Add(TaskDialogButton.Cancel);
        var choice = TaskDialog.ShowDialog(page);
        if (choice != useFound && choice != pickFile) return;

        Func<Kopche.Core.Backup.ObsBackup.Restored> restore;
        if (choice == useFound) restore = () => backups.RestoreObs(found!);
        else
        {
            using var pick = new OpenFileDialog { Filter = Strings.Get("FileFilter"), InitialDirectory = copyFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
            if (pick.ShowDialog() != DialogResult.OK) return;
            Kopche.Core.Backup.ArchiveContents contents;
            try { contents = Kopche.Core.Backup.BackupService.Open(await File.ReadAllBytesAsync(pick.FileName)); }
            catch (Kopche.Core.Backup.BackupException e) { MessageBox.Show(Kopche.Core.Backup.BackupService.ErrorText(e, Locale), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            catch (IOException e) { MessageBox.Show(e.Message, "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            restore = () => backups.RestoreObs(contents);
        }

        while (true)
        {
            try
            {
                var r = await Task.Run(restore);
                MessageBox.Show(Strings.Get("ObsBackDone", r.Config, r.Files, r.Stream, r.SafetyCopy), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            catch (Kopche.Core.Backup.BackupException e) when (e.Code == "backup.obs-running")
            {
                var retry = new TaskDialogButton(Strings.Get("ObsBackRetry"));
                var ask = new TaskDialogPage
                {
                    Caption = "Kopche", Heading = Strings.Get("ObsBackHeading"), Text = Strings.Get("ObsBackClose"),
                    Icon = TaskDialogIcon.Warning, Buttons = { retry, TaskDialogButton.Cancel }, AllowCancel = true,
                };
                if (TaskDialog.ShowDialog(ask) != retry) return;
            }
            catch (Kopche.Core.Backup.BackupException e) { MessageBox.Show(Kopche.Core.Backup.BackupService.ErrorText(e, Locale), "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(e.Message, "Kopche", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        }
    }

    private void ShowPairWindow()
    {
        if (_pairWindow is { IsDisposed: false }) { _pairWindow.Activate(); return; }
        _pairWindow = new PairWindow(_host.Server);
        _pairWindow.Show();
    }

    private void RebuildDevices()
    {
        _devices.DropDownItems.Clear();
        var online = _host.Server.ConnectedDeviceIds.ToHashSet();
        var all = _host.Server.Registry.All;
        if (all.Count == 0) _devices.DropDownItems.Add(new ToolStripMenuItem(Strings.Get("MenuNoDevices")) { Enabled = false });
        foreach (var d in all)
        {
            var status = online.Contains(d.DeviceId) ? Strings.Get("DeviceOnline")
                : Strings.Get("DeviceOffline", d.LastSeen?.ToLocalTime().ToString("g") ?? "—");
            var item = new ToolStripMenuItem($"{d.Name}  ({status})");
            var id = d.DeviceId;
            var name = d.Name;
            item.DropDownItems.Add(Strings.Get("MenuRemove"), null, (_, _) =>
            {
                if (MessageBox.Show(Strings.Get("ConfirmRemove", name), "Kopche", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    _host.Server.Revoke(id);
            });
            _devices.DropDownItems.Add(item);
        }
    }

    private void UpdateStatus()
    {
        var n = _host.Server.ConnectedDeviceIds.Count;
        var text = n == 0 ? Strings.Get("StatusNoDecks") : Strings.Get("StatusDecks", n);
        _status.Text = text;
        _icon.Text = $"Kopche — {text}";
    }

    private static void Open(string dir)
    {
        if (!dir.StartsWith("http")) Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    /// <summary>Draws the tray icon: a rounded dark key with a red dot (no binary assets needed).</summary>
    private static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var path = new GraphicsPath();
            const int r = 9;
            path.AddArc(1, 1, r * 2, r * 2, 180, 90);
            path.AddArc(30 - r * 2, 1, r * 2, r * 2, 270, 90);
            path.AddArc(30 - r * 2, 30 - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(1, 30 - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(0x1C, 0x1E, 0x24));
            g.FillPath(fill, path);
            using var border = new Pen(Color.FromArgb(0xE6, 0xE8, 0xEE), 2);
            g.DrawPath(border, path);
            using var dot = new SolidBrush(Color.FromArgb(0xE5, 0x48, 0x4D));
            g.FillEllipse(dot, 10, 10, 12, 12);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _showWait.Unregister(null);
        _showEvent.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
