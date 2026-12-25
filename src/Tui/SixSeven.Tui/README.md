# SixSeven.Tui

A terminal library for .NET 10 on Windows, Linux and macOS, with no dependencies:

- `Terminal`: raw mode, the alternate screen, keys, mouse, pastes and resizing as events, and the
  terminal given back as it was, after a crash too;
- `Canvas`: a framebuffer of cells with clipping, of which only the changes are written;
- `IScreen`, `TerminalScreen`, `MemoryScreen`: a screen abstraction for live terminals and in-memory tests;
- `Ansi`, `Shades`: escape sequences, capability detection, and color mapping for terminals;
- `InputDecoder`: the bytes of a terminal to events, usable without a terminal.

It grew out of a port of the terminal layer of [enamisi](https://github.com/shabunin/enamisi)
(MIT, Vladimir Shabunin) from Go.

`Terminal.IsInteractive(out var reason)` tells beforehand whether there is a terminal to use. While
a `Terminal` is started, do not read or write through `System.Console`.
