//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;

namespace RetroCore.Chips.Base
{
    /// <summary>Named delegate raised when the guest machine has just scanned one column / row of the keyboard matrix. UIs subscribe to light up an "activity" indicator; the paste-queue state machine uses it to advance timing.</summary>
    public delegate void KeyboardScanSignal();

    /// <summary>Named delegate raised when the paste queue transitions from non-empty to empty — UIs can dismiss a "pasting…" indicator; DAP / test harnesses use it to know a scripted input sequence has finished playing.</summary>
    public delegate void KeyboardQueueSignal();

    /// <summary>Named delegate raised when an indicator lamp (LED) on the keyboard changes state — UIs subscribe to redraw the lamp lit/unlit. The machine drives the state in from a chip signal (addressable-latch output, cassette motor relay) via <see cref="MatrixKeyboardBase.SetIndicatorState"/>.</summary>
    /// <param name="id">The indicator id whose state changed.</param>
    /// <param name="on">True when the lamp is now lit.</param>
    public delegate void KeyboardIndicatorSignal(string id, bool on);

    /// <summary>
    /// Reusable base class for emulated matrix keyboards.  Models a
    /// <c>columns × rows</c> grid (typical: 8×8 for C64, 12×8 for
    /// TIKI-100) where each cell is bound to a <see cref="HostKey"/>
    /// plus the ANSI character it produces.  Handles three jobs every
    /// retro machine's keyboard needs:
    ///
    /// <list type="number">
    ///   <item><description><b>Real-time input</b> — <see cref="KeyDown"/> /
    ///       <see cref="KeyUp"/> take UI-neutral <see cref="HostKey"/>
    ///       values from whatever front-end (SDL3, Avalonia, console,
    ///       remote) is driving the machine.</description></item>
    ///   <item><description><b>Paste / scripted text</b> — <see cref="QueueText"/>
    ///       enqueues a string of characters; the queue is drained one
    ///       key at a time into the matrix, with each key held across
    ///       <see cref="ScansPerQueuedKey"/> scan cycles so slow-polling
    ///       guests (Dragon 32, Apple II) don't miss it.</description></item>
    ///   <item><description><b>Virtual keyboard rendering</b> — <see cref="Keys"/>
    ///       exposes every defined matrix cell with its display metadata
    ///       so a UI can lay out an on-screen keyboard without knowing
    ///       the machine's internals.</description></item>
    /// </list>
    ///
    /// <para><b>Scan-polarity support:</b> <see cref="ReadKeyboardRow"/>
    /// (column-driven scan, e.g. C64 CIA1) and <see cref="ReadKeyboardCol"/>
    /// (row-driven scan, e.g. ZX Spectrum) both work on the same matrix —
    /// the machine picks whichever its hardware wiring expects.</para>
    ///
    /// <para><b>Queue-hold mechanism:</b> each queued key stays
    /// "pressed" in the matrix for <see cref="ScansPerQueuedKey"/>
    /// consecutive scans before being released and the next queued key
    /// applied.  Call <see cref="NotifyScanned"/> from the machine's
    /// keyboard-port read handler to drive this counter.</para>
    ///
    /// <para><b>Physical-Shift policy (READ THIS when porting a keyboard):</b>
    /// see <see cref="PhysicalShiftReachesMatrix"/>. Two mutually-exclusive
    /// conventions exist and the wrong one corrupts input on non-US host layouts:
    ///  - Layout-resolved-character machines (Dragon, CoCo): a host
    ///    <c>Shift+key</c> produces a finished CHARACTER (e.g. Norwegian
    ///    <c>Shift+7</c> = <c>/</c>) and the matrix synthesises that character's own
    ///    shift from its shifted/unshifted tables. These MUST set the property
    ///    <see langword="false"/> — otherwise the still-held physical Shift cell
    ///    double-shifts the injected char (<c>/</c> decodes as <c>Shift+/</c> =
    ///    <c>?</c>).
    ///  - Live-Shift-graphic machines (C64, where <c>Shift+A</c> = the spade
    ///    graphic): the guest ROM needs the physical Shift cell HELD alongside the
    ///    unshifted letter cell. These keep the default <see langword="true"/>.</para>
    /// </summary>
    public abstract class MatrixKeyboardBase : IChip
    {
        // ─── Fields ─────────────────────────────────────────────────────────

        private readonly int _columns;
        private readonly int _rows;

        // pressedKeys[col * _rows + row] — 1 = pressed, 0 = released.
        private readonly byte[] _pressedKeys;

        // Momentary-press tracking for real-time KeyDown/KeyUp (on-screen keyboard
        // clicks deliver both instantly, faster than the guest scans). Per cell:
        //   _momentaryObserved — saturating count of how many times the guest has
        //                        strobed this cell's column since the press. 0 = the
        //                        guest has not read the cell yet; any non-zero value
        //                        means it has been observed at least once.
        //   _releaseAfterScan  — set when KeyUp arrived before the cell was observed;
        //                        the cell is then held until the guest has strobed its
        //                        column enough times to span a COMPLETE scan (see
        //                        NotifyScanned) before being released.
        private readonly byte[] _momentaryObserved;
        private readonly byte[] _releaseAfterScan;

        // Per-column observation counters. Zeroed when a cell is queued-pressed.
        // Every NotifyScanned bumps every column the guest currently has
        // strobed (bit clear in _columnMask). The queue uses this to hold a
        // key until the guest has actually read the column holding it at
        // least OwnColumnObservationsRequired times — a deterministic "the
        // guest saw the press" guarantee, regardless of how fast or slow the
        // guest's scan loop runs.
        private readonly byte[] _columnScansSincePress;

        private readonly Dictionary<HostKey, MatrixKey> _keysByHost;
        // Unshifted char → cell. Populated from MatrixKey.AnsiChar.
        private readonly Dictionary<char, MatrixKey> _keysByChar;
        // Shifted char → cell. Populated from MatrixKey.ShiftedChar. Kept
        // separate from _keysByChar so QueueChar can tell which modifier the
        // match needs.
        private readonly Dictionary<char, MatrixKey> _keysByShiftedChar;
        // Ctrl-char → cell. Populated from MatrixKey.ControlChar.
        private readonly Dictionary<char, MatrixKey> _keysByCtrlChar;
        private readonly List<MatrixKey> _keys;

        // Indicator lamps (LEDs). Definitions (id/label/placement/colours) are static and
        // surfaced in the built KeyboardLayout; live on/off state is pushed in by the
        // machine from a chip signal (e.g. addressable-latch output, cassette motor) via
        // SetIndicatorState, which fires OnIndicatorChanged. Kept separate so the layout
        // is built once and the lamp blinks from hardware state without a rebuild.
        private readonly List<KeyboardIndicator> _indicators = new List<KeyboardIndicator>();
        private readonly Dictionary<string, bool> _indicatorStates = new Dictionary<string, bool>();

        // Non-matrix "decoration" layout keys (BREAK, RESET, RESTORE) that are not part of
        // the scan matrix but belong on the on-screen keyboard. Each carries its own
        // absolute Row/Column; BuildKeyboardLayout appends them to the main section.
        private readonly List<KeyDefinition> _decorationKeys = new List<KeyDefinition>();

        // Modifier cells — subclasses register them via SetShiftKey / SetCtrlKey
        // so the paste queue can press the modifier alongside the target cell
        // without the subclass having to roll its own synthesis. Null when the
        // subclass hasn't registered the modifier (machine either has no
        // such modifier or the user hasn't wired it yet).
        private MatrixKey? _shiftCell;
        private MatrixKey? _ctrlCell;

