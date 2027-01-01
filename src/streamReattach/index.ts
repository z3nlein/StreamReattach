/*
 * Vencord, a Discord client mod
 * Copyright (c) 2026 Vendicated and contributors
 * SPDX-License-Identifier: GPL-3.0-or-later
 */

import { showNotification } from "@api/Notifications";
import { Logger } from "@utils/Logger";
import { relaunch } from "@utils/native";
import definePlugin, { PluginNative } from "@utils/types";
import { findByPropsLazy, findStoreLazy } from "@webpack";
import { FluxDispatcher, MediaEngineStore, RunningGameStore, showToast } from "@webpack/common";

const Native = VencordNative.pluginHelpers.StreamReattach as PluginNative<typeof import("./native")>;
const ApplicationStreamingSettingsStore = findStoreLazy("ApplicationStreamingSettingsStore");
const DiscordUtils = findByPropsLazy("getDesktopSourceFromPid");
const logger = new Logger("StreamReattach");

const PREFIX = "screen-handle:";
// Discord reports the stats once per second.
const TICKS = 2;

// The monitor being streamed. Remembered while the stream shows the game.
let screen: { handle: string; device: string; } | undefined;
let activeGame: { pid: number; source: string; } | undefined;
let lastFrames: number | undefined;
let badTicks = 0;
let busy = false;
let updateTimer: NodeJS.Timeout | undefined;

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
    setSource(PREFIX + handle, "Stream is showing your screen again");
}

function isFrozen(connectionStats: any[]) {
    const context = MediaEngineStore.getGoLiveContext();
    // Streams you are watching share the same context but have no screenshare stats
    const stats = connectionStats.find(c => c.context === context && c.stats?.screenshare)?.stats.screenshare;
    if (!stats) return false;

    // In exclusive fullscreen Discord repeats the last frame at full FPS, only these counters stop increasing.
    // GDI is not counted because it delivers new but blank frames there.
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
    // The stream was stopped or switched in the meantime
    if (getSource() !== source) return;

    if (!activeGame) {
        const handle = source!.slice(PREFIX.length);
        const streamed = monitors.find(m => m.handle === handle);
        if (streamed) screen = { handle, device: streamed.device };
        // Without a known monitor, do nothing rather than show the wrong screen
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
        setSource(gameSource, `Stream is now showing ${game.name}`);
    } else if (monitor.handle !== screen!.handle) {
        showScreen(monitor.handle);
    }
}

// Discord ends the stream when the captured window closes. Here it should continue with the screen.
function keepStreamAlive(event: any) {
    return event.type === "MEDIA_ENGINE_SET_GO_LIVE_SOURCE"
        && "endReason" in event
        && activeGame !== undefined
        && getSource() === activeGame.source;
}

async function buildVencord() {
    const res = await VencordNative.updater.applyUpdate();
    if (!res.ok) throw res.error;
    if (!res.value) throw new Error("Failed to build Vencord");
}

async function installUpdate(version: string) {
    showToast({ text: `Installing StreamReattach ${version}...` });
    try {
        await Native.installUpdate(version);
        await buildVencord();
    } catch (e) {
        logger.error("Failed to install the update", e);
        if (await Native.restorePreviousVersion()) await buildVencord();
        return showNotification({
            title: "StreamReattach update failed",
            body: "You still have the old version. Click here to download the new installer instead",
            permanent: true,
            noPersist: true,
            onClick: () => VencordNative.native.openExternal("https://github.com/z3nlein/StreamReattach/releases")
        });
    }
    showNotification({
        title: `StreamReattach ${version} is installed`,
        body: "Click here to restart Discord",
        permanent: true,
        noPersist: true,
        onClick: relaunch
    });
}

async function checkForUpdate() {
    const version = await Native.getUpdate();
    if (!version) return;
    showNotification({
        title: `StreamReattach ${version} is available`,
        body: "Click here to update",
        permanent: true,
        noPersist: true,
        onClick: () => installUpdate(version).catch(e => logger.error("Failed to restore the old version", e))
    });
}

export default definePlugin({
    name: "StreamReattach",
    description: "Keeps your screen share alive in fullscreen games by switching the stream to the game and back to the screen afterwards",
    authors: [{ name: "z3nle", id: 0n }],
    enabledByDefault: true,

    flux: {
        async MEDIA_ENGINE_CONNECTION_STATS({ connectionStats }: { connectionStats: any[]; }) {
            if (busy) return;
            busy = true;
            try {
                await update(connectionStats);
            } catch (e) {
                logger.error("Failed to check the stream", e);
            } finally {
                busy = false;
            }
        }
    },

    start() {
        FluxDispatcher.addInterceptor(keepStreamAlive);
        // Notifications only work once Discord has finished loading
        updateTimer = setTimeout(() => checkForUpdate().catch(e => logger.error("Failed to check for updates", e)), 10_000);
    },

    stop() {
        clearTimeout(updateTimer);
        const interceptors: unknown[] = (FluxDispatcher as any)._interceptors;
        interceptors.splice(interceptors.indexOf(keepStreamAlive), 1);
        reset();
    }
});
