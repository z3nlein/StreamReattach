/*
 * Vencord, a Discord client mod
 * Copyright (c) 2026 Vendicated and contributors
 * SPDX-License-Identifier: GPL-3.0-or-later
 */

import { fetchBuffer, fetchJson } from "@main/utils/http";
import { VENCORD_USER_AGENT } from "@shared/vencordUserAgent";
import { ChildProcess, spawn } from "child_process";
import { IpcMainInvokeEvent } from "electron";
import { readdir, readFile, rm, writeFile } from "fs/promises";
import { join } from "path";
import { createInterface } from "readline";

// Has to match the release tag and AssemblyVersion in Installer.cs
const VERSION = "v1.0.4";
const REPO = "z3nlein/StreamReattach";
const TAG_REGEX = /^v\d+\.\d+\.\d+$/;
const PLUGIN_DIR = join(__dirname, "..", "src", "userplugins", "streamReattach");

export interface Monitor {
    // HMONITOR, the same number as in Discord's "screen-handle:<number>". Windows sometimes reassigns it.
    handle: string;
    // Never changes, e.g. \\.\DISPLAY1
    device: string;
    // Process whose window fills the whole monitor, otherwise 0
    fullscreenPid: number;
}

const IDLE_MS = 10_000;

// Only runs during a stream and exits on its own when Discord is closed.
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

type Files = Map<string, Buffer>;

let previousFiles: Files | undefined;

const compareVersions = (a: string, b: string) => a.localeCompare(b, "en", { numeric: true });

const fetchFromGitHub = (path: string) =>
    fetchJson<any[]>(`https://api.github.com/repos/${REPO}/${path}`, { headers: { "User-Agent": VENCORD_USER_AGENT } });

async function readPlugin(): Promise<Files> {
    const names = await readdir(PLUGIN_DIR);
    return new Map(await Promise.all(names.map(async name => [name, await readFile(join(PLUGIN_DIR, name))] as const)));
}

async function writePlugin(files: Files) {
    for (const name of await readdir(PLUGIN_DIR)) {
        if (!files.has(name)) await rm(join(PLUGIN_DIR, name));
    }
    for (const [name, content] of files) await writeFile(join(PLUGIN_DIR, name), content);
}

// Returns the tag of the newest release if it is newer than this version
export async function getUpdate(): Promise<string | undefined> {
    const releases = await fetchFromGitHub("releases");
    const newest = releases.map(r => r.tag_name as string).filter(tag => TAG_REGEX.test(tag)).sort(compareVersions).at(-1);
    return newest && compareVersions(newest, VERSION) > 0 ? newest : undefined;
}

export async function installUpdate(_event: IpcMainInvokeEvent, tag: string) {
    if (!TAG_REGEX.test(tag)) throw new Error(`Invalid version ${tag}`);

    const names = (await fetchFromGitHub(`contents/src/streamReattach?ref=${tag}`)).map(file => file.name as string);
    if (!names.includes("index.ts") || names.some(name => !/^\w+\.tsx?$/.test(name))) throw new Error(`Unexpected files in ${tag}: ${names}`);

    // Download everything before touching the installed files
    const files: Files = new Map(await Promise.all(names.map(async name =>
        [name, await fetchBuffer(`https://raw.githubusercontent.com/${REPO}/${tag}/src/streamReattach/${name}`)] as const
    )));

    previousFiles = await readPlugin();
    await writePlugin(files);
}

// Returns whether there was anything to restore
export async function restorePreviousVersion() {
    if (!previousFiles) return false;
    await writePlugin(previousFiles);
    previousFiles = undefined;
    return true;
}