        // Paste queue
        private readonly Queue<QueuedAction> _queue = new Queue<QueuedAction>();
        private MatrixKey? _activeQueued;
        private MatrixKey? _activeShiftCell;   // shift cell pressed alongside _activeQueued — released together.
        private MatrixKey? _activeCtrlCell;    // ditto for Ctrl.
        private int _holdRemainingScans;
        // Reads still to go with only Shift/Ctrl down before _activeQueued itself is pressed.
        private int _modifierLeadRemaining;
        // When the queue last pressed or let go of a key, on the machine's clock.
        private long _queueChangeTicks;
        // Forced idle scans after each release before the next queued cell
        // is pressed. Simulates the key-up debounce window a real keyboard
        // provides — without it, a fast queue can press a new cell within
        // 1 NotifyScanned of releasing the previous one, and some guests'
        // scan loops miss the transition (they see "same cell still held"
        // instead of "key-up, new key-down").
        private int _idleScansRemaining;

        // Column whose key-up the queue is waiting for the guest to observe before pressing the
        // next (identical) cell, or -1 when not waiting. Ends the release gap as soon as the guest
        // strobes this column again — far snappier than always burning the full failsafe count.
        private int _idleObserveColumn = -1;

        // Scan state (when host reads column-by-column)
        private byte _columnMask;
        private byte _rowMask;

        // ─── Events ─────────────────────────────────────────────────────────

        /// <summary>Fires every time the guest machine scans one column (or row) of the matrix — UIs use this to light up activity indicators.</summary>
        public event KeyboardScanSignal? OnColumnScanned;

        /// <summary>Fires when the paste queue drains from non-empty to empty.</summary>
        public event KeyboardQueueSignal? OnQueueDrained;

        /// <summary>Fires when an indicator lamp (LED) changes state — only on an actual change. UIs redraw the lamp; tests assert lamp transitions.</summary>
        public event KeyboardIndicatorSignal? OnIndicatorChanged;

        // ─── IChip ───────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public string Name { get; protected set; } = "Keyboard";

        /// <inheritdoc/>
        public virtual string ChipType => "MatrixKeyboard";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <summary>Reset all pressed keys, clear the paste queue, and reset scan masks to their power-on state. Subclasses should call <c>base.Reset()</c> and then reset any machine-specific scan state.</summary>
        public virtual void Reset()
        {
            for (int i = 0; i < _pressedKeys.Length; i++)
            {
                _pressedKeys[i] = 0;
                _momentaryObserved[i] = 0;
                _releaseAfterScan[i] = 0;
            }
            ClearQueue();    // also zeros _columnScansSincePress
            _columnMask = 0;
            _rowMask = 0;
        }

        // ─── Properties ─────────────────────────────────────────────────────

        /// <summary>Number of matrix columns.</summary>
        public int Columns => _columns;

        /// <summary>Number of matrix rows.</summary>
        public int Rows => _rows;

        /// <summary>Every defined matrix cell — use for virtual-keyboard rendering and diagnostics.</summary>
        public IReadOnlyList<MatrixKey> Keys => _keys;

        /// <summary>Every defined indicator lamp (LED) on this keyboard — surfaced in the built layout so a host can render them.</summary>
        public IReadOnlyList<KeyboardIndicator> Indicators => _indicators;

        /// <summary>
        /// Builds a virtual-keyboard layout from this matrix's keys, so a host UI can render an
        /// on-screen keyboard that matches the real machine.
        /// </summary>
        /// <remarks>
        /// Keys are grouped by their matrix <see cref="MatrixKey.Row"/> (top to bottom) and ordered
        /// by <see cref="MatrixKey.Column"/> within each row, reproducing the machine's actual
        /// matrix wiring. Each key becomes a character key (when it carries a printable
        /// <see cref="MatrixKey.AnsiChar"/>), a latching modifier (Shift / Ctrl cells), or a
        /// physical-key key (control and special keys such as BREAK, CLEAR, ENTER, arrows). Width
        /// comes from <see cref="MatrixKey.DisplayWidth"/> (tenths of a standard key). The
        /// resulting layout sends input through the same paths physical typing uses.
        /// </remarks>
        /// <param name="name">
        /// A display name for the layout (defaults to the chip name).
        /// </param>
        /// <returns>
        /// A <see cref="KeyboardLayout"/> reproducing this matrix.
        /// </returns>
        public virtual KeyboardLayout BuildKeyboardLayout(string? name = null)
        {
            // One generic projection for every matrix machine: a single section whose keys are
            // grouped into rows (top to bottom) and ordered left-to-right within a row.
            //
            // By default the ELECTRICAL matrix is the layout (group by Row, order by Column) —
            // fine for keyboards whose wiring mirrors the physical key arrangement. Machines
            // whose electrical matrix scrambles the physical layout (e.g. the C64, where matrix
            // row PB0 spans DEL/3/5/7/9/+/£/1) set LayoutByDisplayCoordinates and supply each
            // key's DisplayRow / DisplayColumn so the on-screen keyboard reads like the real one.
            // Key width comes from MatrixKey.DisplayWidth either way.
            bool useDisplay = LayoutByDisplayCoordinates;

            // Size the bucket list to whichever row index space is in use.
            int rowCount = _rows;
            if (useDisplay)
            {
                for (int i = 0; i < _keys.Count; i++)
                {
                    int dr = _keys[i].DisplayRow + 1;
                    if (dr > rowCount) rowCount = dr;
                }
            }

            List<List<MatrixKey>> buckets = new List<List<MatrixKey>>(rowCount);
            for (int r = 0; r < rowCount; r++)
            {
                buckets.Add(new List<MatrixKey>());
            }

            for (int i = 0; i < _keys.Count; i++)
            {
                MatrixKey key = _keys[i];
                int row = useDisplay ? key.DisplayRow : key.Row;
                if (row < rowCount)
                {
                    buckets[row].Add(key);
                }
            }

            List<KeyDefinition> keys = new List<KeyDefinition>(_keys.Count);
            for (int r = 0; r < rowCount; r++)
            {
                List<MatrixKey> bucket = buckets[r];
                SortByLayoutColumn(bucket, useDisplay);

                // Auto-flow the column left to right by each key's width.
                double column = 0.0;
                for (int i = 0; i < bucket.Count; i++)
                {
                    MatrixKey mk = bucket[i];
                    double width = mk.DisplayWidth > 0 ? mk.DisplayWidth / 10.0 : 1.0;
                    keys.Add(ToKeyDefinition(mk, r, column, width));
                    column += width;
                }
            }

            // Append any non-matrix decoration keys (BREAK / RESET / RESTORE). They carry
            // their own absolute Row/Column, so they sit wherever the subclass placed them.
            for (int i = 0; i < _decorationKeys.Count; i++)
            {
                keys.Add(_decorationKeys[i]);
            }

            KeyboardSection section = new KeyboardSection("main", 0, 0, keys.ToArray());
            return new KeyboardLayout(name ?? Name, name ?? Name, new[] { section }, _indicators);
        }

        /// <summary>
        /// When <c>true</c>, <see cref="BuildKeyboardLayout"/> arranges the virtual
        /// keyboard by each key's <see cref="MatrixKey.DisplayRow"/> /
        /// <see cref="MatrixKey.DisplayColumn"/> (the physical key positions) instead
        /// of the electrical matrix coordinates. Subclasses whose matrix wiring does
        /// not mirror the physical keyboard set this and supply display coordinates.
        /// </summary>
        protected bool LayoutByDisplayCoordinates { get; set; }

