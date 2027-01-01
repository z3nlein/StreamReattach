# StreamReattach

[Deutsch](README.de.md)

A [Vencord](https://github.com/Vendicated/Vencord) plugin for Windows that keeps your Discord stream alive when you share your **entire screen** and a game runs in exclusive fullscreen.

## The problem

When an OpenGL game (e.g. Minecraft or Geometry Dash) enters exclusive fullscreen, Discord no longer gets a picture of the screen. The stream freezes even though it is still running.

StreamReattach notices this, switches the stream to the game, and switches back to the screen when you alt-tab or quit. The game can stay in exclusive fullscreen, so there is no need for borderless.

## Install

1. Download `StreamReattach-Installer.exe` from **Releases** and run it.
2. Click **Install** and wait.
3. Start Discord and share your entire screen as usual.

The installer downloads Vencord from the official repo to `%USERPROFILE%\Vencord-StreamReattach`, adds the plugin, builds Vencord and installs it into Discord. Git and Node.js (version 22 or newer) are required. If they are missing, it offers to install them with winget. Keep the folder afterwards, Discord loads Vencord from there.

The installer is in German on a German Windows and in English everywhere else.

Windows will probably warn about an unknown publisher because the EXE is not signed. You can read the code here and build it yourself.

### Already building Vencord yourself?

Copy `src/streamReattach` into `src/userplugins/` of your Vencord folder and rebuild Vencord.

### Updates

Since version 1.0.3 the plugin asks GitHub for a newer release each time Discord starts. If there is one, it shows a notification. Nothing is installed until you click it: the plugin then downloads the new code from this repo, rebuilds Vencord and asks you to restart Discord. If anything goes wrong, it goes back to the old version.

Older versions have to be updated once by running the new installer.

### Uninstall

Run this command in `%USERPROFILE%\Vencord-StreamReattach`, then delete the folder:

```
node scripts/runInstaller.mjs -- -uninstall -branch stable
```

## Stream stays black or frozen?

With some OpenGL games Discord cannot record the game itself either, so switching to it does not help. On NVIDIA cards, this may fix it:

1. Start the game, then open the installer and click **Stream stays black?**. You do not have to install anything again.
2. Select the game, keep **DXGI** selected and click **Save**.
3. Restart the game and share your entire screen.

This changes **Vulkan/OpenGL present method** in the NVIDIA settings for this one game. It may add some input delay. You can switch it back in the same window.

## Build the EXE yourself

Double-click `build.cmd`. The C# compiler it needs ships with Windows.

## Good to know

- Vencord is not an official Discord program and violates Discord's Terms of Service. Use it at your own risk.
- While you stream, the plugin runs PowerShell in the background to detect the fullscreen game. Antivirus software may flag this.
- So far it has been tested on two Windows PCs, one of them a laptop. AMD cards have not been tested.
- osu!lazer with the OpenGL renderer still freezes. Try the Direct3D 11 renderer in the osu! settings.
- If the stream flickers on NVIDIA, selecting **Native** for the game in the same window may help.
- Only the regular Discord is supported, not PTB or Canary.

This project is not affiliated with Vencord or Discord. Please do not report problems with it there. The code was written with the help of AI (Claude Code).

## License

[GPL-3.0-or-later](LICENSE), like Vencord.
