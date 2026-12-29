@echo off
rem Baut StreamReattach-Installer.exe mit dem C#-Compiler, der bei Windows dabei ist.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /win32icon:src\icon.ico /win32manifest:src\app.manifest /out:StreamReattach-Installer.exe /resource:src\streamReattach\index.ts,index.ts /resource:src\streamReattach\native.ts,native.ts src\Installer.cs