        /// <summary>
        /// Converts one matrix key into a positioned key definition.
        /// </summary>
        /// <param name="key">
        /// The matrix key to convert.
        /// </param>
        /// <param name="row">
        /// The visual row (matrix row).
        /// </param>
        /// <param name="column">
        /// The visual column position in key-units.
        /// </param>
        /// <param name="width">
        /// The key width in key-units.
        /// </param>
        /// <returns>
        /// The equivalent <see cref="KeyDefinition"/>.
        /// </returns>
        protected static KeyDefinition ToKeyDefinition(MatrixKey key, int row, double column, double width)
        {
            KeyLegend centre = new KeyLegend(key.Label, LegendPosition.Center);

            // Shift / Ctrl cells latch (the matrix synthesizes the modifier itself via QueueChar,
            // so these are latch-only — they hold no host key).
            if (key.Key == HostKey.LeftShift || key.Key == HostKey.RightShift)
            {
                return MatrixKeyDef(row, column, width, KeyCategory.Modifier, KeyModifier.Shift, key,
                    new[] { centre }, System.Array.Empty<KeyOutput>());
            }

            if (key.Key == HostKey.LeftCtrl || key.Key == HostKey.RightCtrl)
            {
                return MatrixKeyDef(row, column, width, KeyCategory.Modifier, KeyModifier.Ctrl, key,
                    new[] { centre }, System.Array.Empty<KeyOutput>());
            }

            // Printable character cells: QueueChar maps the character to the cell; add Shift / Ctrl
            // outputs when the matrix declared a shifted / control character for the cell.
            if (key.AnsiChar >= 0x20 && key.AnsiChar < 0x7F)
            {
                List<KeyLegend> legends = new List<KeyLegend>(2);
                List<KeyOutput> outputs = new List<KeyOutput>(3);

                // A LETTER cell (lowercase ansi + its uppercase as the shifted char) shows ONE
                // uppercase legend, like a real keycap — NOT both cases. Only true symbol/number
                // keys (1→!, ;→+) get the small shifted legend on top.
                bool isLetter = key.AnsiChar >= 'a' && key.AnsiChar <= 'z'
                    && key.ShiftedChar == (char)(key.AnsiChar - 0x20);
                if (key.ShiftedChar != '\0' && !isLetter)
                {
                    legends.Add(new KeyLegend(key.ShiftedChar.ToString(), LegendPosition.Top, KeyModifier.Shift, LegendStyle.Small));
                }

                legends.Add(centre);
                outputs.Add(KeyOutput.Char(key.AnsiChar));
                if (key.ShiftedChar != '\0')
                {
                    outputs.Add(KeyOutput.Char(key.ShiftedChar, KeyModifier.Shift));
                }

                if (key.ControlChar != '\0')
                {
                    outputs.Add(KeyOutput.Char(key.ControlChar, KeyModifier.Ctrl));
                }

                return MatrixKeyDef(row, column, width, KeyCategory.Alphanumeric, KeyModifier.None, key,
                    legends.ToArray(), outputs.ToArray());
            }

            // Everything else (BREAK, CLEAR, ENTER, arrows, F-keys) sends its physical host
            // key. Function keys carry the Function category AND the "function" colour token
            // so the renderer can colour them (e.g. the BBC's red f0-f9) without each machine
            // special-casing it.
            bool isFunction = IsFunctionKey(key.Key);
            KeyCategory category = isFunction ? KeyCategory.Function : KeyCategory.Special;
            string? colorKey = isFunction ? "function" : null;
            return MatrixKeyDef(row, column, width, category, KeyModifier.None, key,
                new[] { centre }, new[] { KeyOutput.Host(key.Key) }, colorKey);
        }

        /// <summary>True when <paramref name="key"/> is a function key (F1..F12).</summary>
        /// <param name="key">The host key to classify.</param>
        /// <returns>True for F1..F12; otherwise false.</returns>
        private static bool IsFunctionKey(HostKey key)
        {
            return key >= HostKey.F1 && key <= HostKey.F12;
        }

        /// <summary>
        /// Builds a <see cref="KeyDefinition"/> carrying the originating matrix coordinates.
        /// </summary>
        /// <param name="row">Visual row.</param>
        /// <param name="column">Visual column in key-units.</param>
        /// <param name="width">Width in key-units.</param>
        /// <param name="category">Key category.</param>
        /// <param name="latch">Latched modifier, or None.</param>
        /// <param name="key">Source matrix key (for matrix coordinates).</param>
        /// <param name="legends">Legends.</param>
        /// <param name="outputs">Outputs.</param>
        /// <param name="colorKey">Optional theme colour token (e.g. "function"), or null.</param>
        /// <returns>The key definition.</returns>
        private static KeyDefinition MatrixKeyDef(int row, double column, double width, KeyCategory category, KeyModifier latch, MatrixKey key, IReadOnlyList<KeyLegend> legends, IReadOnlyList<KeyOutput> outputs, string? colorKey = null)
        {
            return new KeyDefinition(row, column, width, 1.0, category, KeyRenderMode.Text, colorKey, latch, legends, outputs, key.Row, key.Column);
        }

        /// <summary>
        /// Sorts a key bucket in place by ascending matrix column.
        /// </summary>
        /// <param name="keys">
        /// The keys to sort.
        /// </param>
        /// <param name="useDisplay">
        /// When <c>true</c>, sort by <see cref="MatrixKey.DisplayColumn"/> (the on-screen
        /// layout order); when <c>false</c>, sort by the raw matrix <see cref="MatrixKey.Column"/>.
        /// </param>
        private static void SortByLayoutColumn(List<MatrixKey> keys, bool useDisplay)
        {
            // Insertion sort — buckets are tiny (one matrix row), and it avoids a comparer alloc.
            for (int i = 1; i < keys.Count; i++)
            {
                MatrixKey current = keys[i];
                int currentCol = useDisplay ? current.DisplayColumn : current.Column;
                int j = i - 1;
                while (j >= 0 && (useDisplay ? keys[j].DisplayColumn : keys[j].Column) > currentCol)
                {
                    keys[j + 1] = keys[j];
                    j--;
                }

                keys[j + 1] = current;
            }
        }

        /// <summary>How many consecutive keyboard scans each queued key must survive before being released and the next queued key applied. Acts as a FAILSAFE cap when <see cref="OwnColumnObservationsRequired"/> is set — the queue won't hang on a cell whose column the guest never scans. Default 3.</summary>
        public int ScansPerQueuedKey { get; set; } = 3;

        /// <summary>
        /// When greater than 0, a queued cell is held until the guest has actually
        /// read the column holding it this many times (a "the guest saw
        /// the press" guarantee, independent of scan rate). When 0
        /// (default), the queue falls back to the older
        /// <see cref="ScansPerQueuedKey"/> counter that counts total
        /// <see cref="NotifyScanned"/> calls regardless of which column
        /// was strobed — works, but requires per-machine tuning because
        /// poll patterns vary wildly (Dragon BASIC polls slowly during
        /// long statements; C64 is interrupt-driven; ZX Spectrum scans
        /// by row not column). Recommended setting for column-driven
        /// machines: 2-3. Ignored on row-driven reads (these only have
        /// <see cref="ScansPerQueuedKey"/> to rely on).
        /// </summary>
        public int OwnColumnObservationsRequired { get; set; } = 0;

