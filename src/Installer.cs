// StreamReattach-Installer. SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("StreamReattach Installer")]
[assembly: AssemblyProduct("StreamReattach Installer")]
[assembly: AssemblyVersion("1.0.4.0")]

static class Program {
    [STAThread]
    static void Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // --build-only <folder>: everything except touching Discord, for testing
        bool buildOnly = args.Length == 2 && args[0] == "--build-only";
        string dir = buildOnly ? Path.GetFullPath(args[1]) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Vencord-StreamReattach");
        Application.Run(new InstallerForm(dir, buildOnly));
    }
}

class SetupException : Exception { public SetupException(string message) : base(message) { } }

class ActivityBar : Control {
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 16 };
    float position;
    float fill;

    public ActivityBar() {
        DoubleBuffered = true;
        timer.Tick += delegate { position = (position + 0.012f) % 1.3f; Invalidate(); };
    }

    public void Start() { position = 0; timer.Start(); }
    public void Stop(bool full) { timer.Stop(); fill = full ? 1 : 0; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e) {
        using (SolidBrush brush = new SolidBrush(ForeColor)) {
            if (timer.Enabled) e.Graphics.FillRectangle(brush, (position - 0.3f) * Width, 0, 0.3f * Width, Height);
            else e.Graphics.FillRectangle(brush, 0, 0, fill * Width, Height);
        }
    }
}

class InstallerForm : Form {
    const string Repo = "https://github.com/Vendicated/Vencord";
    const int CompactHeight = 520, DetailsHeight = 200;
    static readonly bool German = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    internal static readonly Color Back = Color.FromArgb(24, 26, 32), Surface = Color.FromArgb(35, 38, 47), TextColor = Color.FromArgb(240, 241, 245),
        Muted = Color.FromArgb(160, 165, 178), Accent = Color.FromArgb(45, 190, 165), Error = Color.FromArgb(255, 115, 115);
    static readonly string[] StepNames = {
        T("Git und Node.js prüfen", "Check Git and Node.js"),
        T("Vencord herunterladen", "Download Vencord"),
        T("StreamReattach hinzufügen", "Add StreamReattach"),
        T("Vencord bauen", "Build Vencord"),
        T("In Discord eintragen", "Install into Discord")
    };

    readonly string dir;
    readonly bool buildOnly;
    readonly Label[] icons = new Label[StepNames.Length], names = new Label[StepNames.Length];
    readonly Label status;
    readonly ActivityBar bar;
    readonly Button action;
    readonly LinkLabel detailsLink, copyLink;
    readonly TextBox log;
    Action onAction;
    int step = -1;
    volatile bool working;
    volatile Process current;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    internal static string T(string german, string english) { return German ? german : english; }

    public InstallerForm(string dir, bool buildOnly) {
        this.dir = dir;
        this.buildOnly = buildOnly;

        SuspendLayout();
        Text = "StreamReattach Installer";
        Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
        BackColor = Back;
        ForeColor = TextColor;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, CompactHeight);

        AddLabel("StreamReattach", 28, 20, 464, 38, TextColor).Font = new Font("Segoe UI Semibold", 18f);
        AddLabel(T("Damit dein Discord-Stream auch in Fullscreen-Spielen weiterläuft.", "Keeps your Discord stream running in fullscreen games."), 30, 60, 464, 22, Muted);

