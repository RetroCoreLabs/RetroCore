//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// A keyboard modifier that selects which legend a key shows and which output it sends.
    /// </summary>
    /// <remarks>
    /// Extensible across machine families: the universal modifiers plus the machine-specific ones
    /// (ZX Symbol-Shift, Commodore key, Macintosh Command / Option, Sun Meta, BBC-style Function).
    /// A virtual key's <see cref="KeyOutput"/> and <see cref="KeyLegend"/> entries reference one of
    /// these; the on-screen keyboard latches the active modifier to pick the matching output.
    /// </remarks>
    public enum KeyModifier
    {
        /// <summary>No modifier — the key's unshifted output / primary legend.</summary>
        None = 0,

        /// <summary>Shift.</summary>
        Shift = 1,

        /// <summary>Control.</summary>
        Ctrl = 2,

        /// <summary>Alt / AltGr.</summary>
        Alt = 3,

        /// <summary>ZX Spectrum Symbol-Shift.</summary>
        SymbolShift = 4,

        /// <summary>Commodore (C=) key.</summary>
        Commodore = 5,

        /// <summary>Macintosh Command (Apple) key.</summary>
        Command = 6,

        /// <summary>Macintosh Option key.</summary>
        Option = 7,

        /// <summary>Sun / UNIX Meta key.</summary>
        Meta = 8,

        /// <summary>ZX Spectrum Extended mode (Caps-Shift + Symbol-Shift).</summary>
        Extended = 9,

        /// <summary>Graphics mode (graph / graphic shift on some machines).</summary>
        Graph = 10,

        /// <summary>
        /// A generic sticky latch that holds a key's matrix cell down without
        /// changing any other key's character output — for non-character keys that
        /// need to stay pressed while another key is clicked on the on-screen
        /// keyboard (e.g. C64 RUN/STOP, so RUN/STOP + RESTORE can be triggered with
        /// a mouse). Deliberately excluded from the modifier-resolution priority.
        /// </summary>
        Sticky = 11,
    }

    /// <summary>
    /// Broad classification of a key, used for theming and behaviour.
    /// </summary>
    public enum KeyCategory
    {
        /// <summary>A letter, digit, or symbol key.</summary>
        Alphanumeric = 0,

        /// <summary>A latching modifier key (Shift, Ctrl, Symbol-Shift, Commodore, …).</summary>
        Modifier = 1,

        /// <summary>A special key (Enter, Backspace, BREAK, RESET, arrows, …).</summary>
        Special = 2,

        /// <summary>A function key (F1…F12, programmable keys).</summary>
        Function = 3,

        /// <summary>A system key (Space, Tab, Esc).</summary>
        System = 4,

        /// <summary>A blank spacer occupying layout width but not pressable.</summary>
        Spacer = 5,
    }

    /// <summary>
    /// How the renderer should draw a key's legends.
    /// </summary>
    public enum KeyRenderMode
    {
        /// <summary>Let the renderer choose based on the legends present (the usual case).</summary>
        Auto = 0,

        /// <summary>Plain text legend(s).</summary>
        Text = 1,

        /// <summary>A drawn symbol / glyph (arrows, graphic characters).</summary>
        Symbol = 2,

        /// <summary>A word printed on the key (ZX Spectrum BASIC keyword).</summary>
        Word = 3,

        /// <summary>Several legends at distinct positions (C64 four-corner, ZX multi-token).</summary>
        MultiLegend = 4,
    }

    /// <summary>
    /// Where a legend sits on the keycap.
    /// </summary>
    public enum LegendPosition
    {
        /// <summary>Centre of the keycap.</summary>
        Center = 0,

        /// <summary>Top-left corner.</summary>
        TopLeft = 1,

        /// <summary>Top-right corner.</summary>
        TopRight = 2,

        /// <summary>Bottom-left corner.</summary>
        BottomLeft = 3,

        /// <summary>Bottom-right corner.</summary>
        BottomRight = 4,

        /// <summary>Top centre (above the primary legend).</summary>
        Top = 5,

        /// <summary>Bottom centre (below the primary legend).</summary>
        Bottom = 6,

        /// <summary>Front face of the keycap (ZX Spectrum symbol-shift legends).</summary>
        Front = 7,

        /// <summary>In the gap ABOVE the keycap (outside it). ZX Spectrum extended-mode tokens and the number-row colour / edit labels. Multiple AboveKey legends stack upward.</summary>
        AboveKey = 8,

        /// <summary>In the gap BELOW the keycap (outside it). ZX Spectrum extended + symbol-shift tokens. Multiple BelowKey legends stack downward.</summary>
        BelowKey = 9,
    }

    /// <summary>
    /// Visual style hint for a legend.
    /// </summary>
    public enum LegendStyle
    {
        /// <summary>Normal text.</summary>
        Normal = 0,

        /// <summary>Smaller secondary text.</summary>
        Small = 1,

        /// <summary>A graphic glyph (PETSCII, block graphics).</summary>
        Graphic = 2,
    }

    /// <summary>
    /// What kind of value a key output carries.
    /// </summary>
    public enum KeyOutputKind
    {
        /// <summary>A single character routed like physical typing (matrix QueueChar / latch TextInput).</summary>
        Character = 0,

        /// <summary>A physical host key sent as a press and release.</summary>
        HostKey = 1,

        /// <summary>A multi-character sequence or token (BASIC keyword, escape sequence).</summary>
        Sequence = 2,

        /// <summary>
        /// One raw key code, sent as the machine's own keyboard would send it. For keyboards on a
        /// serial line whose keys have no host key to stand in for them (a terminal's ROLL UP, DEL
        /// CHAR, ER PAGE); the machine takes it through <c>IKeyCodeMachine.SendKeyCode</c>.
        /// </summary>
        KeyCode = 3,
    }

    /// <summary>
    /// Where an indicator lamp (LED) sits on a virtual keyboard.
    /// </summary>
    /// <remarks>
    /// Two placements, both lit live from the machine's reported state:
    ///  - <see cref="OnKey"/> — the lamp is drawn inside a key (a CAPS LOCK key's own
    ///    LED, the way many keyboards build the lamp into the keycap).
    ///  - <see cref="Standalone"/> — the lamp is positioned on the keyboard but
    ///    disconnected from any key (a cassette-motor light, or the BBC Micro's three
    ///    lower-left lamps), placed by its own row / column.
    /// </remarks>
    public enum IndicatorPlacement
    {
        /// <summary>The lamp is drawn inside the key that references it.</summary>
        OnKey = 0,

        /// <summary>The lamp is a free-standing lamp positioned by its own row / column.</summary>
        Standalone = 1,
    }
}