        /// <summary>
        /// Forced idle <see cref="NotifyScanned"/> cycles between releasing
        /// a queued cell and pressing the next one. Simulates the key-up
        /// debounce window a real keyboard provides. Without this, fast
        /// back-to-back presses can leave the guest's scan loop seeing
        /// "same cell still held" instead of "key-up, new key-down" — so
        /// the second keystroke silently disappears. Matters most when two
        /// consecutive characters live on the same matrix column (Dragon:
        /// two spaces in a row, E then G, etc.). Default 0 = no idle gap
        /// (backward-compatible). Recommended for Dragon: 8 (one full poll
        /// pass through all 8 columns — guarantees the guest sees the
        /// column released before the next press).
        /// </summary>
        public int IdleScansBetweenPresses { get; set; } = 0;

        /// <summary>
        /// The machine's clock, for <see cref="QueuedKeyTicks"/>. Null (the default): the queue counts reads only.
        /// </summary>
        public Func<long>? MachineTicks { get; set; }

        /// <summary>
        /// The least time, in ticks of <see cref="MachineTicks"/>, that a queued key is down, and that it is up
        /// before the next one, on top of the counted reads. A read of all columns with every key up still ends
        /// the wait for the next key when <see cref="KeyUpNeedsAllColumnRead"/> is set.
        /// </summary>
        /// <remarks>
        /// For a guest that takes a key only when two passes, a frame apart, read it the same: a number of reads
        /// that is enough there is far too long for one that spreads its reads over the frame.
        /// </remarks>
        public long QueuedKeyTicks { get; set; }

        /// <summary>
        /// The most keyboard reads Shift or Ctrl is down before the queued key that needs it, the way a
        /// person types. With <see cref="KeyUpNeedsAllColumnRead"/>, a read of all columns together ends the wait.
        /// 0 presses them together.
        /// </summary>
        /// <remarks>
        /// For a guest that reads the columns one after the other and takes a key from the first pass that
        /// has it. When both go down half way through a pass, after the modifier's column and before the
        /// key's, that pass has the key without its modifier. With at least one whole pass of reads here,
        /// every pass that finds the key has found the modifier before it. A guest that starts each pass
        /// with a read of all columns gets the key there, so that it is down for the whole pass.
        /// </remarks>
        public int ModifierLeadScans { get; set; } = 0;

        /// <summary>
        /// When <see langword="true"/>, the key-up idle window always counts the
        /// full <see cref="IdleScansBetweenPresses"/> cycles instead of ending early
        /// the moment the guest re-strobes the released key's column.
        /// </summary>
        /// <remarks>
        /// The early-end heuristic suits a SLOW, walking scan (Dragon / Color BASIC
        /// strobe one column at a time, so a single re-strobe of the released column
        /// really does prove the guest saw the key-up). A FAST, interrupt-driven
        /// driver that strobes ALL columns every poll (NitrOS-9 / OS-9 keydrv on the
        /// CoCo 3) re-strobes the released column on the very next poll, collapsing
        /// the gap to ~1 cycle — so its debounce treats two queued keys as one held
        /// key and the second silently vanishes ("gshell" arriving as "ghl"). Set
        /// this <see langword="true"/> for such guests so the full debounce window is
        /// honoured. Default <see langword="false"/> preserves the Dragon / C64
        /// early-end behaviour.
        /// </remarks>
        public bool RequireFullIdleScans { get; set; } = false;

        /// <summary>
        /// When <see langword="true"/>, the queue presses the next key only after the guest has read all
        /// columns at once with the last key up. <see cref="IdleScansBetweenPresses"/> is then the longest
        /// wait, for a program that never reads the keyboard that way.
        /// </summary>
        /// <remarks>
        /// For a guest that first reads all columns together and goes through them one by one only when that
        /// read shows a key: the C64 KERNAL's SCNKEY ($EA87: $00 to $DC00, then $DC01). With a key down one
        /// pass is 17 reads. A key let go and pressed again within one pass was never up for the guest, so the
        /// second of two like keys was lost; and a shifted key pressed between the reads of its two columns is
        /// taken without its shift. After an empty read of all columns the guest has seen the key-up, and its
        /// pass is over.
        /// </remarks>
        public bool KeyUpNeedsAllColumnRead { get; set; } = false;

        /// <summary>Number of keys still waiting in the paste queue.</summary>
        public int QueuedCount => _queue.Count + (_activeQueued is null ? 0 : 1);

        // ─── Constructors ───────────────────────────────────────────────────

        /// <summary>Construct an empty matrix keyboard with the given grid dimensions. Subclasses populate the matrix in their own constructor by calling <see cref="AddKey(byte, byte, HostKey, char)"/>.</summary>
        protected MatrixKeyboardBase(int columns, int rows)
        {
            _columns = columns;
            _rows = rows;
            _pressedKeys = new byte[columns * rows];
            _momentaryObserved = new byte[columns * rows];
            _releaseAfterScan = new byte[columns * rows];
            _columnScansSincePress = new byte[columns];
            _keysByHost = new Dictionary<HostKey, MatrixKey>(128);
            _keysByChar = new Dictionary<char, MatrixKey>(128);
            _keysByShiftedChar = new Dictionary<char, MatrixKey>(128);
            _keysByCtrlChar = new Dictionary<char, MatrixKey>(128);
            _keys = new List<MatrixKey>(128);
        }

        // ─── Matrix definition (called by subclasses) ───────────────────────

        /// <summary>Define a key at matrix position (<paramref name="column"/>, <paramref name="row"/>) triggered by <paramref name="host"/> and producing <paramref name="ansiChar"/> when typed unshifted. No display metadata — the virtual keyboard UI will infer a default layout.</summary>
        public void AddKey(byte column, byte row, HostKey host, char ansiChar)
        {
            AddKey(new MatrixKey(column, row, host, ansiChar));
        }

        /// <summary>Define a key with full display metadata for virtual-keyboard rendering. Use when you want precise on-screen layout (key width, visual row/column) instead of the default inferred layout.</summary>
        public void AddKey(byte column, byte row, HostKey host, char ansiChar, char shiftedChar,
            string label, byte displayRow, byte displayColumn, byte displayWidth)
        {
            AddKey(new MatrixKey(column, row, host, ansiChar, shiftedChar, label,
                displayRow, displayColumn, displayWidth));
        }

        /// <summary>Define a key from a pre-built <see cref="MatrixKey"/> descriptor. Later calls for the same <see cref="HostKey"/> or ANSI character overwrite earlier ones.</summary>
        public void AddKey(MatrixKey key)
        {
            _keys.Add(key);
            _keysByHost[key.Key] = key;
            if (key.AnsiChar != '\0')
                _keysByChar[key.AnsiChar] = key;
            if (key.ShiftedChar != '\0')
                _keysByShiftedChar[key.ShiftedChar] = key;
            if (key.ControlChar != '\0')
                _keysByCtrlChar[key.ControlChar] = key;
        }

        /// <summary>
        /// Register the matrix cell that acts as the SHIFT modifier on this
        /// machine. Called by subclasses after <see cref="AddKey(MatrixKey)"/>
        /// has populated the cell. The paste queue uses this to press Shift
        /// alongside any queued character whose cell was matched via
        /// <see cref="MatrixKey.ShiftedChar"/>.
        /// </summary>
        /// <param name="shiftHostKey">Host key registered at the shift cell (typically <see cref="HostKey.LeftShift"/>).</param>
        protected void SetShiftKey(HostKey shiftHostKey)
        {
            _keysByHost.TryGetValue(shiftHostKey, out _shiftCell);
        }