        Panel card = new Panel { BackColor = Surface, Bounds = new Rectangle(28, 96, 464, 184) };
        for (int i = 0; i < StepNames.Length; i++) {
            icons[i] = new Label { Bounds = new Rectangle(16, 14 + i * 32, 26, 26), TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI Symbol", 11f) };
            names[i] = new Label { Bounds = new Rectangle(48, 14 + i * 32, 400, 26), TextAlign = ContentAlignment.MiddleLeft, Text = StepNames[i] };
            card.Controls.Add(icons[i]);
            card.Controls.Add(names[i]);
        }
        Controls.Add(card);

        bar = new ActivityBar { Bounds = new Rectangle(28, 292, 464, 4), BackColor = Surface, ForeColor = Accent };
        Controls.Add(bar);
        status = AddLabel("", 28, 306, 464, 104, TextColor);

        action = new Button { Bounds = new Rectangle(28, 420, 464, 44), FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Back, Font = new Font("Segoe UI Semibold", 11f), Cursor = Cursors.Hand };
        action.FlatAppearance.BorderSize = 0;
        action.Click += delegate { if (onAction != null) onAction(); };
        Controls.Add(action);

        detailsLink = AddLink(T("Details anzeigen", "Show details"), 28, 478, 150);
        detailsLink.LinkClicked += delegate { ToggleDetails(); };
        copyLink = AddLink(T("Details kopieren", "Copy details"), 342, 478, 150);
        copyLink.TextAlign = ContentAlignment.TopRight;
        copyLink.Visible = false;
        copyLink.LinkClicked += delegate { if (log.TextLength > 0) Clipboard.SetText(log.Text); };
        LinkLabel nvidiaLink = AddLink(T("Stream bleibt schwarz?", "Stream stays black?"), 178, 478, 164);
        nvidiaLink.TextAlign = ContentAlignment.TopCenter;
        nvidiaLink.Visible = Nvidia.IsAvailable();
        nvidiaLink.LinkClicked += delegate { using (PresentMethodForm form = new PresentMethodForm()) form.ShowDialog(this); };
        log = new TextBox { Bounds = new Rectangle(28, CompactHeight - 10, 464, DetailsHeight - 10), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Surface, ForeColor = Muted, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 8.25f), Visible = false };
        Controls.Add(log);

        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);

        ShowSteps(-1, false);
        status.ForeColor = Muted;
        status.Text = T("Lädt Vencord von ", "Downloads Vencord from ") + Repo.Substring(8) + T(" nach\n", " to\n") + dir + "\n\n" +
            T("Vencord ist kein offizielles Discord-Programm und verstößt gegen Discords Regeln. Das Risiko für deinen Account trägst du selbst.",
              "Vencord is not an official Discord program and violates Discord's terms. You use it at your own risk.");
        SetAction(T("Installieren", "Install"), StartInstall);
        ActiveControl = action;
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        UseDarkTitleBar(Handle);
    }

    internal static void UseDarkTitleBar(IntPtr window) {
        int dark = 1;
        DwmSetWindowAttribute(window, 20, ref dark, 4);
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        base.OnFormClosing(e);
        if (!working) return;
        if (e.CloseReason == CloseReason.UserClosing && MessageBox.Show(this, T("Die Installation läuft noch. Wirklich abbrechen?", "The installation is still running. Cancel it?"), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) {
            e.Cancel = true;
            return;
        }
        Process process = current;
        if (process != null)
            Process.Start(new ProcessStartInfo("taskkill", "/T /F /PID " + process.Id) { UseShellExecute = false, CreateNoWindow = true }).WaitForExit();
        Environment.Exit(1);
    }

    Label AddLabel(string text, int x, int y, int width, int height, Color color) {
        Label label = new Label { Text = text, Bounds = new Rectangle(x, y, width, height), ForeColor = color, UseMnemonic = false };
        Controls.Add(label);
        return label;
    }

    LinkLabel AddLink(string text, int x, int y, int width) {
        LinkLabel link = new LinkLabel { Text = text, Bounds = new Rectangle(x, y, width, 22), LinkColor = Muted, ActiveLinkColor = TextColor, LinkBehavior = LinkBehavior.HoverUnderline };
        Controls.Add(link);
        return link;
    }

    void ToggleDetails() {
        log.Visible = copyLink.Visible = !log.Visible;
        log.ScrollToCaret();
        detailsLink.Text = log.Visible ? T("Details ausblenden", "Hide details") : T("Details anzeigen", "Show details");
        ClientSize = new Size(ClientSize.Width, log.Visible ? log.Bottom + bar.Left : detailsLink.Bottom + bar.Left / 2);
    }

    void SetAction(string text, Action handler) {
        onAction = handler;
        action.Text = text;
        // Not Enabled = false: Windows would draw the text almost invisible
        action.BackColor = action.FlatAppearance.MouseOverBackColor = action.FlatAppearance.MouseDownBackColor = handler != null ? Accent : Surface;
        action.ForeColor = handler != null ? Back : Muted;
        action.Cursor = handler != null ? Cursors.Hand : Cursors.Default;
    }

    void ShowSteps(int active, bool failed) {
        for (int i = 0; i < StepNames.Length; i++) {
            icons[i].Text = i < active ? "✓" : i > active ? "○" : failed ? "✕" : "●";
            icons[i].ForeColor = i > active ? Muted : i == active && failed ? Error : Accent;
            names[i].ForeColor = i > active ? Muted : TextColor;
        }
    }

    // From here on everything runs in its own thread, changes to the window go through Ui()
    void Ui(Action change) { Invoke(change); }

    void StartInstall() {
        working = true;
        step = -1;
        log.Clear();
        ShowSteps(-1, false);
        status.ForeColor = TextColor;
        status.Text = T("Starte ...", "Starting ...");
        SetAction(T("Wird installiert ...", "Installing ..."), null);
        bar.Start();
        new Thread(delegate() {
            string error = null;
            try {
                Install();
            } catch (SetupException e) {
                error = e.Message;
            } catch (Exception e) {
                error = T("Unerwarteter Fehler: ", "Unexpected error: ") + e.Message;
                Log(e.ToString());
            }
            working = false;
            Ui(delegate { Finish(error); });
        }) { IsBackground = true }.Start();
    }

    void Finish(string error) {
        bar.Stop(error == null);
        if (error != null) {
            Log(T("Abgebrochen: ", "Aborted: ") + error);
            ShowSteps(step, true);
            status.ForeColor = Error;
            status.Text = error;
            SetAction(T("Erneut versuchen", "Try again"), StartInstall);
            return;
        }
        ShowSteps(buildOnly ? StepNames.Length - 1 : StepNames.Length, false);
        if (buildOnly) {
            status.Text = T("Build fertig. Discord wurde nicht verändert.", "Build finished. Discord was not changed.");
            SetAction(T("Schließen", "Close"), Close);
            return;
        }
        status.Text = T("Fertig! StreamReattach ist schon eingeschaltet.\n\nLösche diesen Ordner nicht, Discord lädt Vencord von dort:\n", "Done! StreamReattach is already enabled.\n\nDo not delete this folder, Discord loads Vencord from there:\n") + dir;
        SetAction(T("Discord starten", "Start Discord"), delegate {
            Process.Start(Path.Combine(DiscordRoot(), "Update.exe"), "--processStart Discord.exe");
            Close();
        });
    }

    void Install() {
        if (!buildOnly) {
            if (new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                throw new SetupException(T("Bitte starte das Programm normal, nicht als Administrator.", "Please start this program normally, not as administrator."));
            if (NewestDiscord() == null)
                throw new SetupException(T("Discord wurde nicht gefunden. Installiere zuerst das normale Discord von discord.com.", "Discord was not found. Install the regular Discord from discord.com first."));
        }

        Step(0, T("Prüfe, ob Git und Node.js da sind ...", "Checking for Git and Node.js ..."));
        Require("git", "Git", "Git.Git", "https://git-scm.com");
        Require("node", "Node.js", "OpenJS.NodeJS.LTS", "https://nodejs.org");
        Match node = Regex.Match(Run("node", "--version", Path.GetTempPath()), @"v(\d+)");
        if (!node.Success || int.Parse(node.Groups[1].Value) < 22)
            throw new SetupException(T("Node.js 22 oder neuer wird gebraucht. Aktualisiere es über https://nodejs.org und versuch es nochmal.", "Node.js 22 or newer is required. Update it from https://nodejs.org and try again."));

        Step(1, T("Lade Vencord herunter ...", "Downloading Vencord ..."));
        if (Directory.Exists(Path.Combine(dir, ".git"))) {
            Run("git", "pull --ff-only", dir);
        } else {
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
                throw new SetupException(T("Dieser Ordner existiert schon und ist nicht leer:\n", "This folder already exists and is not empty:\n") + dir + T("\nBenenne ihn um und versuch es nochmal.", "\nRename it and try again."));
            // Download completely, then rename, so cancelling never leaves half a Vencord behind
            string download = dir + ".download";
            if (Directory.Exists(download)) Run("cmd.exe", "/d /c rd /s /q \"" + download + "\"", Path.GetTempPath());
            Run("git", "clone --quiet --filter=blob:none " + Repo + " \"" + download + "\"", Path.GetTempPath());
            if (Directory.Exists(dir)) Directory.Delete(dir);
            Directory.Move(download, dir);
        }

        Step(2, T("Füge StreamReattach hinzu ...", "Adding StreamReattach ..."));
        string plugin = Path.Combine(dir, "src", "userplugins", "streamReattach");
        Directory.CreateDirectory(plugin);
        Extract("index.ts", plugin);
        Extract("native.ts", plugin);

        Step(3, T("Baue Vencord. Das dauert ein bis zwei Minuten ...", "Building Vencord. This takes a minute or two ..."));
        Match pnpm = Regex.Match(File.ReadAllText(Path.Combine(dir, "package.json")), "\"packageManager\"\\s*:\\s*\"(pnpm@[0-9.]+)");
        if (!pnpm.Success) throw new SetupException(T("Vencord hat sich geändert, die pnpm-Version steht nicht mehr in package.json.", "Vencord has changed, package.json no longer contains the pnpm version."));
        string npx = "/d /c npx --yes " + pnpm.Groups[1].Value + " ";
        Run("cmd.exe", npx + "install --frozen-lockfile", dir);
        Run("cmd.exe", npx + "build", dir);
        if (!File.ReadAllText(Path.Combine(dir, "dist", "renderer.js")).Contains("StreamReattach"))
            throw new SetupException(T("Das Plugin fehlt im fertigen Build.", "The plugin is missing from the finished build."));
        if (buildOnly) return;

        Step(4, T("Trage Vencord in Discord ein ...", "Installing Vencord into Discord ..."));
        WaitForDiscordExit();
        Run("node", "scripts/runInstaller.mjs -- -install -branch stable", dir);
        // runInstaller.mjs does not report errors through its exit code
        if (!IsPatched()) throw new SetupException(T("Vencord wurde nicht in Discord eingetragen. Unter „Details anzeigen“ steht, warum.", "Vencord was not installed into Discord. See “Show details” for the reason."));
    }

    void WaitForDiscordExit() {
        if (Process.GetProcessesByName("Discord").Length == 0) return;
        Ui(delegate {
            status.Text = T("Discord läuft noch und muss dafür kurz beendet werden. Falls du gerade in einem Anruf bist, fliegst du dabei raus.", "Discord is still running and has to be closed for this. If you are in a call, you will be disconnected.");
            SetAction(T("Discord beenden und weiter", "Close Discord and continue"), delegate {
                foreach (Process process in Process.GetProcessesByName("Discord")) {
                    try { process.Kill(); } catch (Exception e) { Log(e.Message); }
                }
            });
        });
        while (Process.GetProcessesByName("Discord").Length > 0) Thread.Sleep(300);
        Ui(delegate {
            status.Text = T("Trage Vencord in Discord ein ...", "Installing Vencord into Discord ...");
            SetAction(T("Wird installiert ...", "Installing ..."), null);
        });
    }

    static string DiscordRoot() {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord");
    }

    static string NewestDiscord() {
        if (!Directory.Exists(DiscordRoot())) return null;
        return Directory.GetDirectories(DiscordRoot(), "app-*")
            .Where(d => Directory.Exists(Path.Combine(d, "resources")))
            .OrderByDescending(d => { Version v; return Version.TryParse(Path.GetFileName(d).Substring(4), out v) ? v : new Version(0, 0); })
            .FirstOrDefault();
    }

    bool IsPatched() {
        string asar = Path.Combine(NewestDiscord(), "resources", "app.asar");
        // The real app.asar is several MB, the one from Vencord only a few hundred bytes
        if (!File.Exists(asar) || new FileInfo(asar).Length > 100000) return false;
        string expected = Path.Combine(dir, "dist", "patcher.js").Replace("\\", "\\\\");
        return File.ReadAllText(asar).IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    void Require(string command, string name, string wingetId, string url) {
        if (Exists(command)) { Log(name + T(" gefunden.", " found.")); return; }
        bool install = false;
        if (Exists("winget"))
            Ui(delegate {
                install = MessageBox.Show(this, string.Format(T(
                    "{0} fehlt auf diesem PC und wird zum Bauen gebraucht.\n\nJetzt über winget (Microsoft) installieren? Mit „Ja“ stimmst du den Lizenzbedingungen von {0} und winget zu.\n\nMehr Infos: {1}",
                    "{0} is missing on this PC and is needed for building.\n\nInstall it now with winget (Microsoft)? By choosing “Yes” you accept the license terms of {0} and winget.\n\nMore info: {1}"), name, url), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            });
        if (!install) throw new SetupException(string.Format(T("{0} wird gebraucht. Installiere es von {1} und versuch es nochmal.", "{0} is required. Install it from {1} and try again."), name, url));
        Ui(delegate { status.Text = string.Format(T("Installiere {0}. Windows fragt dabei eventuell nach Erlaubnis ...", "Installing {0}. Windows may ask for permission ..."), name); });
        Run("winget", "install --exact --source winget --accept-package-agreements --accept-source-agreements --disable-interactivity --id " + wingetId, Path.GetTempPath());
        // Newly installed programs are only in the stored PATH, not in our own
        Environment.SetEnvironmentVariable("PATH",
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) + ";" +
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User));
        if (!Exists(command)) throw new SetupException(string.Format(T("{0} wurde installiert, ist aber noch nicht verfügbar. Starte den PC neu und dann dieses Programm nochmal.", "{0} was installed but is not available yet. Restart your PC, then run this program again."), name));
    }

    static bool Exists(string command) {
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Select(p => p.Trim().Trim('"')).Where(p => p.Length > 0)
            .Any(p => { try { return File.Exists(Path.Combine(p, command + ".exe")); } catch (ArgumentException) { return false; } });
    }

    string Run(string file, string arguments, string workingDirectory) {
        Log("> " + file + " " + arguments);
        StringBuilder output = new StringBuilder();
        ProcessStartInfo info = new ProcessStartInfo(file, arguments) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workingDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.EnvironmentVariables["NO_COLOR"] = "1";
        info.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
        using (Process process = new Process { StartInfo = info }) {
            DataReceivedEventHandler onLine = (s, e) => {
                if (string.IsNullOrWhiteSpace(e.Data)) return;
                string line = Regex.Replace(e.Data, @"\x1b\[[0-9;?]*[A-Za-z]", "").TrimEnd();
                lock (output) output.AppendLine(line);
                Log(line);
            };
            process.OutputDataReceived += onLine;
            process.ErrorDataReceived += onLine;
            process.Start();
            current = process;
            process.StandardInput.Close();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.WaitForExit();
            current = null;
            if (process.ExitCode != 0) throw new SetupException(string.Format(T("„{0}“ ist fehlgeschlagen (Code {1}). Unter „Details anzeigen“ steht, warum.", "“{0}” failed (code {1}). See “Show details” for the reason."), file, process.ExitCode));
        }
        return output.ToString();
    }

    void Log(string line) { BeginInvoke((Action)delegate { log.AppendText(line.Replace("\r", "").Replace("\n", Environment.NewLine) + Environment.NewLine); }); }

    void Step(int index, string text) {
        Log("== " + StepNames[index]);
        Ui(delegate { step = index; ShowSteps(index, false); status.Text = text; });
    }

    static void Extract(string name, string targetDir) {
        using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (FileStream target = File.Create(Path.Combine(targetDir, name)))
            source.CopyTo(target);
    }
}
