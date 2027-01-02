//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/commodore/clcd.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, smf, Mike Naberezny
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// The Commodore LCD keyboard — an 8x8 key matrix plus an 8-bit SPECIAL (modifier) byte, scanned
    /// by the KERNAL serially through VIA0's shift register. Built on <see cref="MatrixKeyboardBase"/>
    /// so it inherits real-time input, the paste queue, and on-screen virtual-keyboard rendering; this
    /// subclass only defines the keys and drives the machine-specific serial scan.
    /// </summary>
    /// <remarks>
    /// <para><b>Matrix layout</b></para>
    /// <para>Rows 0-7 are the physical key matrix (one bit per column); row 8
    /// holds the SPECIAL modifier byte — STOP (col 0), CAPS-LOCK (col 1), SHIFT (col 2), CONTROL
    /// (col 3) and the Commodore key (col 4). The electrical wiring is scrambled relative to the
    /// physical keyboard, so every key carries display coordinates and the layout is built from those.</para>
    ///
    /// <para><b>Scan protocol</b></para>
    /// <para>Reproduced from the hardware behaviour:
    ///  - VIA0 port A = the active-low row select (a 0 bit selects that row to be read).
    ///  - VIA0 port B bit 0 = SL: a rising edge latches a 16-bit shift value — high byte = AND of the
    ///    selected rows' (active-low) column states, low byte = the SPECIAL modifier byte.
    ///  - The VIA shift-clocks the value in under PHI2; on each bit the keyboard drives CB2 with the
    ///    inverted MSB (so a pressed key reads back as 1), MSB first.</para>
    ///
    /// <para>Sources: Commodore's hardware description, and MAME's <c>clcd.cpp</c> (see
    /// THIRD-PARTY-NOTICES.txt).</para>
    /// </remarks>
    // A key matrix, not a chip: no maker, part number or year is stated.
    // The size of the matrix is not the same in all sources. "LCD Portable Computer Specification" (Commodore, January 1984),
    // section 2.1.4: "The keyboard is scanned as a 10 x 8 matrix using a Rockwell 65C24 PIAT". This class has 8 by 8 keys
    // and a byte of modifier keys, read through the shift register of a VIA, and rests on the code; the page that holds
    // the specification says the machines that were built differ from it. So the description names no size.
    [Chip(0,
        Name = "Keyboard",
        Description = "The key matrix and the byte of the modifier keys, which the KERNAL reads bit by bit through the shift register of VIA 0.")]
    public sealed class CommodoreLcdKeyboard : MatrixKeyboardBase, ISchedulableDevice
    {
        // ── Constants ──────────────────────────────────────────────────────
        private const int MatrixColumns = 8;
        private const int MatrixRows = 9;      // rows 0-7 = key matrix, row 8 = SPECIAL modifiers
        private const int SpecialRow = 8;

        // SPECIAL byte bit positions (the columns of row 8).
        private const int SpStop = 0;
        private const int SpCapsLock = 1;
        private const int SpShift = 2;
        private const int SpControl = 3;
        private const int SpCbm = 4;

        // Cold-start force-format: the LCD persists its state to battery-backed RAM. With no saved
        // state the KERNAL would stall on "COULD NOT RESTORE PREVIOUS STATE"; holding CBM+SHIFT+STOP
        // for the first few scans requests a clean init instead. We have no persistence, so every boot
        // is "fresh" → force the combo for the first 10 snapshots. 0xFFEA = ~0x15 clears the
        // STOP/SHIFT/CBM SPECIAL bits (active low = pressed).
        private const int ForceFormatSnapshots = 10;
        private const int ForceFormatShiftValue = 0xFFEA;

        // Display key widths, in tenths of a key-unit.
        private const byte W = 10;     // standard key
        private const byte Wf = 12;    // function key
        private const byte Wwide = 14; // ESC / CLR / DEL / STOP
        private const byte Wtab = 15;  // TAB / CTRL
        private const byte Wret = 18;  // RETURN
        private const byte Wsh = 16;   // SHIFT
        private const byte Wcaps = 20; // CAPS LOCK
        private const byte Wspace = 64;

        // ── Fields ─────────────────────────────────────────────────────────
        private readonly MOS6522VIA _via0;

        // Serial-scan state.
        private int _keyPoll;            // last SL state
        private int _keyShift;           // 16-bit shift value latched on SL
        private int _forceFormatCount;

        // ── Properties ─────────────────────────────────────────────────────
        /// <summary>
        /// True when this is a cold start with no persisted NVRAM — the keyboard then forces the
        /// CBM+SHIFT+STOP clean-init combo for the first few scans. Set false when the machine has
        /// restored a valid NVRAM image, so the KERNAL restores the saved state instead of formatting.
        /// </summary>
        public bool ColdStart { get; set; } = true;

        // ── DIAG counters (used by the live boot regressions) ──────────────
        /// <summary>
        /// DIAG: total SL (shift-load) rising edges seen — proves the KERNAL is scanning.
        /// </summary>
        public long DbgSlPulses;

        /// <summary>
        /// DIAG: total serial bits clocked out on CB2 (8 per SR read).
        /// </summary>
        public long DbgShiftBits;

        /// <summary>
        /// DIAG: the most recent 16-bit value latched on an SL pulse (high=columns, low=special).
        /// </summary>
        public int DbgLastKeyShift;

        /// <summary>
        /// DIAG: the most recent row-select value seen on VIA0 port A.
        /// </summary>
        public byte DbgLastKeyRow;

        /// <summary>
        /// DIAG: PeekKeyboardRow(2) as read from inside the SL-latch computation.
        /// </summary>
        public byte DbgScanRow2;

        /// <summary>
        /// DIAG: PeekKey(1,2) ('A' cell) as read from inside the SL-latch computation.
        /// </summary>
        public bool DbgScanKeyA;

        /// <summary>
        /// DIAG: the 16-bit latch captured specifically on an all-rows full scan (keyRow=0).
        /// </summary>
        public int DbgFullScanKeyShift = -1;

        /// <summary>
        /// DIAG: remaining cold-start force-format snapshots.
        /// </summary>
        public int DbgForceFormatRemaining => _forceFormatCount;

        // ── Constructors ───────────────────────────────────────────────────
        /// <summary>
        /// Construct the keyboard, define the matrix, and wire it to VIA0's scan lines.
        /// </summary>
        /// <param name="via0">
        /// VIA0 — port A row select, port B SL line, shift register CB1/CB2.
        /// </param>
        public CommodoreLcdKeyboard(MOS6522VIA via0)
            : base(MatrixColumns, MatrixRows)
        {
            _via0 = via0;
            Name = "Commodore LCD Keyboard";

            // The KERNAL decodes Shift+key from the SPECIAL byte itself, so the physical SHIFT cell
            // must be held alongside the letter (live-shift machine).
            LayoutByDisplayCoordinates = true;
            PhysicalShiftReachesMatrix = true;
            // One logical 60 Hz KERNAL scan issues several SL pulses (a full all-rows read plus a
            // per-row walk), and each SL pulse drives NotifyScanned. Hold a queued key briefly (so the
            // KERNAL registers exactly one fresh press, not an auto-repeat) and leave a long idle gap so
            // its debounce counter fully expires before the next key — otherwise characters double or drop.
            // Tuned in LOGICAL 60 Hz scans (NotifyScanned fires once per scan from Clock()). Hold each
            // queued key for two scans so the KERNAL reliably registers exactly one fresh press
            // regardless of which matrix row it sits on, then force a full three-scan idle gap so the
            // previous key is unambiguously released before the next — critical when consecutive keys
            // share a matrix column (e.g. I and N both sit on column 4), where an overlapping release
            // would otherwise let the lingering key be re-read in the next slot.
            ScansPerQueuedKey = 4;
            IdleScansBetweenPresses = 3;
            RequireFullIdleScans = true;

            PopulateMatrix();

            // Register the modifier cells so the paste queue can synthesise them for shifted/control
            // characters, and so both physical SHIFT keys map to the one electrical SHIFT line.
            SetShiftKey(HostKey.LeftShift);
            SetCtrlKey(HostKey.LeftCtrl);

            _via0.OnPortBOutput += (data, mask) => WriteSl(data & 0x01);
            _via0.OnShiftInClock += ShiftOutNextBit;
        }

        // ── Public methods ─────────────────────────────────────────────────
        /// <summary>
        /// Reset the matrix, paste queue, scan state, and re-arm the cold-start force-format.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _keyPoll = 0;
            _keyShift = 0;
            // Only force the clean-init combo on a true cold start; a restored NVRAM boots normally.
            _forceFormatCount = ColdStart ? ForceFormatSnapshots : 0;
        }

        /// <summary>
        /// Scheduled tick at the KERNAL's 60 Hz keyboard-scan rate — advances the paste queue exactly
        /// once per logical scan.
        /// </summary>
        /// <param name="tick">
        /// Scheduler timing for this tick (unused — the registered 60 Hz rate is the contract).
        /// </param>
        /// <remarks>
        /// The queue must be advanced once per logical keyboard scan, but the serial scan issues a
        /// variable, row-dependent number of SL pulses per scan, so it cannot be driven from
        /// <c>WriteSl</c>. Registering the keyboard with the device scheduler at the 60 Hz scan rate
        /// gives a clean once-per-scan anchor that holds every queued key for the same number of real
        /// scans regardless of its matrix row.
        /// </remarks>
        public void Clock(in SchedulerTick tick)
        {
            ScanCount++;
            NotifyScanned();

            // DIAG: record the matrix cell(s) currently pressed this scan, so a test can compare what
            // the queue applies against what the KERNAL ultimately decodes.
            if (DbgCaptureCells != null)
            {
                for (int row = 0; row < 8; row++)
                    for (int col = 0; col < 8; col++)
                        if (PeekKey(col, row))
                            DbgCaptureCells.Append($"({col},{row})");
                DbgCaptureCells.Append('|');
            }
        }

        /// <summary>
        /// Logical 60 Hz keyboard scans since power-on.
        /// </summary>
        /// <remarks>
        /// The honest unit for "how long is a key held". Counting a hold in INSTRUCTIONS was wrong
        /// twice over: an instruction is not a fixed amount of machine time, and the number then
        /// quietly changed meaning on 10 September 2026 when the device scheduler moved from one
        /// tick per instruction to one per cycle - which made every synthesised key press about
        /// four times longer and clicks feel slow. A scan is what the KERNAL actually samples the
        /// matrix on, so a hold measured in scans means the same thing however the emulator is
        /// clocked.
        /// </remarks>
        public long ScanCount { get; private set; }

        /// <summary>
        /// DIAG: when non-null, each scheduled scan appends the pressed cells (used by paste-timing tests).
        /// </summary>
        public System.Text.StringBuilder? DbgCaptureCells;

        // ── Private methods ────────────────────────────────────────────────
        // Define the full key matrix with electrical coordinates, characters, labels, and physical
        // display coordinates / widths. Electrical (column = matrix bit, row = matrix row); display
        // (DisplayRow, DisplayColumn order within the row, DisplayWidth in tenths of a key-unit).
        private void PopulateMatrix()
        {
            // ── Display row 0 — function rail (F1-F8) ──
            K(0, 4, HostKey.F1, '\0', '\0', "F1", 0, 0, Wf);
            K(7, 2, HostKey.F2, '\0', '\0', "F2", 0, 1, Wf);
            K(0, 5, HostKey.F3, '\0', '\0', "F3", 0, 2, Wf);
            K(1, 7, HostKey.F4, '\0', '\0', "F4", 0, 3, Wf);
            K(0, 6, HostKey.F5, '\0', '\0', "F5", 0, 4, Wf);
            K(7, 7, HostKey.F6, '\0', '\0', "F6", 0, 5, Wf);
            K(0, 3, HostKey.F7, '\0', '\0', "F7", 0, 6, Wf);
            K(7, 5, HostKey.F8, '\0', '\0', "F8", 0, 7, Wf);

            // ── Display row 1 — number row ──
            K(6, 4, HostKey.Escape, '\0', '\0', "ESC", 1, 0, Wwide);
            K(7, 0, HostKey.D1, '1', '!', "1", 1, 1, W);
            K(7, 3, HostKey.D2, '2', '"', "2", 1, 2, W);
            K(1, 0, HostKey.D3, '3', '#', "3", 1, 3, W);
            K(1, 3, HostKey.D4, '4', '$', "4", 1, 4, W);
            K(2, 0, HostKey.D5, '5', '%', "5", 1, 5, W);
            K(2, 3, HostKey.D6, '6', '&', "6", 1, 6, W);
            K(3, 0, HostKey.D7, '7', '\'', "7", 1, 7, W);
            K(3, 3, HostKey.D8, '8', '(', "8", 1, 8, W);
            K(4, 0, HostKey.D9, '9', ')', "9", 1, 9, W);
            K(4, 3, HostKey.D0, '0', '^', "0", 1, 10, W);
            K(6, 6, HostKey.Add, '+', '\0', "+", 1, 11, W);
            K(5, 6, HostKey.OemMinus, '-', '\0', "-", 1, 12, W);
            K(7, 1, HostKey.Home, '\0', '\0', "CLR", 1, 13, Wwide);
            K(0, 0, HostKey.Back, '\0', '\0', "DEL", 1, 14, Wwide);

            // ── Display row 2 — QWERTY ──
            K(0, 2, HostKey.Tab, '\0', '\0', "TAB", 2, 0, Wtab);
            K(7, 6, HostKey.Q, 'q', 'Q', "q", 2, 1, W);
            K(1, 1, HostKey.W, 'w', 'W', "w", 2, 2, W);
            K(1, 6, HostKey.E, 'e', 'E', "e", 2, 3, W);
            K(2, 1, HostKey.R, 'r', 'R', "r", 2, 4, W);
            K(2, 6, HostKey.T, 't', 'T', "t", 2, 5, W);
            K(3, 1, HostKey.Y, 'y', 'Y', "y", 2, 6, W);
            K(3, 6, HostKey.U, 'u', 'U', "u", 2, 7, W);
            K(4, 1, HostKey.I, 'i', 'I', "i", 2, 8, W);
            K(4, 6, HostKey.O, 'o', 'O', "o", 2, 9, W);
            K(5, 1, HostKey.P, 'p', 'P', "p", 2, 10, W);
            K(0, 7, HostKey.Oem7, '@', '\0', "@", 2, 11, W);
            K(6, 1, HostKey.Oem5, '*', '\0', "*", 2, 12, W);
            K(0, 1, HostKey.Return, '\r', '\0', "RETURN", 2, 13, Wret); // CBM RETURN = $0D

            // ── Display row 3 — home row ──
            K(SpControl, SpecialRow, HostKey.LeftCtrl, '\0', '\0', "CTRL", 3, 0, Wtab);
            K(1, 2, HostKey.A, 'a', 'A', "a", 3, 1, W);
            K(1, 5, HostKey.S, 's', 'S', "s", 3, 2, W);
            K(2, 2, HostKey.D, 'd', 'D', "d", 3, 3, W);
            K(2, 5, HostKey.F, 'f', 'F', "f", 3, 4, W);
            K(3, 2, HostKey.G, 'g', 'G', "g", 3, 5, W);
            K(3, 5, HostKey.H, 'h', 'H', "h", 3, 6, W);
            K(4, 2, HostKey.J, 'j', 'J', "j", 3, 7, W);
            K(4, 5, HostKey.K, 'k', 'K', "k", 3, 8, W);
            K(5, 2, HostKey.L, 'l', 'L', "l", 3, 9, W);
            K(5, 5, HostKey.Oem4, ':', '[', ":", 3, 10, W);
            K(6, 2, HostKey.Oem6, ';', ']', ";", 3, 11, W);
            K(6, 5, HostKey.OemPlus, '=', '\0', "=", 3, 12, W);

            // ── Display row 4 — bottom letter row ──
            K(SpCbm, SpecialRow, HostKey.LeftAlt, '\0', '\0', "C=", 4, 0, Wf);
            K(SpShift, SpecialRow, HostKey.LeftShift, '\0', '\0', "SHIFT", 4, 1, Wsh);
            K(1, 4, HostKey.Z, 'z', 'Z', "z", 4, 2, W);
            K(2, 7, HostKey.X, 'x', 'X', "x", 4, 3, W);
            K(2, 4, HostKey.C, 'c', 'C', "c", 4, 4, W);
            K(3, 7, HostKey.V, 'v', 'V', "v", 4, 5, W);
            K(3, 4, HostKey.B, 'b', 'B', "b", 4, 6, W);
            K(4, 7, HostKey.N, 'n', 'N', "n", 4, 7, W);
            K(4, 4, HostKey.M, 'm', 'M', "m", 4, 8, W);
            K(5, 7, HostKey.OemComma, ',', '<', ",", 4, 9, W);
            K(5, 4, HostKey.OemPeriod, '.', '>', ".", 4, 10, W);
            K(6, 7, HostKey.Oem2, '/', '?', "/", 4, 11, W);
            // Right SHIFT — the same electrical cell as the left, distinct host key for layout.
            K(SpShift, SpecialRow, HostKey.RightShift, '\0', '\0', "SHIFT", 4, 12, Wsh);

            // ── Display row 5 — bottom row + cursor cluster ──
            K(SpCapsLock, SpecialRow, HostKey.CapsLock, '\0', '\0', "CAPS", 5, 0, Wcaps);
            K(SpStop, SpecialRow, HostKey.End, '\0', '\0', "STOP", 5, 1, Wwide); // STOP = SPECIAL col 0
            K(7, 4, HostKey.Space, ' ', '\0', "SPACE", 5, 2, Wspace);
            K(6, 0, HostKey.Left, '\0', '\0', "←", 5, 3, W);
            K(5, 0, HostKey.Down, '\0', '\0', "↓", 5, 4, W);
            K(5, 3, HostKey.Up, '\0', '\0', "↑", 5, 5, W);
            K(6, 3, HostKey.Right, '\0', '\0', "→", 5, 6, W);
        }

        // Compact key-add helper: electrical (column, row) + chars/label + display (row, column, width).
        private void K(int column, int row, HostKey host, char ansi, char shifted, string label,
            int displayRow, int displayColumn, byte displayWidth)
        {
            AddKey(new MatrixKey((byte)column, (byte)row, host, ansi, shifted, label,
                (byte)displayRow, (byte)displayColumn, displayWidth));
        }

        // Port B bit 0 (SL) rising edge → latch the 16-bit shift value from the live matrix.
        private void WriteSl(int sl)
        {
            if (_keyPoll == sl) return;
            _keyPoll = sl;
            if (sl == 0) return;
            DbgSlPulses++;

            // The SL rising edge loads a fresh 16-bit serial frame (columns byte, then modifier byte).

            // Read the row select LIVE from VIA0 port A. The cached OnPortAOutput value is unreliable
            // because the VIA only fires that event when ORA *changes* — and the KERNAL's full scan
            // writes PORTA=0, which matches the reset ORA, so no event fires and a cached value would
            // stay stale (the all-rows scan would then never select row 0). The output register always
            // reflects the current drive.
            byte keyRow = _via0.PortAOutputRegister;
            DbgLastKeyRow = keyRow;

            // NOTE: the paste-queue is NOT advanced here. KL_SCNKEY issues a VARIABLE number of SL
            // pulses per logical 60 Hz scan (one in the held-key track path; a full all-rows read plus
            // a per-row walk on a fresh press — and the walk length depends on which row the key sits
            // on), so counting SL pulses holds different rows for wildly different real durations and
            // garbles multi-character paste. The queue is instead advanced once per logical scan from
            // the scheduled Clock() at the KERNAL's 60 Hz scan rate.

            // Cold-start with no saved NVRAM: report CBM+SHIFT+STOP for the first few snapshots.
            if (_forceFormatCount > 0)
            {
                _forceFormatCount--;
                _keyShift = ForceFormatShiftValue;
                return;
            }

            // Low byte = SPECIAL (row 8, active low); high byte = AND of the selected rows (active low).
            _keyShift = 0xFF00 | PeekKeyboardRow(SpecialRow);
            for (int i = 0; i < 8; i++)
            {
                if ((keyRow & (1 << i)) == 0) // row i selected (active low)
                {
                    int rowRead = PeekKeyboardRow((byte)i);
                    _keyShift &= (rowRead << 8) | 0xFF;
                }
            }
            DbgLastKeyShift = _keyShift;
            DbgScanRow2 = PeekKeyboardRow(2);
            DbgScanKeyA = PeekKey(1, 2);
            if (keyRow == 0x00) DbgFullScanKeyShift = _keyShift; // the all-rows full-scan latch
            DbgScanLog?.Append($"PA{keyRow:X2}=col{(~(_keyShift >> 8)) & 0xFF:X2} ");
        }

        /// <summary>
        /// DIAG: when non-null, logs (PORTA row select, inverted column read) per SL pulse.
        /// </summary>
        public System.Text.StringBuilder? DbgScanLog;

        // Drive the next serial bit onto CB2 (inverted MSB) and shift the latch left. Called by the
        // VIA immediately before it samples CB2 on each PHI2 shift-in clock.
        private void ShiftOutNextBit()
        {
            // CB2 = !MSB → a pressed key (cleared bit) reads back as 1.
            _via0.SetCb2Input((_keyShift & 0x8000) == 0);
            _keyShift = (_keyShift << 1) & 0xFFFF;
            DbgShiftBits++;
        }
    }
}
