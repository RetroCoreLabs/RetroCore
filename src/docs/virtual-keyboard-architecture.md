# RetroCore Universal Virtual-Keyboard Architecture

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\docs\virtual-keyboard-architecture.md`

Planned next: real keyboard colours and better drawing, see
[virtual-keyboard-look-plan.md](virtual-keyboard-look-plan.md).

## Goal

ONE reusable way to define a machine's keyboard — for **matrix** machines (Dragon, Tiki-100)
**and** latch/other machines (Apple II, Macintosh, Sun) — rich enough for multi-legend keycaps
(C64 PETSCII 4-corner, ZX Spectrum BASIC keywords), driving a single renderer (Avalonia today,
Blazor later) and a single input controller. Visual theming (colours, key shapes) layers on top
later; the **layout** always comes from the definition, never hand-tuned pixels.

Reference studied: the RetroTerm app (`E:\Dev\Ronny\RetroTerm`) — proven multi-legend keyboard.
We adopt its **patterns** (decouple geometry/style from legends from send-behaviour; render-mode
dispatch; renderer decoupled from input), not its TDV-specific types.

## Decisions (locked with the user)

- **Geometry:** key-unit grid + sections (NOT absolute pixels). Keys positioned by Row + Column in
  key-units (fractions allow staggering; spacers fill gaps) + Width/Height in key-units. Detached
  clusters (numpad, nav, function row) are **sections**, each with an origin offset. The renderer
  scales key-units → pixels and applies the theme. Resolution-independent.
- **Packages:** the **model + fluent builder** live in `RetroCore.Abstractions.Input`
  (data only). **One package per keyboard family:** `RetroCore.Keyboards.Cbm`,
  `.Spectrum`, `.Sun`, `.Mac`, `.Apple` — each authors that family's shared layouts via the builder.
  Machine packages reference the relevant family package.
- **Modifiers:** extensible `KeyModifier` (None/Shift/Ctrl/Alt + SymbolShift/Commodore/Command/
  Option/Meta/Extended). Each key's `Output` and `Legend` reference a modifier.
- **Matrix machines:** `MatrixKeyboardBase` **auto-projects** to the model (basic 1–2 legends, zero
  per-machine work) and may be **overridden** by an authored rich layout.

## Model (in `Abstractions.Input`, data-only + builder)

```
KeyboardLayout
    string Id, DisplayName
    IReadOnlyList<KeyboardSection> Sections

KeyboardSection
    string Name
    double OriginRow, OriginColumn        // key-units; offset of this cluster
    IReadOnlyList<KeyDefinition> Keys

KeyDefinition
    // geometry (key-units; relative to the section origin)
    double Row, Column, Width = 1, Height = 1
    // style / theming
    KeyCategory Category                  // Alphanumeric | Modifier | Special | Function | System | Spacer
    string? ColorKey                      // theme token; machine theme maps it to a brush
    KeyRenderMode RenderMode = Auto       // Auto | Text | Symbol | Word | MultiLegend
    // what is printed (multi-legend keycap)
    IReadOnlyList<KeyLegend> Legends
    // what it sends, by active modifier
    IReadOnlyList<KeyOutput> Outputs
    // optional electrical link (scanned machines / debugging)
    int MatrixRow = -1, MatrixColumn = -1

KeyLegend
    string Text                           // text or glyph
    LegendPosition Position               // Center | TopLeft | TopRight | BottomLeft | BottomRight | Top | Bottom | Front
    KeyModifier Modifier = None           // which modifier surfaces this legend (for highlight)
    LegendStyle Style = Normal            // Normal | Small | Graphic

KeyOutput
    KeyModifier Modifier                  // None | Shift | Ctrl | SymbolShift | Commodore | Command | ...
    KeyOutputKind Kind                    // Character | HostKey | Sequence
    char Character
    HostKey Key
    string? Sequence                      // multi-byte / keyword token
```

### Fluent builder (Abstractions.Input)

Auto-flows Column within a row (running position += width); explicit width; section origins; stagger
via a row offset. Concise per-key helpers for the common cases (char key with shift symbol; modifier;
special host key; spacer) plus a full form for rich C64/ZX keys.

## Provision (`Machines.Base`)

`IVirtualKeyboardMachine.GetKeyboardLayout()` returns a `KeyboardLayout`.
- matrix machine → `_keyboard.BuildKeyboardLayout()` (auto) or an authored override.
- latch/other machine → return the shared family layout (e.g. `AppleKeyboards.AppleII`).

## Matrix bridge (`Chips.Base`)

`MatrixKeyboardBase.BuildKeyboardLayout(name?)` projects the matrix into the model: one section,
keys grouped by matrix row / ordered by matrix column, `AnsiChar`→char output, `ShiftedChar`→Shift
output, `ControlChar`→Ctrl output, Shift/Ctrl cells → modifiers, `Label`→centre legend,
`DisplayWidth`→Width. `MatrixRow/MatrixColumn` carried for reference. (Replaces the interim
`BuildVirtualKeyboardLayout`.)

## Controller (`Hosting`)

`VirtualKeyboardController` tracks **latched modifiers** (Shift/Ctrl/SymbolShift/Commodore/…). On a
key press it selects the `KeyOutput` whose `Modifier` matches the active modifier (falling back to
`None`), then sends Character (→ Text/QueueChar), HostKey (→ down/up), or Sequence. Modifiers latch
so combinations work on-screen (Shift+1 → '!', Ctrl+C → break, C= +key → PETSCII graphic).

## Renderer (`UI.RetroCore`, Avalonia; Blazor later)

`VirtualKeyboardControl` lays sections at their origin, places keys at (origin + row/col) × unit,
draws each `KeyLegend` at its `Position`, dispatches on `RenderMode`, colours by `Category`/`ColorKey`
(theme), keeps keys non-focusable. Highlights legends/keys for the active latched modifier. Visual
templating (per-machine colours, key images) is a later layer keyed by `ColorKey`/machine id — the
layout never changes.

## Family packages (one per family)

`Keyboards.Apple` (Apple I/II), `Keyboards.Cbm` (C64/128/VIC-20), `Keyboards.Spectrum` (ZX),
`Keyboards.Mac` (M0110 / ADB), `Keyboards.Sun` (Type-4/5). Each exposes static authored layouts
shared across the family's machines. Depend only on `Abstractions`.

## Build order (each step builds + tests before the next)

1. Model + builder in `Abstractions.Input` (+ NUnit tests for the builder geometry/outputs).
2. `MatrixKeyboardBase.BuildKeyboardLayout` → new model; update Dragon32/64 + Tiki-100 + the
   `IVirtualKeyboardMachine` contract; tests.
3. `VirtualKeyboardController` modifier-aware output selection; tests.
4. `VirtualKeyboardControl` renderer: sections + multi-legend + render-mode + theme colours.
5. `Keyboards.Apple` with the Apple II layout (authored from the real photo); wire `AppleIIMachine`.
6. Later families: `.Cbm`, `.Spectrum`, `.Sun`, `.Mac`.
```