        /// <summary>
        /// Register the matrix cell that acts as the CTRL modifier on this
        /// machine. Used identically to <see cref="SetShiftKey"/>: the paste
        /// queue presses this cell alongside any queued character whose cell
        /// was matched via <see cref="MatrixKey.ControlChar"/>. Pass a machine
        /// without a CTRL key (Dragon 32, ZX Spectrum) nothing — the default
        /// is <see langword="null"/>.
        /// </summary>
        /// <param name="ctrlHostKey">Host key registered at the ctrl cell (typically <see cref="HostKey.LeftCtrl"/>).</param>
        protected void SetCtrlKey(HostKey ctrlHostKey)
        {
            _keysByHost.TryGetValue(ctrlHostKey, out _ctrlCell);
        }

        /// <summary>
        /// Register an additional <see cref="HostKey"/> that looks up the
        /// same matrix cell as <paramref name="primary"/>. Useful when a
        /// machine's keyboard responds to more than one PC key for the
        /// same function — Dragon has no Backspace key; PC Backspace
        /// should press the Left-arrow cell (which is Dragon BASIC's
        /// delete-left). No-op if <paramref name="primary"/> isn't
        /// registered.
        /// </summary>
        /// <param name="alias">Alternate host key to accept.</param>
        /// <param name="primary">Host key whose cell the alias should point at.</param>
        protected void AddHostKeyAlias(HostKey alias, HostKey primary)
        {
            if (_keysByHost.TryGetValue(primary, out MatrixKey? cell))
            {
                _keysByHost[alias] = cell;
            }
        }

        /// <summary>
        /// For every cell whose <see cref="MatrixKey.AnsiChar"/> is an
        /// uppercase A–Z letter, register the lowercase counterpart as a
        /// paste-queue alias pointing to the same cell. Call once at the
        /// end of <c>PopulateMatrix</c> on machines whose character ROM is
        /// uppercase-only (Dragon 32/64, TRS-80 Color Computer, early
        /// Apple II): pasting "hello" then plays the same keystrokes
        /// typing it with Caps Lock on would — the character ROM renders
        /// uppercase either way, but without this call the lowercase chars
        /// in the paste stream have no matrix cell and get silently dropped.
        /// </summary>
        protected void AddLowercaseLetterAliases()
        {
            for (int i = 0; i < _keys.Count; i++)
            {
                MatrixKey k = _keys[i];
                char c = k.AnsiChar;
                if (c >= 'A' && c <= 'Z')
                {
                    _keysByChar[(char)(c + 0x20)] = k;
                }
            }
        }

        /// <summary>
        /// Mirror of <see cref="AddLowercaseLetterAliases"/> for machines
        /// whose default <see cref="MatrixKey.AnsiChar"/> is lowercase
        /// (Tiki-100, Unix-style micros). For every cell with an ansi
        /// char in <c>a..z</c>, register the uppercase counterpart in the
        /// <em>shifted-char</em> table pointing to the same cell. Pasting
        /// "HELLO" then finds 'H' via the shifted route, and the
        /// queue-synth presses the Shift cell alongside the letter —
        /// producing uppercase the way Shift+letter would on the real
        /// keyboard. Requires <see cref="SetShiftKey"/> to have been
        /// called for the shift-synth to have a cell to press.
        /// </summary>
        protected void AddUppercaseLetterAsShifted()
        {
            for (int i = 0; i < _keys.Count; i++)
            {
                MatrixKey k = _keys[i];
                char c = k.AnsiChar;
                if (c >= 'a' && c <= 'z')
                {
                    _keysByShiftedChar[(char)(c - 0x20)] = k;
                }
            }
        }

        /// <summary>
        /// Register an indicator lamp (LED) definition for this keyboard. The lamp's static
        /// shape (id / label / placement / colours) is surfaced in the built
        /// <see cref="BuildKeyboardLayout"/> layout; its live on/off state is pushed in
        /// later by the machine via <see cref="SetIndicatorState"/>. Call from the subclass
        /// constructor. The lamp's initial state is unlit.
        /// </summary>
        /// <param name="indicator">The lamp definition.</param>
        protected void AddIndicator(KeyboardIndicator indicator)
        {
            _indicators.Add(indicator);
            if (!_indicatorStates.ContainsKey(indicator.Id))
            {
                _indicatorStates[indicator.Id] = false;
            }
        }

        /// <summary>
        /// Add a non-matrix "decoration" key to the on-screen keyboard — a key that is NOT
        /// part of the scan matrix but belongs on the layout (BREAK / RESET / RESTORE). The
        /// key carries its own absolute Row/Column; <see cref="BuildKeyboardLayout"/> appends
        /// it to the main section. The machine wires the key's host-key output to the real
        /// line (reset, NMI, …). Call from the subclass constructor.
        /// </summary>
        /// <param name="key">The decoration key definition.</param>
        protected void AddDecorationKey(KeyDefinition key)
        {
            _decorationKeys.Add(key);
        }

        /// <summary>The non-matrix decoration keys (BREAK / RESET / RESTORE) — for a subclass that overrides <see cref="BuildKeyboardLayout"/> and appends them itself.</summary>
        protected IReadOnlyList<KeyDefinition> DecorationKeys => _decorationKeys;

        /// <summary>
        /// Set an indicator lamp's live on/off state. The machine calls this from a chip
        /// signal handler (e.g. an addressable-latch output line changing, or a cassette
        /// motor relay) so the lamp reflects hardware state. Fires
        /// <see cref="OnIndicatorChanged"/> only when the state actually changes.
        /// </summary>
        /// <param name="id">The indicator id (matches a registered <see cref="KeyboardIndicator.Id"/>).</param>
        /// <param name="on">True to light the lamp.</param>
        public void SetIndicatorState(string id, bool on)
        {
            if (_indicatorStates.TryGetValue(id, out bool prev) && prev == on)
            {
                return;
            }

            _indicatorStates[id] = on;
            OnIndicatorChanged?.Invoke(id, on);
        }

        /// <summary>
        /// Read an indicator lamp's current on/off state.
        /// </summary>
        /// <param name="id">The indicator id.</param>
        /// <param name="on">On success, true when the lamp is lit.</param>
        /// <returns>True when a lamp with that id is registered.</returns>
        public bool TryGetIndicatorState(string id, out bool on)
        {
            return _indicatorStates.TryGetValue(id, out on);
        }

        // ─── Real-time input ────────────────────────────────────────────────

        /// <summary>
        /// Whether a physically-pressed SHIFT key is allowed to hold the matrix
        /// SHIFT cell while characters arrive via <see cref="QueueChar"/> /
        /// TextInput. Defaults to <see langword="true"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// On machines whose graphics/symbols are reached by holding Shift and
        /// pressing a key (e.g. the C64, where physical <c>Shift+A</c> decodes to
        /// the spade graphic), the live Shift cell MUST reach the matrix — keep this
        /// <see langword="true"/>.
        /// </para>
        /// <para>
        /// On machines that type punctuation through layout-resolved characters
        /// (e.g. the Dragon, where a non-US host layout produces <c>/</c> via
        /// <c>Shift+7</c>), the injected character is already self-describing: the
        /// matrix synthesises the correct shift from its own shifted/unshifted
        /// tables. A forwarded physical Shift then DOUBLE-shifts the character —
        /// <c>/</c> (the unshifted <c>/</c> cell) becomes <c>Shift+/</c> = <c>?</c>.
        /// Such machines set this to <see langword="false"/> (typically in their
        /// constructor) so the physical Shift key is ignored and only the
        /// character's own shift synthesis applies.
        /// </para>
        /// </remarks>
        protected bool PhysicalShiftReachesMatrix { get; set; } = true;

