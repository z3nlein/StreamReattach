# StreamReattach

[English](README.md)

Ein [Vencord](https://github.com/Vendicated/Vencord)-Plugin für Windows, das deinen Discord-Stream am Leben hält, wenn du den **ganzen Bildschirm** teilst und ein Spiel im echten Fullscreen läuft.

## Das Problem

Geht ein OpenGL-Spiel (z. B. Minecraft oder Geometry Dash) in den exklusiven Fullscreen, bekommt Discord vom Bildschirm kein Bild mehr. Der Stream friert ein, obwohl er weiterläuft.

StreamReattach merkt das, schaltet den Stream auf das Spiel um und beim Raustabben oder Beenden wieder zurück auf den Bildschirm. Das Spiel kann im echten Fullscreen bleiben, der Umweg über Borderless ist nicht nötig.

## Installieren

1. `StreamReattach-Installer.exe` unter **Releases** herunterladen und starten.
2. Auf **Installieren** klicken und warten.
3. Discord starten und wie gewohnt den ganzen Bildschirm streamen.

Der Installer lädt Vencord aus dem offiziellen Repo nach `%USERPROFILE%\Vencord-StreamReattach`, fügt das Plugin hinzu, baut Vencord und trägt es in Discord ein. Git und Node.js (ab Version 22) werden gebraucht. Fehlen sie, bietet er an, sie über winget zu installieren. Der Ordner muss danach bleiben, weil Discord Vencord von dort lädt.

Windows warnt beim Start wahrscheinlich vor einem unbekannten Herausgeber, weil die EXE nicht signiert ist. Du kannst den Code hier lesen und sie selbst bauen.

### Schon ein selbst gebautes Vencord?

Kopier `src/streamReattach` nach `src/userplugins/` in deinem Vencord-Ordner und bau Vencord neu.

### Updates

Ab Version 1.0.3 fragt das Plugin bei jedem Discord-Start auf GitHub nach einem neueren Release. Gibt es eins, kommt ein Hinweis. Installiert wird erst, wenn du darauf klickst: Dann lädt das Plugin den neuen Code aus diesem Repo, baut Vencord neu und bittet um einen Discord-Neustart. Geht dabei etwas schief, stellt es die alte Version wieder her.

Ältere Versionen musst du einmal mit dem neuen Installer aktualisieren.

### Entfernen

Im Ordner `%USERPROFILE%\Vencord-StreamReattach` diesen Befehl ausführen und den Ordner danach löschen:

```
node scripts/runInstaller.mjs -- -uninstall -branch stable
```

## Stream bleibt schwarz oder eingefroren?

Bei manchen OpenGL-Spielen kann Discord auch das Spiel selbst nicht aufnehmen, dann hilft das Umschalten nichts. Mit einer NVIDIA-Karte kann das helfen:

1. Spiel starten, dann den Installer öffnen und auf **Stream bleibt schwarz?** klicken. Neu installieren musst du nichts.
2. Das Spiel auswählen, **DXGI** ausgewählt lassen und auf **Speichern** klicken.
3. Das Spiel neu starten und den ganzen Bildschirm streamen.

Das ändert die **Vulkan/OpenGL-Präsentationsmethode** in den NVIDIA-Einstellungen nur für dieses eine Spiel. Es kann etwas Input Delay kosten. Zurückstellen kannst du es im selben Fenster.

## EXE selbst bauen

`build.cmd` doppelklicken. Der nötige C#-Compiler ist bei Windows schon dabei.

## Gut zu wissen

- Vencord ist kein offizielles Discord-Programm und verstößt gegen Discords Nutzungsbedingungen. Du benutzt es auf eigenes Risiko.
- Das Plugin startet während des Streams PowerShell im Hintergrund, um das Fullscreen-Spiel zu erkennen. Virenscanner können sich deshalb melden.
- Getestet ist es bisher auf zwei Windows-PCs, einer davon ein Laptop. AMD-Karten sind nicht getestet.
- osu!lazer mit dem OpenGL-Renderer friert weiterhin ein. Probier in den osu!-Einstellungen den Renderer Direct3D 11.
- Flackert der Stream, kann es bei NVIDIA helfen, für das Spiel im selben Fenster **Nativ** auszuwählen.
- Unterstützt wird nur das normale Discord, nicht PTB oder Canary.

Dieses Projekt gehört nicht zu Vencord oder Discord. Bitte melde Probleme damit nicht dort. Der Code ist mit Hilfe von KI (Claude Code) entstanden.

## Lizenz

[GPL-3.0-or-later](LICENSE), wie Vencord.
