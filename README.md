<div align="center">

<img src="src/Centaur.App/Assets/centaur.png" alt="Centaur" width="128" height="128" />

# Centaur

### A fast, GPU-accelerated terminal emulator for Windows

[![Build](https://github.com/Artmann/Centaur/actions/workflows/ci.yml/badge.svg)](https://github.com/Artmann/Centaur/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

</div>

---

Centaur is a modern terminal emulator built for speed. It uses GPU-accelerated rendering to keep your shell feeling snappy, even when scrolling through thousands of lines of build output or log files.

<img width="1340" height="852" alt="Screenshot 2026-05-25 000251" src="https://github.com/user-attachments/assets/e6fa6734-3408-407f-a8a2-1def1221eb24" />

## Features

**Fast rendering** — SkiaSharp-powered GPU rendering with HarfBuzz text shaping delivers smooth, flicker-free output at 60 FPS.

**Native Windows shell support** — Works with PowerShell, cmd, and WSL out of the box via Windows ConPTY.

**Full terminal emulation** — VT100/ANSI escape sequences, 256 colors, text attributes, alternate screen buffer, and mouse reporting.

**Text selection** — Click and drag to select, double-click for words, triple-click for lines. Copy with Ctrl+C.

**Beautiful defaults** — Ships with JetBrains Mono and the Catppuccin color theme. Looks great without any configuration.

**Command suggestions** — Fish-style inline ghost text suggests commands from your history as you type. Press Tab to accept.

**Dynamic resize** — The terminal adapts seamlessly when you resize the window.

## Hotkeys

| Key | Action |
|-----|--------|
| Tab | Accept command suggestion |
| Ctrl+C | Copy selection (or send interrupt if no selection) |
| Ctrl+V | Paste from clipboard |
| Shift+Insert | Paste from clipboard |
| Shift+PageUp | Scroll up |
| Shift+PageDown | Scroll down |

## Requirements

- Windows 10 version 1809 or later

## Installation

Download `Centaur-win-Setup.exe` from the [latest release](https://github.com/Artmann/Centaur/releases/latest)
and run it. It installs Centaur for your user account, with no administrator prompt, and adds
a desktop and Start menu shortcut.

The installer is not code-signed yet, so Windows SmartScreen may warn that it is from an
unknown publisher. Choose "More info" and then "Run anyway".

Centaur keeps itself up to date. While it is open it checks for a new release every few hours
and downloads it in the background. The update is installed the next time you start Centaur
with no other Centaur window open, so it never closes a terminal you are using. Your tabs,
history and settings carry over.

To uninstall, use "Installed apps" in Windows Settings.

## Building from source

Requires [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```bash
git clone https://github.com/Artmann/Centaur.git
cd Centaur
dotnet run --project src/Centaur.App
```

## Documentation

Architecture reference, RFCs and feature specs live in [`docs/`](docs).

## License

[MIT](LICENSE) — Christoffer Artmann