        /// <summary>
        /// Whether the host is in text-input (ASCII) mode rather than raw matrix
        /// mode. Defaults to <see langword="true"/>; the host updates it from its
        /// input-mode toggle (<c>input.mode text|matrix</c>).
        /// </summary>
        /// <remarks>
        /// Only meaningful alongside <see cref="PhysicalShiftReachesMatrix"/>: a
        /// machine that ignores the physical Shift cell does so ONLY while text
        /// input is active (the injected character already carries its own shift).
        /// In raw matrix mode the physical Shift MUST reach the matrix so the native
        /// layout's shifted keys work (e.g. the Dragon's <c>Shift+7</c> = <c>'</c>).
        /// </remarks>
        public bool TextInputActive { get; set; } = true;

        /// <summary>True when <paramref name="cell"/> is the registered SHIFT cell (by matrix position).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsShiftCell(MatrixKey cell)
            => _shiftCell != null && cell.Column == _shiftCell.Column && cell.Row == _shiftCell.Row;

        /// <summary>Record that <paramref name="key"/> is currently pressed. Resolves the <see cref="HostKey"/> to its matrix cell and marks it active.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void KeyDown(HostKey key)
        {
            if (_keysByHost.TryGetValue(key, out MatrixKey? cell))
            {
                // Drop a physical Shift press on machines that synthesise shift from
                // the injected character (see PhysicalShiftReachesMatrix) — but ONLY
                // while text input is active. Otherwise it double-shifts
                // layout-resolved punctuation (Dragon: / → ?). In raw matrix mode the
                // physical Shift must reach the matrix so native shifted keys work.
                if (!PhysicalShiftReachesMatrix && TextInputActive && IsShiftCell(cell))
                    return;

                int idx = cell.Column * _rows + cell.Row;
                _pressedKeys[idx] = 1;
                _momentaryObserved[idx] = 0;
                _releaseAfterScan[idx] = 0;
            }
        }

        /// <summary>
        /// Release a key's cell immediately, bypassing the momentary one-scan hold.
        /// </summary>
        /// <remarks>
        /// Used to undo a spuriously-pressed cell that must not linger even one scan —
        /// e.g. the synthetic LeftCtrl Windows injects with AltGr, which would otherwise
        /// register as Ctrl+key before the deferred release fires.
        /// </remarks>
        /// <param name="key">Host key whose cell to clear.</param>
        public void ForceKeyUp(HostKey key)
        {
            if (_keysByHost.TryGetValue(key, out MatrixKey? cell))
            {
                int idx = cell.Column * _rows + cell.Row;
                _pressedKeys[idx] = 0;
                _momentaryObserved[idx] = 0;
                _releaseAfterScan[idx] = 0;
            }
        }

        /// <summary>
        /// Record that <paramref name="key"/> has just been released.
        /// </summary>
        /// <remarks>
        /// If the guest hasn't yet scanned the cell since the press (a momentary
        /// on-screen-keyboard click delivering KeyDown+KeyUp back-to-back, faster
        /// than the guest's scan loop runs), the release is DEFERRED until one scan
        /// has observed the cell pressed — otherwise the keystroke would vanish
        /// between two scans. A normal held key is already observed, so it releases
        /// immediately as before.
        /// </remarks>
        /// <param name="key">Host key released.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void KeyUp(HostKey key)
        {
            if (_keysByHost.TryGetValue(key, out MatrixKey? cell))
            {
                // Symmetric with KeyDown: if the physical Shift press was dropped,
                // drop its release too (the cell was never set by this path).
                if (!PhysicalShiftReachesMatrix && TextInputActive && IsShiftCell(cell))
                    return;

                int idx = cell.Column * _rows + cell.Row;
                if (_momentaryObserved[idx] != 0)
                {
                    _pressedKeys[idx] = 0;
                    _releaseAfterScan[idx] = 0;
                }
                else
                {
                    _releaseAfterScan[idx] = 1;   // hold until one scan observes it
                }
            }
        }

        /// <summary>Query whether a given host key is currently pressed in the matrix.</summary>
        public bool IsPressed(HostKey key)
        {
            if (_keysByHost.TryGetValue(key, out MatrixKey? cell))
                return _pressedKeys[cell.Column * _rows + cell.Row] != 0;
            return false;
        }

        /// <summary>Number of keys currently pressed — useful for n-key-rollover diagnostics.</summary>
        public int NumKeysDown()
        {
            int count = 0;
            for (int i = 0; i < _pressedKeys.Length; i++)
                if (_pressedKeys[i] != 0) count++;
            return count;
        }

        /// <summary>Look up the matrix cell for a given host key, or <c>null</c> if the key isn't in the matrix.</summary>
        public MatrixKey? GetKey(HostKey key)
        {
            _keysByHost.TryGetValue(key, out MatrixKey? cell);
            return cell;
        }

        /// <summary>Look up the matrix cell for a given ANSI character (typed unshifted or shifted), or <c>null</c> if the character isn't mapped.</summary>
        public MatrixKey? GetKey(char ansiChar)
        {
            _keysByChar.TryGetValue(ansiChar, out MatrixKey? cell);
            return cell;
        }

        // ─── Paste / scripted input ─────────────────────────────────────────

        /// <summary>Queue one character for playback into the matrix. Lookup order: Ctrl table → unshifted table → shifted table. When the match needs a modifier and the modifier cell has been registered (via <see cref="SetShiftKey"/> / <see cref="SetCtrlKey"/>), the playback presses both cells together. Unknown characters are silently dropped.</summary>
        public void QueueChar(char c)
        {
            if (_keysByCtrlChar.TryGetValue(c, out MatrixKey? ctrlCell))
            {
                _queue.Enqueue(new QueuedAction(c, ctrlCell, needShift: false, needCtrl: true));
                return;
            }
            if (_keysByChar.TryGetValue(c, out MatrixKey? unshiftedCell))
            {
                _queue.Enqueue(new QueuedAction(c, unshiftedCell, needShift: false, needCtrl: false));
                return;
            }
            if (_keysByShiftedChar.TryGetValue(c, out MatrixKey? shiftedCell))
            {
                _queue.Enqueue(new QueuedAction(c, shiftedCell, needShift: true, needCtrl: false));
            }
        }

        /// <summary>Queue a full string for playback — each character is enqueued via <see cref="QueueChar"/>. Typical use: host-side "Paste clipboard" into the emulated machine, or DAP / test-harness scripted input.</summary>
        public void QueueText(string text)
        {
            for (int i = 0; i < text.Length; i++)
                QueueChar(text[i]);
        }

        /// <summary>Immediately drop every queued action and release any queued key currently held in the matrix. Does not affect real-time keys pressed via <see cref="KeyDown"/>.</summary>
        public void ClearQueue()
        {
            if (_activeQueued is MatrixKey active)
            {
                _pressedKeys[active.Column * _rows + active.Row] = 0;
                _activeQueued = null;
            }
            if (_activeShiftCell is MatrixKey shift)
            {
                _pressedKeys[shift.Column * _rows + shift.Row] = 0;
                _activeShiftCell = null;
            }
            if (_activeCtrlCell is MatrixKey ctrl)
            {
                _pressedKeys[ctrl.Column * _rows + ctrl.Row] = 0;
                _activeCtrlCell = null;
            }
            _queue.Clear();
            _holdRemainingScans = 0;
            _modifierLeadRemaining = 0;
            _idleScansRemaining = 0;
            _idleObserveColumn = -1;
            for (int i = 0; i < _columnScansSincePress.Length; i++) _columnScansSincePress[i] = 0;
        }

        // ─── Machine-side: scan logic + queue advance ───────────────────────

