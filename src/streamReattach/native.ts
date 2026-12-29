/*
 * Vencord, a Discord client mod
 * Copyright (c) 2026 Vendicated and contributors
 * SPDX-License-Identifier: GPL-3.0-or-later
 */

import { ChildProcess, spawn } from "child_process";
import { createInterface } from "readline";

export interface Monitor {
    // HMONITOR, dieselbe Zahl wie in Discords "screen-handle:<Zahl>". Windows vergibt sie manchmal neu.
    handle: string;
    // Bleibt immer gleich, z. B. \\.\DISPLAY1
    device: string;
    // Programm, dessen Fenster den ganzen Monitor ausfüllt, sonst 0
    fullscreenPid: number;
}

const IDLE_MS = 10_000;

// Läuft nur während eines Streams und endet von selbst, wenn Discord beendet wird.
const WATCHER = `
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

public static class MonitorWatcher {
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Info {
        public int Size; public Rect Monitor, Work; public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    delegate bool EnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref Info info);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    static uint FullscreenPid(Rect m) {
        IntPtr window = GetAncestor(WindowFromPoint(new Point { X = (m.L + m.R) / 2, Y = (m.T + m.B) / 2 }), 2);
        Rect w;
        if (!GetWindowRect(window, out w) || w.L > m.L || w.T > m.T || w.R < m.R || w.B < m.B) return 0;
        uint pid;
        GetWindowThreadProcessId(window, out pid);
        return pid;
    }

    public static void Run(int parentPid) {
        Process parent = Process.GetProcessById(parentPid);
        string last = null;
        do {
            List<string> monitors = new List<string>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, dc, rect, data) => {
                Info info = new Info { Size = Marshal.SizeOf(typeof(Info)) };
                if (GetMonitorInfo(monitor, ref info)) monitors.Add(monitor + "," + info.Device + "," + FullscreenPid(info.Monitor));
                return true;
            }, IntPtr.Zero);
            string line = string.Join(";", monitors);
            if (line != last) Console.WriteLine(last = line);
        } while (!parent.WaitForExit(500));
    }
}
'@
[MonitorWatcher]::Run(${process.pid})
`;

let watcher: ChildProcess | undefined;
let monitors: Monitor[] = [];
let idleTimer: NodeJS.Timeout | undefined;

function startWatcher() {
    const child = watcher = spawn("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", WATCHER], {
        windowsHide: true,
        stdio: ["ignore", "pipe", "ignore"]
    });

    createInterface({ input: child.stdout! }).on("line", line => {
        monitors = line.split(";").filter(Boolean).map(entry => {
            const [handle, device, pid] = entry.split(",");
            return { handle, device, fullscreenPid: Number(pid) };
        });
    });

    const onEnd = () => {
        if (watcher !== child) return;
        watcher = undefined;
        monitors = [];
    };
    child.on("error", onEnd);
    child.on("exit", onEnd);
}

export function getMonitors() {
    clearTimeout(idleTimer);
    idleTimer = setTimeout(() => watcher?.kill(), IDLE_MS);

    if (!watcher) startWatcher();
    return monitors;
}
