# RetroCore.Chips.Terminal — TODO

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Terminal\TODO.md`

## Wave 2 — IConsoleRenderer wrappers

The new console / serial / modem architecture
(`src/Core/RetroCore.Abstractions/src/docs/console-architecture.md`)
defines `IConsoleRenderer` as the Layer-4 contract that turns a byte
stream from an `IMachineConsole` into a visible `IDisplayChip`. The
existing classes in this package already do the hard work — we need
thin wrappers that adapt them to the new interface.

Interface contract:
`E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\Machines\Console\IConsoleRenderer.cs`.

### `Vt100Renderer : IConsoleRenderer`

- [ ] New class at `src/Renderers/Vt100Renderer.cs`.
- [ ] Wraps a `TerminalAnsi` (existing — at `src/Terminals/TerminalAnsi.cs`)
      + `FontVT100` (existing — at `src/FontBitmaps/FontVT100.cs`).
- [ ] `Surface` returns the existing `TerminalDisplay`
      (`src/TerminalDisplay.cs`), which already implements `IDisplayChip`.
- [ ] `Attach(IMachineConsole)` subscribes to `OnByteOutput` and forwards
      each byte to the wrapped `TerminalAnsi.WriteByte`. Also subscribe
      to `OnBytesOutput` for burst delivery — fall through to single-byte
      path internally.
- [ ] `Detach` unsubscribes and clears the surface.
- [ ] `Name` = `"VT100 (80×25)"` (or computed from the wrapped terminal's
      grid dimensions).

### `RawTextRenderer : IConsoleRenderer`

- [ ] New class at `src/Renderers/RawTextRenderer.cs`.
- [ ] Wraps a `TerminalBase` (existing — at `src/Terminals/TerminalBase.cs`)
      WITHOUT the ANSI CSI decoder layer — every byte is treated as a
      literal glyph plus a small handful of plain control codes
      (`CR`, `LF`, `BS`, `BEL`, `HT`). For Apple I / ASR-33 / teletype
      guests.
- [ ] Same `Attach` / `Detach` shape as `Vt100Renderer`.
- [ ] Configurable grid size (40×24 for Apple I, 72×24 for ASR-33).
- [ ] `Name` = `"Raw text (40×24)"` (or computed from grid).

### Tests

- [ ] `Vt100RendererTests` — attach a `FakeMachineConsole` (port the one
      from `Transports.Tcp/tests`), emit `"Hello\n"`, assert the
      terminal grid shows `Hello` on row 0 and the cursor advanced.
- [ ] `RawTextRendererTests` — emit a CSI escape sequence, assert it
      renders as literal bytes (since this renderer has no ANSI parser).

### References

- Architecture (Layer-4 renderer contract):
  `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\docs\console-architecture.md`.
- `IConsoleRenderer`:
  `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.Abstractions\src\Machines\Console\IConsoleRenderer.cs`.
- Existing ANSI decoder + font + grid:
  `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Terminal\src\Decoder\Termcap.cs`,
  `src\Decoder\AnsiDecoder.cs`,
  `src\FontBitmaps\FontVT100.cs`,
  `src\Terminals\TerminalBase.cs`,
  `src\TerminalDisplay.cs`.