        /// <summary>Drive the scan-column mask. On column-driven machines (e.g. C64 CIA1 Port A) write before reading <see cref="ReadKeyboardRow"/>. Bit N = 0 means column N is being strobed.</summary>
        public void SetKeyboardColumn(byte mask) => _columnMask = mask;

        /// <summary>Drive the scan-row mask. On row-driven machines (e.g. ZX Spectrum) write before reading <see cref="ReadKeyboardCol"/>. Bit N = 0 means row N is being strobed.</summary>
        public void SetKeyboardRow(byte mask) => _rowMask = mask;

        /// <summary>Read the combined row byte for every currently-strobed column — one bit per row, inverted (pressed = 0). Typical call path: C64 reads CIA1 Port B, which triggers this. Declared <see langword="virtual"/> so a machine with extra scan columns beyond the 8 strobed via the standard column mask (e.g. the C128's VIC-IIe K0/K1/K2 extended-keyboard lines) can override it and OR its additional contribution into the standard 8-column result.</summary>
        public virtual byte ReadKeyboardRow()
        {
            NotifyScanned();

            byte result = 0;
            for (int col = 0; col < 8 && col < _columns; col++)
            {
                byte columnBit = (byte)(1 << col);
                if ((_columnMask & columnBit) == 0)
                    result |= PressedInColumn((byte)col);
            }
            // Invert — pressed keys are 0 on the wire, floating-high bits are 1.
            return (byte)~result;
        }

        /// <summary>
        /// The byte <see cref="ReadKeyboardRow"/> would give, without counting as a scan: the queue of typed keys stays
        /// where it is.
        /// </summary>
        /// <returns>
        /// One bit per row for the strobed columns, 0 = key down.
        /// </returns>
        public byte PeekStrobedRows()
        {
            byte result = 0;
            for (int col = 0; col < 8 && col < _columns; col++)
            {
                if ((_columnMask & (1 << col)) == 0) result |= PressedInColumn((byte)col);
            }
            return (byte)~result;
        }

        /// <summary>Read the combined column byte for every currently-strobed row — one bit per column, inverted (pressed = 0). ZX-Spectrum-style wiring.</summary>
        public byte ReadKeyboardCol()
        {
            NotifyScanned();

            byte result = 0;
            for (int row = 0; row < 8 && row < _rows; row++)
            {
                byte rowBit = (byte)(1 << row);
                if ((_rowMask & rowBit) == 0)
                    result |= PressedInRow((byte)row);
            }
            return (byte)~result;
        }

        /// <summary>Read a specific row by index regardless of the active row mask — used by ZX Spectrum's port-address-based row selection.</summary>
        public byte ReadSpecificKeyboardRow(byte row)
        {
            NotifyScanned();
            return (byte)~PressedInRow(row);
        }

        /// <summary>
        /// Peek a row's pressed-column bits WITHOUT advancing the scan queue
        /// (no <see cref="NotifyScanned"/>). Use to drive interrupt lines / port
        /// inputs that must reflect the current matrix state but are sampled far
        /// more often than the guest actually strobes the matrix — e.g. the BBC
        /// Micro CA2 keyboard-interrupt line, which the machine recomputes on
        /// every Port A access across all columns and rows. Same bit convention
        /// as <see cref="ReadSpecificKeyboardRow"/> (0 = key down).
        /// </summary>
        /// <param name="row">Matrix row index.</param>
        /// <returns>One bit per column, 0 = key down, for the requested row.</returns>
        public byte PeekKeyboardRow(byte row)
        {
            return (byte)~PressedInRow(row);
        }

        /// <summary>
        /// Peek a single matrix cell's pressed state WITHOUT advancing the scan
        /// queue. Unlike the byte-wide row reads, this is correct for matrices
        /// wider than 8 columns (e.g. the BBC Micro's 10-column matrix, where a
        /// byte row read cannot represent columns 8 and 9). Out-of-range indices
        /// return false.
        /// </summary>
        /// <param name="column">Matrix column index.</param>
        /// <param name="row">Matrix row index.</param>
        /// <returns>True when the addressed key is currently pressed.</returns>
        public bool PeekKey(int column, int row)
        {
            if ((uint)column >= (uint)_columns || (uint)row >= (uint)_rows)
                return false;
            return _pressedKeys[column * _rows + row] != 0;
        }

        /// <summary>Call from the machine's keyboard-port read handler each time the guest scans the matrix. Drives the queued-key state machine (pressing each queued key long enough for the scan loop to see it), bumps per-column observation counters for every currently-strobed column (feeds <see cref="OwnColumnObservationsRequired"/>), and fires <see cref="OnColumnScanned"/> so UI indicators can react.</summary>
        public void NotifyScanned()
        {
            // Bump observation counters for every column the guest currently
            // has strobed (bit clear in _columnMask). Ignored by the queue
            // when OwnColumnObservationsRequired is 0 — overhead is a short
            // byte-array pass, cost is negligible.
            //
            // Walk ALL columns, not just 0..7. The _columnMask strobe byte only has 8
            // bits, so columns 8 and 9 (only the BBC's 10-wide matrix has them) read as
            // "strobed" (mask bit 0) and are always processed — which is exactly right:
            // without this, a physical key in column 8/9 (BBC RETURN, DELETE, COPY,
            // cursors, [ ] \ / _ ^) never completes its deferred release and STAYS DOWN,
            // jamming the guest (e.g. RETURN held = endless new-line loop).
            int cols = _columns;
            for (int col = 0; col < cols; col++)
            {
                if ((_columnMask & (1 << col)) == 0)
                {
                    byte v = _columnScansSincePress[col];
                    if (v < byte.MaxValue) _columnScansSincePress[col] = (byte)(v + 1);

                    // Momentary-press bookkeeping for this strobed column's cells:
                    // mark a pressed cell observed (the guest reads it this scan),
                    // and complete a deferred release one scan after it was observed
                    // so a fast KeyDown+KeyUp click still survives a full scan.
                    int baseIdx = col * _rows;

                    // A deferred (tap) release must keep the cell held DOWN across a
                    // COMPLETE guest scan. Some drivers do an "is any key down?"
                    // pre-check read and THEN a per-column walk within a single logical
                    // scan (NitrOS-9 / OS-9 keydrv on the CoCo 3 reads PIA0 Port A about
                    // ten times per 60 Hz scan). Releasing on the FIRST column strobe
                    // after the pre-check observed the cell would make the walk find it
                    // already gone — the pre-check counted a key, the walk decodes
                    // nothing, and the keystroke silently vanishes. Hold for the same
                    // "the guest saw it" count the paste queue uses; 2 when unset
                    // preserves the original single-read-per-scan behaviour.
                    int holdScans = OwnColumnObservationsRequired > 0 ? OwnColumnObservationsRequired : 2;
                    for (int row = 0; row < _rows; row++)
                    {
                        int idx = baseIdx + row;
                        if (_pressedKeys[idx] == 0) continue;

                        // Count this strobe of the cell's column (saturating).
                        if (_momentaryObserved[idx] < byte.MaxValue)
                            _momentaryObserved[idx] = (byte)(_momentaryObserved[idx] + 1);

                        // Complete a deferred release only once the cell has been
                        // strobed enough times to have spanned a whole scan.
                        if (_releaseAfterScan[idx] != 0 && _momentaryObserved[idx] >= holdScans)
                        {
                            _pressedKeys[idx] = 0;
                            _releaseAfterScan[idx] = 0;
                            _momentaryObserved[idx] = 0;
                        }
                    }
                }
            }
            OnColumnScanned?.Invoke();
            TickQueue();
        }

