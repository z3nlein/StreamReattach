/*
 * Vencord, a Discord client mod
 * Copyright (c) 2026 Vendicated and contributors
 * SPDX-License-Identifier: GPL-3.0-or-later
 */

import { Logger } from "@utils/Logger";
import definePlugin, { PluginNative } from "@utils/types";
import { findByPropsLazy, findStoreLazy } from "@webpack";
import { FluxDispatcher, MediaEngineStore, RunningGameStore, showToast } from "@webpack/common";

const Native = VencordNative.pluginHelpers.StreamReattach as PluginNative<typeof import("./native")>;
const ApplicationStreamingSettingsStore = findStoreLazy("ApplicationStreamingSettingsStore");
const DiscordUtils = findByPropsLazy("getDesktopSourceFromPid");
const logger = new Logger("StreamReattach");

const PREFIX = "screen-handle:";
// Discord meldet die Statistik einmal pro Sekunde.
const TICKS = 2;

// Der Monitor, den du streamst. Bleibt gemerkt, während der Stream das Spiel zeigt.
let screen: { handle: string; device: string; } | undefined;
let activeGame: { pid: number; source: string; } | undefined;
let lastFrames: number | undefined;
let badTicks = 0;
let busy = false;

const getSource = () => MediaEngineStore.getGoLiveSource()?.desktopSource?.id;

function reset() {
    screen = activeGame = lastFrames = undefined;
    badTicks = 0;
}

function setSource(sourceId: string, message: string) {
    const { quality } = MediaEngineStore.getGoLiveSource()!;
    const { preset, soundshareEnabled } = ApplicationStreamingSettingsStore.getState();

    logger.info(`${getSource()} -> ${sourceId}`);
    lastFrames = undefined;
    badTicks = 0;
    FluxDispatcher.dispatch({
        type: "MEDIA_ENGINE_SET_GO_LIVE_SOURCE",
        settings: {
            desktopSettings: { sourceId, sound: soundshareEnabled },
            qualityOptions: { preset, resolution: quality.resolution, frameRate: quality.frameRate },
            context: MediaEngineStore.getGoLiveContext()
        }
    });
    showToast({ text: message, variant: "success" });
}

function showScreen(handle: string) {
    activeGame = undefined;
    screen!.handle = handle;
    setSource(PREFIX + handle, "Stream zeigt wieder den Bildschirm");
}

function isFrozen(connectionStats: any[]) {
    const stats = connectionStats.find(c => c.context === MediaEngineStore.getGoLiveContext())?.stats?.screenshare;
    if (!stats) return false;

    // Im echten Fullscreen wiederholt Discord das letzte Bild mit voller FPS, nur diese Zähler bleiben dann stehen.
    // GDI zählt nicht mit, weil es dort neue, aber leere Bilder liefert.
    const { hybridDxgiFramesUnique = 0, hybridGraphicsCaptureFramesUnique = 0 } = stats;
    const frames = hybridDxgiFramesUnique + hybridGraphicsCaptureFramesUnique;
    const frozen = frames === lastFrames;
    lastFrames = frames;
    return frozen;
}

async function update(connectionStats: any[]) {
    const source = getSource();
    if (source !== activeGame?.source) activeGame = undefined;
    if (!activeGame && !source?.startsWith(PREFIX)) return reset();

    const monitors = await Native.getMonitors();
    // Stream wurde währenddessen beendet oder umgestellt
    if (getSource() !== source) return;

    if (!activeGame) {
        const handle = source!.slice(PREFIX.length);
        const streamed = monitors.find(m => m.handle === handle);
        if (streamed) screen = { handle, device: streamed.device };
        // Ohne bekannten Monitor lieber nichts tun, als den falschen Bildschirm zu zeigen
        if (screen?.handle !== handle) return;
    }

    const monitor = monitors.find(m => m.device === screen!.device);
    const isBad = activeGame ? monitor?.fullscreenPid !== activeGame.pid : isFrozen(connectionStats);
    badTicks = isBad ? badTicks + 1 : 0;
    if (!monitor || badTicks < TICKS) return;

    if (activeGame) return showScreen(monitor.handle);

    const game = RunningGameStore.getGameForPID(monitor.fullscreenPid);
    const gameSource = game && DiscordUtils.getDesktopSourceFromPid(monitor.fullscreenPid);
    if (gameSource) {
        activeGame = { pid: monitor.fullscreenPid, source: gameSource };
        setSource(gameSource, `Stream zeigt jetzt ${game.name}`);
    } else if (monitor.handle !== screen!.handle) {
        showScreen(monitor.handle);
    }
}

// Discord beendet den Stream, sobald das gezeigte Fenster schließt. Hier soll er auf dem Bildschirm weiterlaufen.
function keepStreamAlive(event: any) {
    return event.type === "MEDIA_ENGINE_SET_GO_LIVE_SOURCE"
        && "endReason" in event
        && activeGame !== undefined
        && getSource() === activeGame.source;
}

export default definePlugin({
    name: "StreamReattach",
    description: "Zeigt im Bildschirm-Stream automatisch das Spiel, wenn es im Fullscreen läuft, und danach wieder den Bildschirm",
    authors: [{ name: "z3nle", id: 0n }],
    enabledByDefault: true,

    flux: {
        async MEDIA_ENGINE_CONNECTION_STATS({ connectionStats }: { connectionStats: any[]; }) {
            if (busy) return;
            busy = true;
            try {
                await update(connectionStats);
            } catch (e) {
                logger.error("Stream konnte nicht geprüft werden", e);
            } finally {
                busy = false;
            }
        }
    },

    start() {
        FluxDispatcher.addInterceptor(keepStreamAlive);
    },

    stop() {
        const interceptors: unknown[] = (FluxDispatcher as any)._interceptors;
        interceptors.splice(interceptors.indexOf(keepStreamAlive), 1);
        reset();
    }
});
