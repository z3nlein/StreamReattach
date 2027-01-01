// StreamReattach-Installer. SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

class PresentMethodForm : Form {
    const int InvalidUserPrivilege = -137;

    class Game {
        public string Title, Path;
        public override string ToString() { return System.IO.Path.GetFileName(Path) + "  –  " + Title; }
    }

    readonly ListBox games;
    readonly Dictionary<PresentMethod, RadioButton> methods = new Dictionary<PresentMethod, RadioButton>();
    readonly Label status;
    readonly Button save;

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int size);

    static string T(string german, string english) { return InstallerForm.T(german, english); }

    public PresentMethodForm() {
        SuspendLayout();
        Text = T("Schwarzer oder eingefrorener Stream", "Black or frozen stream");
        BackColor = InstallerForm.Back;
        ForeColor = InstallerForm.TextColor;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, 484);

        Controls.Add(new Label { Bounds = new Rectangle(24, 18, 432, 62), ForeColor = InstallerForm.Muted, Text = T(
            "Hilft bei OpenGL-Spielen im Fullscreen, zum Beispiel Minecraft oder MX Bikes. Starte das Spiel und wähle es hier aus. Geändert wird nur die NVIDIA-Einstellung für dieses eine Spiel.",
            "Helps with OpenGL games in fullscreen, for example Minecraft or MX Bikes. Start the game and select it here. Only the NVIDIA setting for this one game is changed.") });
        games = new ListBox { Bounds = new Rectangle(24, 88, 432, 130), BackColor = InstallerForm.Surface, ForeColor = InstallerForm.TextColor, BorderStyle = BorderStyle.None, IntegralHeight = false };
        games.SelectedIndexChanged += delegate { ShowCurrent(); };
        Controls.Add(games);
        LinkLabel refresh = new LinkLabel { Text = T("Liste aktualisieren", "Refresh list"), Bounds = new Rectangle(24, 224, 200, 22), LinkColor = InstallerForm.Muted, ActiveLinkColor = InstallerForm.TextColor, LinkBehavior = LinkBehavior.HoverUnderline };
        refresh.LinkClicked += delegate { LoadGames(); };
        Controls.Add(refresh);

        AddMethod(PresentMethod.Dxgi, 252, T("DXGI: Discord kann den Bildschirm aufnehmen, evtl. etwas Input Delay", "DXGI: Discord can record the screen, may add some input delay"));
        AddMethod(PresentMethod.Native, 280, T("Nativ: ohne Umweg, im Fullscreen nur mit StreamReattach", "Native: most direct, needs StreamReattach in fullscreen"));
        AddMethod(PresentMethod.Auto, 308, T("Automatisch: Standard von NVIDIA", "Automatic: NVIDIA's default"));

        status = new Label { Bounds = new Rectangle(24, 342, 432, 64), UseMnemonic = false };
        Controls.Add(status);
        save = new Button { Text = T("Speichern", "Save"), Bounds = new Rectangle(24, 416, 432, 44), FlatStyle = FlatStyle.Flat, BackColor = InstallerForm.Accent, ForeColor = InstallerForm.Back, Font = new Font("Segoe UI Semibold", 11f), Cursor = Cursors.Hand };
        save.FlatAppearance.BorderSize = 0;
        save.Click += delegate { Save(); };
        Controls.Add(save);

        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
        LoadGames();
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        InstallerForm.UseDarkTitleBar(Handle);
    }

    void AddMethod(PresentMethod method, int y, string text) {
        methods[method] = new RadioButton { Text = text, Bounds = new Rectangle(24, y, 440, 24) };
        Controls.Add(methods[method]);
    }

    static string PathOf(Process process) {
        // Unlike Process.MainModule this also works for games running as administrator
        IntPtr handle = OpenProcess(0x1000, false, process.Id);
        if (handle == IntPtr.Zero) return null;
        StringBuilder path = new StringBuilder(1024);
        int size = path.Capacity;
        bool ok = QueryFullProcessImageName(handle, 0, path, ref size);
        CloseHandle(handle);
        return ok ? path.ToString() : null;
    }

    void LoadGames() {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        int self = Process.GetCurrentProcess().Id;
        games.Items.Clear();
        games.Items.AddRange(Process.GetProcesses()
            .Where(p => p.Id != self && p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle.Length > 0)
            .Select(p => new Game { Title = p.MainWindowTitle, Path = PathOf(p) })
            .Where(g => g.Path != null && !g.Path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
            .OrderBy(g => g.ToString()).ToArray());
        ShowCurrent();
    }

    void ShowCurrent() {
        Game game = (Game)games.SelectedItem;
        save.Enabled = game != null;
        status.ForeColor = InstallerForm.Muted;
        if (game == null) { status.Text = T("Noch kein Spiel ausgewählt.", "No game selected yet."); return; }
        try {
            PresentMethod current = Nvidia.Read(game.Path);
            methods[current == PresentMethod.Auto ? PresentMethod.Dxgi : current].Checked = true;
            status.Text = T("Gerade eingestellt: ", "Current setting: ") + methods[current].Text.Split(':')[0];
        } catch (Exception e) { ShowError(e); }
    }

    void Save() {
        Game game = (Game)games.SelectedItem;
        try {
            Nvidia.Save(game.Path, methods.First(m => m.Value.Checked).Key);
            status.ForeColor = InstallerForm.Accent;
            status.Text = T("Gespeichert. Starte das Spiel neu und streame deinen ganzen Bildschirm.", "Saved. Restart the game and stream your entire screen.");
        } catch (Exception e) { ShowError(e); }
    }

    void ShowError(Exception e) {
        NvidiaException nvidia = e as NvidiaException;
        status.ForeColor = InstallerForm.Error;
        status.Text = nvidia != null && nvidia.Status == InvalidUserPrivilege
            ? T("NVIDIA verlangt dafür Administratorrechte. Starte dieses Programm als Administrator und öffne nur dieses Fenster.", "NVIDIA requires administrator rights for this. Run this program as administrator and only use this window.")
            : T("Das hat nicht geklappt. Stell es in der NVIDIA Systemsteuerung unter „Vulkan/OpenGL-Präsentationsmethode“ ein.\n", "That did not work. Change “Vulkan/OpenGL present method” in the NVIDIA Control Panel instead.\n") + e.Message;
    }
}
