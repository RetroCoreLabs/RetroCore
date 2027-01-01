//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/apple/macadb.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Apple.ADB
{
    /// <summary>
    /// Delegate for ADB data line changes (active low, open-collector).
    /// </summary>
    /// <param name="asserted">True when line is asserted (pulled to +5V / idle).</param>
    public delegate void ADBDataLineChanged(bool asserted);

    /// <summary>
    /// Delegate for ADB IRQ line changes.
    /// </summary>
    /// <param name="asserted">True when IRQ is asserted.</param>
    public delegate void ADBIrqLineChanged(bool asserted);

    /// <summary>
    /// ADB bus protocol state machine with HLE keyboard and mouse.
    /// Faithfully ported from the reference Macintosh ADB device model.
    /// </summary>
    // Cli chip-browser decoration (retrocore-chip-cli-decoration skill): [Chip] identity only.
    // NO [ChipRegisterMap] — ADB has no bus-accessible registers; it is a bit-serial peripheral bus
    // driven from the host VIA (newaction PB4-5 + the CB1/CB2 shift register), so commands/data flow
    // as a serial protocol, not memory-mapped registers. The registers of the keyboard and the mouse, which
    // the Talk command reads, are shown as indirect registers.
    [Chip(0,
        Name = "Apple Desktop Bus",
        Description = "ADB bus protocol state machine with HLE keyboard and mouse — Mac II / IIci / IIsi peripheral bus.",
        Manufacturer = "Apple",
        Year = 1986)]
    [ChipIndirectRegisterMap(typeof(AdbDeviceRegister), RegisterWidthBytes = 2)]
    public class ADBBus : ChipBase, IIndirectRegisterFile
    {
        #region Fields

        // ── Timing constants (2 MHz timebase) ──
        ulong _lastAdbTime;

        // ── Key matrix for transition detection ──
        readonly ushort[] _keyMatrix = new ushort[9];

        // ── ADB HLE state ──
        bool _waitingCmd;
        int _dataSize;
        int _command;
        int _direction;
        byte _listenReg;
        byte _listenAddr;
        int _srqSwitch;
        int _streamPtr;
        int _lineState;
        readonly byte[] _buffer = new byte[16];
        readonly byte[] _lastKbd = new byte[2];
        readonly byte[] _lastMouse = new byte[2];
        byte _keyboardHandler;
        byte _mouseHandler;
        bool _srqFlag;
        int _lineIn;

        // ── Keyboard ring buffer ──
        readonly byte[] _keyBuf = new byte[KeyBufSize];
        byte _keyBufStart;
        byte _keyBufEnd;

        // ── ADB mouse state ──
        byte _mouseAddr;
        int _lastMouseX;
        int _lastMouseY;
        int _lastButton;

        // ── ADB keyboard state ──
        byte _keybAddr;
        readonly int[] _currentKeys = new int[2];
        int _modifiers;

        // ── Timer state ──
        bool _timerPending;
        int _timerTicks;
        int _timerAccumulator;

        // ── Mouse delta accumulators ──
        int _mouseAccumX;
        int _mouseAccumY;

        // ── DIAG: LLE-path funnel counters (debug-only; surfaced by the mouse-bringup test). ──
        // Tell us exactly WHERE the firmware↔bus↔device chain breaks during a live mouse poll:
        // real line transitions seen → attention framed → command fully decoded → mouse TALK
        // returned data → response bits clocked back. Zero scaffolding cost on the real boot path
        // (just increments); removed once the LLE mouse path is locked by a regression test.
        /// <summary>
        /// DIAG: count of <see cref="LineChangeW"/> calls that were a real edge (after de-dup).
        /// </summary>
        public long DbgLineChanges;

        /// <summary>
        /// DIAG: count of Idle→Attention framings (the host issued an ADB attention pulse).
        /// </summary>
        public long DbgAttentions;

        /// <summary>
        /// DIAG: count of commands fully decoded to <c>TStop</c> (i.e. <c>AdbTalk</c> dispatched).
        /// </summary>
        public long DbgCommands;

        /// <summary>
        /// DIAG: last fully-decoded command byte (<c>addr&lt;&lt;4 | cmd&lt;&lt;2 | reg</c>).
        /// </summary>
        public int DbgLastCommand;

        /// <summary>
        /// DIAG: count of mouse TALK reg0 commands that returned a 2-byte movement packet.
        /// </summary>
        public long DbgMouseTalks;

        /// <summary>
        /// DIAG: count of response bits clocked out by <c>TimerTick</c> (device → host).
        /// </summary>
        public long DbgResponseBits;

        /// <summary>
        /// DIAG: optional capture of the raw <c>(state, dtime)</c> edge stream seen by
        /// <see cref="LineChangeW"/>, used to measure the firmware's actual RA2 pulse widths (in the
        /// caller's timebase units) so the attention/bit/SRQ thresholds can be calibrated to the
        /// firmware rather than guessed. Non-null = capture armed; fills then stops.
        /// </summary>
        public int[]? DbgEdgeState;

        /// <summary>
        /// DIAG: companion dtime buffer for <see cref="DbgEdgeState"/> (same index).
        /// </summary>
        public int[]? DbgEdgeDtime;

        /// <summary>
        /// DIAG: number of edges captured so far into <see cref="DbgEdgeState"/> / <see cref="DbgEdgeDtime"/>.
        /// </summary>
        public int DbgEdgeCount;

        /// <summary>
        /// DIAG: optional companion to <see cref="DbgEdgeState"/> — the <c>_lineState</c> AFTER processing each
        /// captured edge (lets a test see exactly where the command framing advances or stalls). Same index.
        /// </summary>
        public int[]? DbgEdgeLineState;

        /// <summary>
        /// DIAG: optional companion — the partial <c>_command</c> value after each captured edge. Same index.
        /// </summary>
        public int[]? DbgEdgeCommand;

        // ── Calibration thresholds (dtime, in the caller's timebase units) ──────────────────────────────
        // These were inline 2 MHz-derived constants. They are now instance fields so a host whose timebase
        // differs (the Mac IIci LLE modem feeds dtime in PIC-instruction-step units, NOT 2 MHz
        // ticks) can calibrate them to the firmware's ACTUAL bit-bang widths. Defaults reproduce the original
        // constants exactly, so every existing caller is unchanged.
        /// <summary>RECEIVE: line-low ≥ this (on a rising edge in Idle) = bus reset.</summary>
        public int CalResetTicks = 4500;
        /// <summary>RECEIVE: line-low ≥ this (on a rising edge in Idle) = attention (start of a command).</summary>
        public int CalAttentionTicks = 1200;
        /// <summary>RECEIVE: line-high ≥ this after attention = Tsync (begin the 8 command bits).</summary>
        public int CalTsyncTicks = 90;
        /// <summary>RECEIVE: line-high ≥ this at a bit's falling edge decodes that bit as "1" (else "0").</summary>
        public int CalBitTicks = 90;
        /// <summary>
        /// RECEIVE: when true, decode each command bit from the LOW duration on the RISING edge (short low =
        /// "1", long low = "0") instead of the HIGH duration on the falling edge. The Mac IIci ADB firmware
        /// (342S0440-B function_022) encodes the bit purely in the low; its high is a near-constant inter-bit
        /// gap, so the default high-based decode mis-reads bits whose cell happens to have a short high.
        /// </summary>
        public bool CalBitDecodeOnLowEdge;
        /// <summary>RECEIVE (low-edge mode): line-low &lt; this decodes the bit as "1" (short low), else "0".</summary>
        public int CalBitLowTicks = 16;
        /// <summary>RECEIVE: line-low ≥ this in WaitT1T = the T1t gap before a LISTEN data byte.</summary>
        public int CalT1tTicks = 300;
        /// <summary>SEND: short half-cell width used to clock a "1" data bit / Tlt out to the device-reading firmware.</summary>
        public int CalShortTicks = 85;
        /// <summary>SEND: long half-cell width used to clock a "0" data bit out.</summary>
        public int CalLongTicks = 157;
        /// <summary>SEND: SRQ low-pulse width.</summary>
        public int CalSrqTicks = 300;
        /// <summary>
        /// SEND: the stop-to-start time (Tlt) — how long after the host command's stop bit the device waits
        /// before it drives its response start bit low. The device-reading firmware (342S0440-B function_065/
        /// 067) only polls RA3 for a bounded number of instructions after the command, so this delay MUST land
        /// inside that window or the firmware times out and reports "no data" (forwarding 0xFF to the host —
        /// the mouse/keyboard then never reach the System). Defaults to the original hard-coded 2 MHz-era
        /// constant so every existing caller is unchanged; the Mac IIci LLE path recalibrates it to the
        /// firmware's real bit-bang rate alongside the other SEND values.
        /// </summary>
        public int CalTltTicks = 324 / 4;

        #endregion Fields

        #region Constants

        const int KeyBufSize = 32;

        /// <summary>Timebase in Hz for ADB timing (2 MHz — doubled from real 1 MHz to match the reference).</summary>
        const int AdbTimebase = 2_000_000;

        // ADB commands
        const byte AdbCmdReset = 0;
        const byte AdbCmdFlush = 1;

        #endregion Constants

        #region Events

        /// <summary>Raised when the ADB data line state changes.</summary>
        public event ADBDataLineChanged? OnDataLineChanged;

        /// <summary>Raised when the ADB IRQ line state changes.</summary>
        public event ADBIrqLineChanged? OnIrqLineChanged;

        #endregion Events

        #region Constructor

        /// <summary>
        /// Create a new ADB bus with HLE keyboard and mouse.
        /// </summary>
        public ADBBus(string name = "ADBBus")
        {
            Name = name;
            Reset();
        }

        #endregion Constructor

        #region Properties

        /// <summary>Current keyboard device address on the bus.</summary>
        public byte KeyboardAddress => _keybAddr;

        /// <summary>Current mouse device address on the bus.</summary>
        public byte MouseAddress => _mouseAddr;

        #endregion Properties

        #region Public Methods

        /// <summary>
        /// Calibrate the line-level decoder to the bit widths the real 342S0440-B firmware
        /// bit-bangs, measured in the PIC-instruction steps the firmware model feeds
        /// <see cref="LineChangeW"/>.
        /// </summary>
        /// <remarks>
        /// The defaults were derived from a 2 MHz tick and never frame the firmware's commands.
        /// Measured on the firmware: an attention low of about 247 steps, a sync high of only
        /// about 22, a short bit low of about 11 and a long one of about 20, with the bit value
        /// carried in the LOW half of the cell. The stop-to-start gap sits in the firmware's read
        /// window at 50 steps (20 to 70 all track; the old 81 landed just past it). Call this once
        /// after the firmware transceiver is attached to the bus.
        /// </remarks>
        public void ApplyPicFirmwareCalibration()
        {
            CalResetTicks = 4000;        // a real bus reset is far longer than the attention
            CalAttentionTicks = 200;     // attention low (about 247) is at least 200; a command bit low (at most 22) is under
            CalTsyncTicks = 5;           // the sync high is only about 22, so a high Tsync would miss it
            CalBitDecodeOnLowEdge = true; // the firmware encodes the bit in the low, not the high
            CalBitLowTicks = 16;         // short low (about 11) under 16 reads "1"; long low (about 20) reads "0"
            CalT1tTicks = 120;           // LISTEN gap (unused by the Talk-only scan)
            CalShortTicks = 11;          // "1" half-cell, the firmware's short bit width
            CalLongTicks = 22;           // "0" half-cell, the firmware's long bit width
            CalSrqTicks = 247;           // SRQ low pulse, the sync-high width
            CalTltTicks = 50;            // stop-to-start gap inside the firmware's read window
        }

        /// <summary>
        /// Reset the ADB bus and all devices to power-on defaults.
        /// </summary>
        public sealed override void Reset()
        {
            _srqSwitch = 0;
            OnIrqLineChanged?.Invoke(false);
            _command = 0;
            _waitingCmd = false;
            _srqFlag = false;
            _direction = 0;
            _dataSize = 0;
            _lineState = LineState.Idle;
            _lineIn = 0;

            // Mouse defaults
            _mouseAddr = 3;
            _mouseHandler = 0x23;
            _lastMouseX = 0;
            _lastMouseY = 0;
            _lastButton = 0;

            // Keyboard defaults
            _keybAddr = 2;
            _keyboardHandler = 0x22;
            _currentKeys[0] = 0xFF;
            _currentKeys[1] = 0xFF;
            _modifiers = 0xFF;

            for (int i = 0; i < 9; i++)
            {
                _keyMatrix[i] = 0;
            }

            _keyBufStart = 0;
            _keyBufEnd = 0;

            _lastAdbTime = 0;

            _lastKbd[0] = 0;
            _lastKbd[1] = 0;
            _lastMouse[0] = 0;
            _lastMouse[1] = 0;

            Array.Clear(_buffer, 0, _buffer.Length);
            Array.Clear(_keyBuf, 0, _keyBuf.Length);

            _timerPending = false;
            _timerTicks = 0;
            _timerAccumulator = 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister16"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The two bytes the next Talk command would get, the first one in the high byte. No key and no movement is
        /// taken.
        /// </remarks>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            switch ((AdbDeviceRegister)registerIndex)
            {
                case AdbDeviceRegister.KeyboardKeys:
                {
                    // As in HandleKeyboardTalk: the first waiting key goes in the second byte.
                    if (_keyBufStart == _keyBufEnd) return 0xFFFF;
                    int next = (_keyBufStart + 1) % KeyBufSize;
                    byte second = next != _keyBufEnd ? _keyBuf[next] : (byte)0xFF;
                    return (ushort)((second << 8) | _keyBuf[_keyBufStart]);
                }
                case AdbDeviceRegister.KeyboardModifiers: return (ushort)(((byte)_modifiers << 8) | 0xFF);
                case AdbDeviceRegister.KeyboardIdentity: return (ushort)((_keyboardHandler << 8) | 0x01);
                case AdbDeviceRegister.MouseMovement:
                {
                    // As in HandleMouseTalk: a Talk that ends a service request gives no movement.
                    int x = 0;
                    int y = 0;
                    if (_srqSwitch == 0) LookAtMouse(out x, out y);
                    return MouseWord((byte)x, (byte)y);
                }
                case AdbDeviceRegister.MouseIdentity: return (ushort)((_mouseHandler << 8) | 0x01);
                default: return 0;
            }
        }

        /// <summary>
        /// Enqueue an ADB key event into the keyboard ring buffer.
        /// </summary>
        /// <param name="adbKeyCode">ADB key code (bit 7 set = key up).</param>
        public void EnqueueKey(byte adbKeyCode)
        {
            // The key itself is down or up whether or not its code still fits in the buffer,
            // so register 2 follows it first.
            TrackModifierKey(adbKeyCode);

            byte nextEnd = (byte)((_keyBufEnd + 1) % KeyBufSize);
            if (nextEnd == _keyBufStart)
            {
                return; // buffer full, drop
            }

            _keyBuf[_keyBufEnd] = adbKeyCode;
            _keyBufEnd = nextEnd;
        }

        /// <summary>
        /// Keeps the upper byte of keyboard register 2 in step with the modifier keys.
        /// </summary>
        /// <remarks>
        /// Guide to the Macintosh Family Hardware, second edition, chapter 8. Table 8-8, register 2 of
        /// the Apple Standard Keyboard: bit 14 Delete, 13 Caps Lock, 12 Reset, 11 Control, 10 Shift,
        /// 9 Option, 8 Command, and "a 0 indicates that a key is down". Figure 8-9 gives the code each
        /// key sends: Delete $33, Control $36, Command $37, Shift $38 (both Shift keys), Caps Lock $39,
        /// Option $3A, and $7F for the Reset key (it sends $7F twice). A key going up sends the same
        /// code with bit 7 set.
        /// Not in those pages: what the reserved bit 15 reads. It stays 1 here, as at reset.
        /// </remarks>
        /// <param name="adbKeyCode">The code the key sends (bit 7 set = key up).</param>
        void TrackModifierKey(byte adbKeyCode)
        {
            int bit;
            switch (adbKeyCode & 0x7F)
            {
                case 0x33: bit = 0x40; break; // Delete, bit 14
                case 0x39: bit = 0x20; break; // Caps Lock, bit 13
                case 0x7F: bit = 0x10; break; // Reset, bit 12
                case 0x36: bit = 0x08; break; // Control, bit 11
                case 0x38: bit = 0x04; break; // Shift, bit 10
                case 0x3A: bit = 0x02; break; // Option, bit 9
                case 0x37: bit = 0x01; break; // Command, bit 8
                default: return;
            }

            if ((adbKeyCode & 0x80) != 0)
            {
                _modifiers |= bit;   // up: 1
            }
            else
            {
                _modifiers &= ~bit;  // down: 0
            }
        }

        /// <summary>
        /// Set mouse position and button state.  The bus accumulates delta from last read.
        /// </summary>
        /// <param name="absoluteX">Absolute X position (wraps at 0xFF boundary).</param>
        /// <param name="absoluteY">Absolute Y position (wraps at 0xFF boundary).</param>
        /// <param name="button1">True if button 1 (left) is pressed.</param>
        /// <param name="button2">True if button 2 (right) is pressed.</param>
        public void SetMouseState(int absoluteX, int absoluteY, bool button1, bool button2)
        {
            _lastMouseX = absoluteX & 0xFF;
            _lastMouseY = absoluteY & 0xFF;
            _lastButton = (button1 ? 1 : 0) | (button2 ? 2 : 0);
        }

        /// <summary>
        /// Feed accumulated mouse delta directly (for external delta input).
        /// </summary>
        /// <param name="deltaX">X movement since last read (-127..+127).</param>
        /// <param name="deltaY">Y movement since last read (-127..+127).</param>
        /// <param name="button1">True if button 1 (left) is pressed.</param>
        /// <param name="button2">True if button 2 (right) is pressed.</param>
        public void SetMouseDelta(int deltaX, int deltaY, bool button1, bool button2)
        {
            _mouseAccumX += deltaX;
            _mouseAccumY += deltaY;
            _lastButton = (button1 ? 1 : 0) | (button2 ? 2 : 0);
        }

        /// <summary>
        /// Called by the modem when the ADB data line changes state.
        /// This is the main entry point for the receive state machine.
        /// </summary>
        /// <param name="state">New line state (1 = idle/high, 0 = asserted/low).</param>
        /// <param name="currentTicks">Current system time in ADB timebase ticks (2 MHz).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void LineChangeW(int state, ulong currentTicks)
        {
            if (state == _lineIn)
            {
                return;
            }

            _lineIn = state;
            DbgLineChanges++;

            // Echo back — the ADB line is open-collector, so we reflect what we see
            WriteDataLine(_lineIn != 0);

            int dtime = (int)(currentTicks - _lastAdbTime);
            _lastAdbTime = currentTicks;

            // DIAG: record the raw edge so the firmware's true pulse widths can be measured. Remember the
            // slot so the post-switch _lineState / _command can be filled into the same index below.
            int edgeIdx = -1;
            if (DbgEdgeState != null && DbgEdgeDtime != null && DbgEdgeCount < DbgEdgeState.Length)
            {
                edgeIdx = DbgEdgeCount;
                DbgEdgeState[edgeIdx] = state;
                DbgEdgeDtime[edgeIdx] = dtime;
                DbgEdgeCount++;
            }

            // Handle direction mode: if we are in LISTEN and at TSTOP, decide whether to continue receiving
            if ((_direction != 0) && (_lineState == LineState.TStop))
            {
                if ((_streamPtr & 1) != 0) // odd byte, can't end here
                {
                    _lineState = LineState.Bit0;
                }
                else
                {
                    if (dtime < CalTsyncTicks)
                    {
                        _lineState = LineState.Bit0;
                    }
                }
            }

            switch (_lineState)
            {
                case LineState.Idle:
                    if ((state != 0) && (dtime >= CalResetTicks)) // reset
                    {
                        // ADB bus reset — ignored in HLE
                    }
                    else if ((state != 0) && (dtime >= CalAttentionTicks)) // attention
                    {
                        _waitingCmd = true;
                        _direction = 0;
                        DbgAttentions++;
                        _lineState++;
                    }
                    break;

                case LineState.Attention:
                    if ((state == 0) && (dtime >= CalTsyncTicks)) // Tsync
                    {
                        _command = 0;
                        _lineState++;
                    }
                    break;

                case LineState.Bit0:
                case LineState.Bit1:
                case LineState.Bit2:
                case LineState.Bit3:
                case LineState.Bit4:
                case LineState.Bit5:
                case LineState.Bit6:
                case LineState.Bit7:
                    if (CalBitDecodeOnLowEdge)
                    {
                        // Low-edge decode: sample the bit on the RISING edge that ends this bit's LOW.
                        // dtime is the low duration; a SHORT low is a "1", a long low is a "0".
                        if (state != 0)
                        {
                            if (dtime < CalBitLowTicks) // short low → "1"
                            {
                                _command |= 1;
                            }

                            if (_lineState != LineState.Bit7)
                            {
                                _command <<= 1;
                            }
                            else
                            {
                                if (_direction != 0)
                                {
                                    _buffer[_streamPtr++] = (byte)_command;
                                    _command = 0;
                                }
                            }

                            _lineState++;
                        }
                    }
                    else if (state == 0)
                    {
                        if (dtime >= CalBitTicks) // "1" bit
                        {
                            _command |= 1;
                        }

                        if (_lineState != LineState.Bit7)
                        {
                            _command <<= 1;
                        }
                        else
                        {
                            if (_direction != 0)
                            {
                                _buffer[_streamPtr++] = (byte)_command;
                                _command = 0;
                            }
                        }

                        _lineState++;
                    }
                    break;

                case LineState.TStop:
                    if (state != 0)
                    {
                        if (_direction != 0)
                        {
                            _command = _buffer[0];
                        }

                        _srqFlag = false;
                        DbgCommands++;
                        DbgLastCommand = _command & 0xFF;
                        AdbTalk();

                        if (_srqFlag)
                        {
                            WriteDataLine(false);
                            _lineState = LineState.SrqNoData;
                            SetTimer(CalSrqTicks);
                        }
                        else
                        {
                            WriteDataLine(true);

                            if (_dataSize > 0)
                            {
                                _lineState = LineState.TStopStart;
                                SetTimer(CalTltTicks); // stop-to-start (Tlt) — must land inside the firmware's RA3 poll window
                                _streamPtr = 0;
                            }
                            else if (_direction != 0) // LISTENed to a valid device
                            {
                                _lineState = LineState.WaitT1T;
                            }
                            else // no valid device, time out
                            {
                                if (_srqFlag)
                                {
                                    _lineState = LineState.SrqNoData;
                                    SetTimer(CalSrqTicks);
                                }
                                else
                                {
                                    _lineState = LineState.Idle;
                                }
                            }
                        }
                    }
                    break;

                case LineState.WaitT1T:
                    if ((state == 0) && (dtime >= CalT1tTicks)) // T1t
                    {
                        _lineState++;
                    }
                    break;

                case LineState.RcvStartBit:
                    if ((state == 0) && (dtime >= CalTsyncTicks)) // start
                    {
                        _lineState = LineState.Bit0;
                        _command = 0;
                    }
                    break;
            }

            // DIAG: record the framing result for this edge (same slot as the raw capture above).
            if (edgeIdx >= 0)
            {
                if (DbgEdgeLineState != null && edgeIdx < DbgEdgeLineState.Length) DbgEdgeLineState[edgeIdx] = _lineState;
                if (DbgEdgeCommand != null && edgeIdx < DbgEdgeCommand.Length) DbgEdgeCommand[edgeIdx] = _command & 0xFF;
            }
        }

        /// <summary>
        /// Advance the ADB bus timer by the given number of system ticks.
        /// Call this from the machine's main clock loop.
        /// </summary>
        /// <param name="elapsedTicks">Number of ADB timebase ticks elapsed since last call.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Clock(int elapsedTicks)
        {
            if (!_timerPending)
            {
                return;
            }

            _timerAccumulator += elapsedTicks;
            if (_timerAccumulator < _timerTicks)
            {
                return;
            }

            _timerPending = false;
            _timerAccumulator = 0;
            TimerTick();
        }

        /// <summary>
        /// Synchronous TALK query — issue a TALK command to the device at
        /// <paramref name="deviceAddress"/> for register <paramref name="register"/>,
        /// return the response bytes (if any) in <paramref name="response"/>.
        /// </summary>
        /// <remarks>
        /// <para>Used by the host-side ADB controllers (<see cref="AppleADBModem"/> /
        /// <see cref="ADBModem"/>) to fetch the next response without going
        /// through the bit-level ADB protocol. Returns 0 bytes when the
        /// addressed device has nothing to report (the controller can then
        /// signal "no data" to the host, e.g. by not asserting IRQ).</para>
        ///
        /// <para>Address conventions on the Mac IIci:
        /// <list type="bullet">
        ///   <item><description><c>2</c> — Apple Standard Keyboard (handler 0x22)</description></item>
        ///   <item><description><c>3</c> — Apple Standard Mouse (handler 0x23)</description></item>
        ///   <item><description>Other addresses — no device by default</description></item>
        /// </list></para>
        ///
        /// <para>Register conventions per Apple ADB spec:
        /// <list type="bullet">
        ///   <item><description>reg 0 — current device data (key event, mouse delta)</description></item>
        ///   <item><description>reg 1 — application-specific</description></item>
        ///   <item><description>reg 2 — application-specific</description></item>
        ///   <item><description>reg 3 — device handler ID + address (always available)</description></item>
        /// </list></para>
        /// </remarks>
        /// <param name="deviceAddress">ADB device address (0-15).</param>
        /// <param name="register">Register index (0-3).</param>
        /// <param name="response">Output buffer (at least 8 bytes recommended).</param>
        /// <returns>Number of bytes the device returned (0 = no response).</returns>
        public int QueryTalk(int deviceAddress, int register, byte[] response)
        {
            if (response == null) return 0;
            _dataSize = 0;

            if (deviceAddress == _keybAddr)
            {
                HandleKeyboardTalk(register);
            }
            else if (deviceAddress == _mouseAddr)
            {
                HandleMouseTalk(register);
            }
            else
            {
                return 0;
            }

            int count = _dataSize;
            if (count > response.Length) count = response.Length;
            for (int i = 0; i < count; i++)
            {
                response[i] = _buffer[i];
            }
            return count;
        }

        /// <summary>
        /// Synchronous LISTEN — accept payload bytes intended for the device
        /// at <paramref name="deviceAddress"/> register <paramref name="register"/>.
        /// </summary>
        /// <remarks>
        /// <para>For a real ADB device the payload would change device state
        /// (e.g. LISTEN reg 3 reassigns the device address or handler ID).
        /// This minimal implementation accepts the bytes and tracks the
        /// well-known cases: reassigning the keyboard or mouse address via
        /// reg 3.</para>
        /// </remarks>
        /// <param name="deviceAddress">ADB device address (0-15).</param>
        /// <param name="register">Register index (0-3).</param>
        /// <param name="payload">Payload bytes from the host.</param>
        /// <param name="count">Number of bytes in <paramref name="payload"/>.</param>
        public void Listen(int deviceAddress, int register, byte[] payload, int count)
        {
            if (payload == null || count <= 0) return;

            // LISTEN reg 3 is the address-assignment command.  The high
            // nibble of byte[0] is the new address; byte[1] is the new
            // handler ID (or 0xFE = self-test / 0xFF = change-or-keep).
            if (register == 3 && count >= 2)
            {
                byte newAddr = (byte)(payload[0] & 0x0F);
                byte newHandler = payload[1];
                if (deviceAddress == _keybAddr)
                {
                    _keybAddr = newAddr;
                    if (newHandler != 0xFE && newHandler != 0xFF)
                        _keyboardHandler = newHandler;
                }
                else if (deviceAddress == _mouseAddr)
                {
                    _mouseAddr = newAddr;
                    if (newHandler != 0xFE && newHandler != 0xFF)
                        _mouseHandler = newHandler;
                }
            }
            // Other LISTEN registers (0-2) are application-specific; we
            // intentionally do not act on them in this minimal HLE.
        }

        #endregion Public Methods

        #region Private Methods — Mouse Accumulation

        /// <summary>Largest movement one ADB mouse packet can carry, per axis.</summary>
        /// <remarks>
        /// The register-0 packet gives each axis SEVEN bits, two's complement: -64 to +63. The
        /// sign lives in bit 6, not bit 7 — bit 7 is the button.
        /// </remarks>
        private const int MaxAdbMouseDelta = 63;

        /// <summary>
        /// Takes up to one packet's worth of accumulated movement, leaving the rest for the next.
        /// </summary>
        /// <param name="mouseX">Horizontal movement, as a 7-bit two's-complement value.</param>
        /// <param name="mouseY">Vertical movement, as a 7-bit two's-complement value.</param>
        /// <remarks>
        /// <para><b>Why this clamps, and why it carries the remainder</b></para>
        /// This used to hand the whole accumulator to <c>(byte)</c> and let the packing mask it
        /// with 0x7F. Anything past +63 therefore came out with bit 6 set, which the guest reads
        /// as NEGATIVE: drag far enough or fast enough and the cursor jumps the other way. That is
        /// the long-standing "juggly mouse — goes up when I drag down".
        ///
        /// <para>MAME does not need a clamp because it works the other way round: macadb.cpp
        /// (adb_accummouse) reads ABSOLUTE 8-bit counters and diffs them against the previous
        /// poll, so its delta is bounded by how far the mouse moved between two polls. This
        /// emulator is fed relative deltas by the host and accumulates them, so nothing bounds
        /// the total and the clamp has to be explicit.</para>
        ///
        /// <para>The remainder is KEPT rather than dropped. Discarding it would lose real
        /// distance on every fast movement, so the pointer would lag behind the hand and never
        /// catch up; carrying it means a fast flick is simply delivered over the next few polls,
        /// which is what the hardware does anyway at 100 reports a second.</para>
        /// </remarks>
        /// <remarks>
        /// INTERNAL rather than private so the delta-sign tests can exercise the real arithmetic.
        /// The alternative was a test-only hook in production code, which is worse.
        /// </remarks>
        internal void AccumMouse(out byte mouseX, out byte mouseY)
        {
            LookAtMouse(out int takeX, out int takeY);

            mouseX = (byte)takeX;
            mouseY = (byte)takeY;

            _mouseAccumX -= takeX;
            _mouseAccumY -= takeY;
        }

        // The movement the next Talk to the mouse takes, without taking it.
        private void LookAtMouse(out int takeX, out int takeY)
        {
            takeX = _mouseAccumX;
            if (takeX > MaxAdbMouseDelta) takeX = MaxAdbMouseDelta;
            else if (takeX < -MaxAdbMouseDelta) takeX = -MaxAdbMouseDelta;

            takeY = _mouseAccumY;
            if (takeY > MaxAdbMouseDelta) takeY = MaxAdbMouseDelta;
            else if (takeY < -MaxAdbMouseDelta) takeY = -MaxAdbMouseDelta;
        }

        #endregion Private Methods — Mouse Accumulation

        #region Private Methods — ADB Protocol

        /// <summary>
        /// Process an ADB TALK or LISTEN command, filling the response buffer.
        /// Ported from the reference Macintosh ADB device adb_talk().
        /// </summary>
        private void AdbTalk()
        {
            int addr = _command >> 4;
            int reg = _command & 3;

            if (_waitingCmd)
            {
                int cmdType = (_command >> 2) & 3;
                switch (cmdType)
                {
                    case 0: // reset
                    case 1: // flush
                        if (reg == AdbCmdReset || reg == AdbCmdFlush)
                        {
                            _direction = 0;
                        }
                        break;

                    case 2: // listen
                        _dataSize = 0;
                        if ((addr == _keybAddr) || (addr == _mouseAddr))
                        {
                            _direction = 1; // input from Mac
                            _command = 0;
                            _listenReg = (byte)reg;
                            _listenAddr = (byte)addr;
                            _streamPtr = 0;
                            Array.Clear(_buffer, 0, _buffer.Length);
                        }
                        else
                        {
                            _direction = 0;
                        }
                        break;

                    case 3: // talk
                        _direction = 0; // output to Mac
                        if (addr == _mouseAddr)
                        {
                            HandleMouseTalk(reg);
                        }
                        else if (addr == _keybAddr)
                        {
                            HandleKeyboardTalk(reg);
                        }
                        else
                        {
                            // Unconnected device — no data, but check SRQ
                            _buffer[0] = 0;
                            _buffer[1] = 0;
                            _dataSize = 0;

                            if (HasPendingMouseData() && (_mouseHandler & 0x20) != 0)
                            {
                                _srqFlag = true;
                            }
                        }
                        break;
                }

                _waitingCmd = false;
            }
            else
            {
                // Got LISTEN data — process it
                _direction = 0;

                if (_listenAddr == _mouseAddr)
                {
                    if (_listenReg == 3)
                    {
                        switch (_buffer[1])
                        {
                            case 0x00: // unconditional set handler & address
                                _mouseHandler = (byte)(_command & 0x7F);
                                _mouseAddr = (byte)(_command & 0x0F);
                                break;

                            case 0xFE: // unconditional address change
                                _mouseAddr = (byte)(_command & 0x0F);
                                _mouseHandler = (byte)((_mouseHandler & 0xF0) | _mouseAddr);
                                break;
                        }
                    }
                }
                else if (_listenAddr == _keybAddr)
                {
                    if (_listenReg == 3)
                    {
                        switch (_buffer[1])
                        {
                            case 0x00: // unconditional set handler & address
                                _keyboardHandler = (byte)(_command & 0x7F);
                                _keybAddr = (byte)(_command & 0x0F);
                                break;

                            case 0xFE: // unconditional address change
                                _keybAddr = (byte)(_command & 0x0F);
                                _keyboardHandler = (byte)((_keyboardHandler & 0xF0) | _keybAddr);
                                break;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Handle TALK command to the mouse device.
        /// </summary>
        private void HandleMouseTalk(int reg)
        {
            switch (reg)
            {
                case 0: // read mouse
                    byte mouseX, mouseY;
                    if (_srqSwitch != 0)
                    {
                        _srqSwitch = 0;
                        mouseX = 0;
                        mouseY = 0;
                    }
                    else
                    {
                        AccumMouse(out mouseX, out mouseY);
                    }

                    ushort word = MouseWord(mouseX, mouseY);
                    _buffer[0] = (byte)(word >> 8);
                    _buffer[1] = (byte)word;

                    if ((_buffer[0] != _lastMouse[0]) || (_buffer[1] != _lastMouse[1]))
                    {
                        _dataSize = 2;
                        DbgMouseTalks++;
                        _lastMouse[0] = _buffer[0];
                        _lastMouse[1] = _buffer[1];
                    }
                    else
                    {
                        _dataSize = 0;

                        // Check if keyboard wants SRQ
                        if (HasPendingKeyData() && (_keyboardHandler & 0x20) != 0)
                        {
                            _srqFlag = true;
                        }
                    }
                    break;

                case 3: // get ID/handler
                    _buffer[0] = _mouseHandler;
                    _buffer[1] = 0x01; // handler 1
                    _dataSize = 2;
                    break;

                default:
                    _dataSize = 0;
                    break;
            }
        }

        // Register 0 of the mouse: bit 7 of each byte = ~button (inverted), bits 6-0 = delta.
        private ushort MouseWord(byte mouseX, byte mouseY)
        {
            int first = ((~_lastButton & 1) << 7) | (mouseY & 0x7F);
            int second = (((~_lastButton >> 1) & 1) << 7) | (mouseX & 0x7F);
            return (ushort)((first << 8) | second);
        }

        /// <summary>
        /// Handle TALK command to the keyboard device.
        /// </summary>
        private void HandleKeyboardTalk(int reg)
        {
            switch (reg)
            {
                case 0: // read keyboard
                    if (_srqSwitch != 0)
                    {
                        _srqSwitch = 0;
                    }

                    if (_keyBufStart == _keyBufEnd)
                    {
                        _buffer[0] = 0xFF;
                        _buffer[1] = 0xFF;
                    }
                    else
                    {
                        _buffer[1] = _keyBuf[_keyBufStart];
                        _keyBufStart = (byte)((_keyBufStart + 1) % KeyBufSize);

                        if (_keyBufStart != _keyBufEnd)
                        {
                            _buffer[0] = _keyBuf[_keyBufStart];
                            _keyBufStart = (byte)((_keyBufStart + 1) % KeyBufSize);
                        }
                        else
                        {
                            _buffer[0] = 0xFF;
                        }
                    }

                    if ((_buffer[0] != _lastKbd[0]) || (_buffer[1] != _lastKbd[1]))
                    {
                        _dataSize = 2;
                        _lastKbd[0] = _buffer[0];
                        _lastKbd[1] = _buffer[1];
                    }
                    else
                    {
                        _dataSize = 0;

                        // Check if mouse wants SRQ
                        if (HasPendingMouseData() && (_mouseHandler & 0x20) != 0)
                        {
                            _srqFlag = true;
                        }
                    }
                    break;

                case 2: // read modifier keys
                    _buffer[0] = (byte)_modifiers;
                    _buffer[1] = 0xFF;
                    _dataSize = 2;
                    break;

                case 3: // get ID/handler
                    _buffer[0] = _keyboardHandler;
                    _buffer[1] = 0x01; // handler 1
                    _dataSize = 2;
                    break;

                default:
                    _dataSize = 0;
                    break;
            }
        }

        /// <summary>
        /// Check if there is pending keyboard data (keys in the ring buffer).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool HasPendingKeyData()
        {
            return _keyBufStart != _keyBufEnd;
        }

        /// <summary>
        /// Check if there is pending mouse data (movement or button change).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool HasPendingMouseData()
        {
            return (_mouseAccumX != 0) || (_mouseAccumY != 0) || (_lastButton != 0);
        }

        /// <summary>
        /// Timer tick — drives the bit-serial transmit state machine.
        /// Ported from the reference Macintosh ADB device timer_tick().
        /// </summary>
        private void TimerTick()
        {
            switch (_lineState)
            {
                case LineState.SrqNoData:
                    WriteDataLine(true);
                    _lineState = LineState.Idle;
                    break;

                case LineState.TStopStart:
                    WriteDataLine(true);
                    SetTimer(CalShortTicks);
                    _lineState++;
                    break;

                case LineState.TStopStartA:
                    WriteDataLine(false);
                    SetTimer(CalShortTicks);
                    _lineState++;
                    break;

                case LineState.StartBit:
                    WriteDataLine(true);
                    SetTimer(CalLongTicks);
                    _lineState++;
                    break;

                case LineState.SendBit0:
                case LineState.SendBit1:
                case LineState.SendBit2:
                case LineState.SendBit3:
                case LineState.SendBit4:
                case LineState.SendBit5:
                case LineState.SendBit6:
                case LineState.SendBit7:
                    DbgResponseBits++;
                    WriteDataLine(false);
                    if ((_buffer[_streamPtr] & 0x80) != 0)
                    {
                        SetTimer(CalShortTicks); // "1" bit
                    }
                    else
                    {
                        SetTimer(CalLongTicks); // "0" bit
                    }
                    _lineState++;
                    break;

                case LineState.SendBit0A:
                case LineState.SendBit1A:
                case LineState.SendBit2A:
                case LineState.SendBit3A:
                case LineState.SendBit4A:
                case LineState.SendBit5A:
                case LineState.SendBit6A:
                    WriteDataLine(true);
                    if ((_buffer[_streamPtr] & 0x80) != 0)
                    {
                        SetTimer(CalLongTicks);
                    }
                    else
                    {
                        SetTimer(CalShortTicks);
                    }
                    _buffer[_streamPtr] <<= 1;
                    _lineState++;
                    break;

                case LineState.SendBit7A:
                    WriteDataLine(true);
                    if ((_buffer[_streamPtr] & 0x80) != 0)
                    {
                        SetTimer(CalLongTicks);
                    }
                    else
                    {
                        SetTimer(CalShortTicks);
                    }

                    _streamPtr++;
                    if (_streamPtr == _dataSize)
                    {
                        _lineState++;
                    }
                    else
                    {
                        _lineState = LineState.SendBit0;
                    }
                    break;

                case LineState.SendStop:
                    WriteDataLine(false);
                    SetTimer(CalShortTicks * 2);
                    _lineState++;
                    break;

                case LineState.SendStopA:
                    WriteDataLine(true);
                    CancelTimer();
                    _lineState = LineState.Idle;
                    break;
            }
        }

        /// <summary>
        /// Set the ADB data line output and notify listeners.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void WriteDataLine(bool asserted)
        {
            OnDataLineChanged?.Invoke(asserted);
        }

        /// <summary>
        /// Schedule a timer tick after the specified number of timebase ticks.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetTimer(int ticks)
        {
            _timerTicks = ticks;
            _timerAccumulator = 0;
            _timerPending = true;
        }

        /// <summary>
        /// Cancel any pending timer.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void CancelTimer()
        {
            _timerPending = false;
        }

        #endregion Private Methods — ADB Protocol

        #region Nested Types

        /// <summary>
        /// ADB line state machine states, matching the reference LST_* enum.
        /// </summary>
        private static class LineState
        {
            // Receive states
            public const int Idle = 0;
            public const int Attention = 1;
            public const int Bit0 = 2;
            public const int Bit1 = 3;
            public const int Bit2 = 4;
            public const int Bit3 = 5;
            public const int Bit4 = 6;
            public const int Bit5 = 7;
            public const int Bit6 = 8;
            public const int Bit7 = 9;
            public const int TStop = 10;
            public const int WaitT1T = 11;
            public const int RcvStartBit = 12;
            public const int SrqNoData = 13;

            // Send states
            public const int TStopStart = 14;
            public const int TStopStartA = 15;
            public const int StartBit = 16;
            public const int SendBit0 = 17;
            public const int SendBit0A = 18;
            public const int SendBit1 = 19;
            public const int SendBit1A = 20;
            public const int SendBit2 = 21;
            public const int SendBit2A = 22;
            public const int SendBit3 = 23;
            public const int SendBit3A = 24;
            public const int SendBit4 = 25;
            public const int SendBit4A = 26;
            public const int SendBit5 = 27;
            public const int SendBit5A = 28;
            public const int SendBit6 = 29;
            public const int SendBit6A = 30;
            public const int SendBit7 = 31;
            public const int SendBit7A = 32;
            public const int SendStop = 33;
            public const int SendStopA = 34;
        }

        #endregion Nested Types
    }
}