        // ─── Internals ──────────────────────────────────────────────────────

        private void TickQueue()
        {
            if (_activeQueued is MatrixKey waiting && _modifierLeadRemaining > 0)
            {
                // A read of all columns starts a new pass, and that pass finds the modifier.
                _modifierLeadRemaining = IsAllColumnRead ? 0 : _modifierLeadRemaining - 1;
                if (_modifierLeadRemaining == 0)
                {
                    PressQueuedCell(waiting);
                }
            }
            else if (_activeQueued is MatrixKey active)
            {
                _holdRemainingScans--;

                // Release decision: two gates, each can trigger.
                //   1. Own-column observation gate (preferred — deterministic):
                //      release once the guest has strobed the pressed cell's
                //      column at least OwnColumnObservationsRequired times.
                //   2. Scan-count failsafe (prevents hang): release if the
                //      total NotifyScanned count since press hits
                //      ScansPerQueuedKey. Matters when the guest never scans
                //      the column at all (row-driven scan, degenerate
                //      patterns) — without this the queue would stall.
                bool observedEnough = OwnColumnObservationsRequired > 0
                    && _columnScansSincePress[active.Column] >= OwnColumnObservationsRequired;
                bool shouldRelease = (observedEnough || _holdRemainingScans <= 0) && QueuedKeyTimeIsOver();

                if (shouldRelease)
                {
                    _pressedKeys[active.Column * _rows + active.Row] = 0;
                    _activeQueued = null;
                    MarkQueueChange();
                    if (_activeShiftCell is MatrixKey shift)
                    {
                        _pressedKeys[shift.Column * _rows + shift.Row] = 0;
                        _activeShiftCell = null;
                    }
                    if (_activeCtrlCell is MatrixKey ctrl)
                    {
                        _pressedKeys[ctrl.Column * _rows + ctrl.Row] = 0;
                        _activeCtrlCell = null;
                    }
                    _idleScansRemaining = IdleScansBetweenPresses;
                    _idleObserveColumn = -1;

                    // When the NEXT queued key presses the SAME cell, the guest must observe a
                    // key-up between the two presses or it reads one key (e.g. the "oo" in "boot").
                    // Rather than burn a fixed number of scans, wait only until the guest next
                    // strobes this column (it has now seen the key-up), capped at ScansPerQueuedKey
                    // as a failsafe so a guest that never scans the column can't hang the queue.
                    // Different cells need no gap — the cell change is itself observable.
                    if (_queue.Count > 0)
                    {
                        MatrixKey nextCell = _queue.Peek().Cell;
                        if (nextCell.Column == active.Column && nextCell.Row == active.Row)
                        {
                            _idleObserveColumn = active.Column;
                            _columnScansSincePress[active.Column] = 0;
                            if (_idleScansRemaining < ScansPerQueuedKey)
                            {
                                _idleScansRemaining = ScansPerQueuedKey;
                            }
                        }
                    }

                    if (_queue.Count == 0)
                        OnQueueDrained?.Invoke();
                }
            }
            else if (_idleScansRemaining > 0)
            {
                // Key-up window. End it early as soon as the guest has strobed the released cell's
                // column (it has now observed the key-up); otherwise count down the failsafe.
                // RequireFullIdleScans disables the early-end for fast, all-columns-at-once
                // pollers (OS-9 keydrv) where a single re-strobe does NOT prove a debounced
                // key-up — there we must burn the whole IdleScansBetweenPresses window.
                if (KeyUpNeedsAllColumnRead)
                {
                    // This read finds the key up; the next one may find the next key down.
                    bool allColumnsRead = _columnMask == 0;
                    _idleScansRemaining = allColumnsRead ? 0 : _idleScansRemaining - 1;
                }
                else if (!RequireFullIdleScans && _idleObserveColumn >= 0 && _columnScansSincePress[_idleObserveColumn] >= 1)
                {
                    _idleScansRemaining = 0;
                    _idleObserveColumn = -1;
                }
                else
                {
                    _idleScansRemaining--;
                }
            }
            else if (_queue.Count > 0 && (IsAllColumnRead || QueuedKeyTimeIsOver()))
            {
                QueuedAction next = _queue.Dequeue();
                _activeQueued = next.Cell;
                if (QueuedCharNeedsShift(next.Character, next.NeedShift) && _shiftCell is MatrixKey shiftCell)
                {
                    _pressedKeys[shiftCell.Column * _rows + shiftCell.Row] = 1;
                    _activeShiftCell = shiftCell;
                }
                if (next.NeedCtrl && _ctrlCell is MatrixKey ctrlCell)
                {
                    _pressedKeys[ctrlCell.Column * _rows + ctrlCell.Row] = 1;
                    _activeCtrlCell = ctrlCell;
                }

                bool hasModifier = _activeShiftCell != null || _activeCtrlCell != null;
                _modifierLeadRemaining = hasModifier && !IsAllColumnRead ? ModifierLeadScans : 0;
                if (_modifierLeadRemaining == 0)
                {
                    PressQueuedCell(next.Cell);
                }
            }
        }

        // Only for a guest known to read this way: a machine that counts its columns itself never sets the
        // mask, and it stays 0.
        private bool IsAllColumnRead => KeyUpNeedsAllColumnRead && _columnMask == 0;

        /// <summary>
        /// Whether a queued character needs SHIFT for the system that reads the keyboard now, in the state its
        /// letters are in. Asked when the key goes down.
        /// </summary>
        /// <param name="c">The queued character.</param>
        /// <param name="shiftedOnKey">Whether the key has this character as its shifted one.</param>
        protected virtual bool QueuedCharNeedsShift(char c, bool shiftedOnKey) => shiftedOnKey;

        private bool QueuedKeyTimeIsOver()
            => MachineTicks == null || MachineTicks() - _queueChangeTicks >= QueuedKeyTicks;

        private void MarkQueueChange()
        {
            if (MachineTicks != null)
            {
                _queueChangeTicks = MachineTicks();
            }
        }

        private void PressQueuedCell(MatrixKey cell)
        {
            MarkQueueChange();
            _holdRemainingScans = ScansPerQueuedKey;
            // Reset observation counter for the pressed cell's column so
            // only scans AFTER the press count toward release.
            _columnScansSincePress[cell.Column] = 0;
            _pressedKeys[cell.Column * _rows + cell.Row] = 1;
        }

        /// <summary>The keys that are down in one column: bit N set means the key in row N is pressed.</summary>
        /// <param name="col">The column.</param>
        protected byte PressedInColumn(byte col)
        {
            byte result = 0;
            int baseIdx = col * _rows;
            int maxRow = _rows < 8 ? _rows : 8;
            for (int row = 0; row < maxRow; row++)
                result |= (byte)(_pressedKeys[baseIdx + row] << row);
            return result;
        }

        private byte PressedInRow(byte row)
        {
            byte result = 0;
            int maxCol = _columns < 8 ? _columns : 8;
            for (int col = 0; col < maxCol; col++)
                result |= (byte)(_pressedKeys[col * _rows + row] << col);
            return result;
        }

        // ─── Nested types ───────────────────────────────────────────────────

        private readonly struct QueuedAction
        {
            public readonly char Character;
            public readonly MatrixKey Cell;
            public readonly bool NeedShift;
            public readonly bool NeedCtrl;

            public QueuedAction(char character, MatrixKey cell, bool needShift, bool needCtrl)
            {
                Character = character;
                Cell = cell;
                NeedShift = needShift;
                NeedCtrl = needCtrl;
            }
        }
    }
}
