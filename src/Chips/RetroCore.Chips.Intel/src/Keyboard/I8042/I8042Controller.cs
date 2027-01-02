//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Intel.Keyboard.I8042
{
    /// <summary>
    /// Raised when one of the 8042 output lines (IRQ1, IRQ12, A20) changes level.
    /// </summary>
    /// <param name="asserted">The new level — true = asserted/high.</param>
    public delegate void I8042LineHandler(bool asserted);

    /// <summary>
    /// Raised when the 8042 pulses the CPU-reset line (output-port bit 0 low, or
    /// command 0xFE) — the AT mechanism used to return the 286 from protected to real
    /// mode.
    /// </summary>
    public delegate void I8042ResetHandler();

    /// <summary>
    /// Behavioral model of the Intel 8042 / 8742 keyboard controller (the IBM PC/AT
    /// keyboard controller) at I/O ports 0x60 (data) and 0x64 (status / command).
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is a C# behavioral model: the controller's own program (a 2 KB ROM run by
    /// the 8042's MCS-48 family CPU) is NOT executed. The command set copies the IBM
    /// PC/AT controller ROM, IBM part 1503033 (1983), from its commented disassembly by
    /// A. Tarpai (pcjs.org, machines/pcx86/ibm/keyboard/8042_1503033.TXT); each command
    /// below cites the ROM address it was read from. Running that ROM on an MCS-48 core
    /// instead is an open item in Nuget/TODO.md.
    /// </para>
    /// <para>
    /// The IBM AT controller ROM ignores the later PS/2 commands A4-A9 and D2-D4. Every
    /// later AT-class controller has them (the AMI keyboard controller lists D2 as standard
    /// on AT boards too), and D2 was sent while OS/2 Warp 3 started (log, 2026-11-10), so
    /// this model has them, from the IBM PS/2 Hardware Interface Technical Reference -
    /// Common Interfaces (84F9735). No auxiliary device (mouse) is attached: a byte sent to
    /// it with D4 times out.
    /// </para>
    /// <para>
    /// Writes are consumed synchronously, so IBF (input-buffer-full) always reads 0 —
    /// the BIOS's "wait for IBF clear" loops pass immediately. Command/keyboard
    /// responses are placed in the single output buffer, which sets OBF (and raises
    /// IRQ1 when enabled); reading port 0x60 consumes it (a side effect — see
    /// <see cref="PeekPort"/>).
    /// </para>
    /// <para>
    /// The keyboard behind the controller follows the IBM 7531/7532 Industrial Computer
    /// Technical Reference, chapter 4 (the same AT keyboard): a 16-byte scan-code buffer
    /// with an overrun code, the scanning state that Enable (F4) / Default Disable (F5) /
    /// Set Default (F6) / Set LEDs (ED) / Set Typematic (F3) change, a command arriving in
    /// place of an option byte, and Resend (FE) for the invalid commands.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "Intel 8042 KBC",
        Description = "Keyboard controller — IBM PC/AT (ports 0x60/0x64); drives IRQ1, A20 and CPU reset",
        Manufacturer = "Intel",
        PartNumber = "8042",
        Year = 1984)]
    [ChipRegisterMap(typeof(I8042Register))]
    [ChipIndirectRegisterMap(typeof(I8042InternalRegister), RegionName = "Internal registers")]
    public class I8042Controller : ChipBase, IIODevice, IIndirectRegisterFile
    {
        /// <summary>
        /// The rate of the keyboard's 'clock' line, in hertz: one call of
        /// <see cref="Clock(in SchedulerTick)"/> is one full clock cycle of the line.
        /// </summary>
        /// <remarks>
        /// IBM Personal System/2 Hardware Interface Technical Reference - Common Interfaces
        /// (84F9735), "Keyboard/Auxiliary Device Controller", Figure 8 "Receiving Data
        /// Timings": the clock is inactive for 30 to 50 us (T3) and active for 30 to 50 us
        /// (T4), so one cycle lasts 60 to 100 us (10 to 16.7 kHz). That table is printed
        /// for the auxiliary-device port; the keyboard port uses the same 11-bit protocol
        /// (PC AT Technical Reference 1502494, page 4-14), and the AT reference itself gives
        /// no period, only that a byte must arrive within two milliseconds (page 1-31).
        /// CHOSEN: 40 us + 40 us = 80 us, the middle of IBM's range; a real keyboard runs
        /// at one fixed rate somewhere in it.
        /// </remarks>
        public const double KeyboardClockHz = 12500.0;

        // ── Controller commands (port 0x64), as the IBM AT ROM 1503033 decodes them ──
        // 00-3F read RAM and 40-7F write RAM are decoded by bit tests (ROM 0503-0512).
        private const byte CmdSelfTest = 0xAA;
        private const byte CmdInterfaceTest = 0xAB;
        private const byte CmdDiagnosticDump = 0xAC;
        private const byte CmdDisableKbd = 0xAD;
        private const byte CmdEnableKbd = 0xAE;
        private const byte CmdReadInputPort = 0xC0;
        private const byte CmdPollInputPortLow = 0xC1;
        private const byte CmdPollInputPortHigh = 0xC2;
        private const byte CmdReadOutputPort = 0xD0;
        private const byte CmdWriteOutputPort = 0xD1;
        private const byte CmdReadTestInputs = 0xE0;
        private const byte CmdPulseOutputPortFirst = 0xF0;

        // ── The PS/2 controller commands the IBM AT ROM does not have ──
        // IBM Personal System/2 Hardware Interface Technical Reference - Common Interfaces
        // (84F9735, October 1990), "Keyboard/Auxiliary Device Controller" (September 1991),
        // pages 11-13. The AMI keyboard controller lists the same commands as standard for
        // both AT and PS/2 boards (AMIKey 38813 Keyboard Controller User's Guide, chapter 4,
        // "Standard Keyboard Controller Commands"), D2 among them for AT boards too.
        private const byte CmdTestPasswordInstalled = 0xA4;
        private const byte CmdLoadPassword = 0xA5;
        private const byte CmdEnablePassword = 0xA6;
        private const byte CmdDisableAux = 0xA7;
        private const byte CmdEnableAux = 0xA8;
        private const byte CmdAuxInterfaceTest = 0xA9;
        private const byte CmdWriteKeyboardOutputBuffer = 0xD2;
        private const byte CmdWriteAuxOutputBuffer = 0xD3;
        private const byte CmdWriteAuxDevice = 0xD4;

        // A4 answers: "Hex FA means the password is installed; hex F1 means it is not
        // installed" (84F9735, page 11).
        private const byte PasswordInstalled = 0xFA;
        private const byte PasswordNotInstalled = 0xF1;

        // "When a transmit time-out occurs, the controller places a hex FE in the output
        // buffer" (84F9735, page 6, status bit 6).
        private const byte TransmitTimeout = 0xFE;

        // Controller RAM: 128 bytes. 00-1F are the CPU's registers and stack in the real
        // chip; 20-33 hold the variables the ROM uses (RAM map in the disassembly).
        private const int RamBytes = 128;
        private const int RamFirstVariable = 0x20;
        private const int RamCommandByte = 0x20;
        private const int RamIndirectBase = 0x2B;
        private const int RamDumpInputPort = 0x30;
        private const int RamDumpOutputPort = 0x31;
        private const int RamDumpTestInputs = 0x32;
        private const int RamDumpStatusWord = 0x33;
        private const int DumpFirstAddress = 0x20;
        private const int DumpBytes = 20;

        // Output-port value the ROM writes at reset and at the start of self test (ROM
        // 0045 and 0702, "MOV A,#$CF / OUTL P2,A"): bit 0 = 1 (no CPU reset), bit 1 = 1
        // (A20 on), bits 4-5 = 0 (interrupt lines off), bit 6 = 1 (keyboard clock held low,
        // the pin drives the line inverted), bit 7 = 1 (keyboard data released).
        private const byte OutputPortAtReset = 0xCF;

        // Scan code set 1 make codes for the hex digits 0-F, the table at ROM 0600 that the
        // diagnostic dump uses ("Eg. 0B in scan code set-1 is the '0'-key").
        private static readonly byte[] DumpHexDigitScanCodes =
        {
            0x0B, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21,
        };

        // The scan code the dump sends after each byte: 39 = space (ROM 0651).
        private const byte DumpSeparatorScanCode = 0x39;

        // Test-input bits returned by Read Test Inputs (0xE0). IBM 7531/7532 Technical
        // Reference, pages 1-38 and 1-39: "Data bit 0 represents T0, and data bit 1
        // represents T1"; T0 = keyboard clock (input), T1 = keyboard data (input).
        private const byte TestInputKeyboardClock = 0x01;
        private const byte TestInputKeyboardData = 0x02;

        private const byte SelfTestPass = 0x55;
        private const byte InterfaceTestPass = 0x00;
        private const byte KbdAck = 0xFA;
        private const byte KbdBatPass = 0xAA;
        private const byte KbdResend = 0xFE;

        // The keyboard sends each byte as an 11-bit frame - start bit, 8 data bits, odd
        // parity, stop bit - timed by a clock the keyboard drives (IBM PC AT Technical
        // Reference 1502494, page 4-14 "Clock and Data Signals" and page 1-31 "Receiving
        // Data from the Keyboard"). The byte is in the controller at the 11th clock.
        private const int LineClocksPerByte = 11;

        // "If line contention occurs before the rising edge of the tenth clock (parity bit),
        // the keyboard buffer returns the 'data' and 'clock' lines to a positive level. If
        // contention does not occur by the tenth clock, the keyboard completes the
        // transmission." (PC AT Technical Reference, page 4-15.)
        private const int LineLastAbortableClock = 10;

        // IBM 7531/7532 Technical Reference, page 4-3, "Keyboard Buffer": "A 16-byte
        // first-in-first-out (FIFO) buffer in the keyboard stores the scan codes until the
        // system is ready to receive them."
        private const int KbdBufferBytes = 16;

        // Page 4-13, "Overrun (Hex 00 or FF)": the code is hex FF in scan code set 1 and hex
        // 00 in sets 2 and 3. The bytes injected here are already set 1 (what the CPU reads
        // at port 0x60 after the 8042's set 2 -> set 1 translation, which turns the
        // keyboard's 00 into FF), so the overrun byte the CPU sees is FF.
        private const byte KbdOverrun = 0xFF;

        // Commands to the keyboard that take an option byte (pages 4-8 to 4-10).
        private const byte KbdCmdSetLeds = 0xED;
        private const byte KbdCmdSelectScanSet = 0xF0;
        private const byte KbdCmdSetTypematic = 0xF3;

        // Page 4-6: the command codes are hex ED to hex FF. An option byte for ED has bits
        // 3-7 zero and the rate byte for F3 has bit 7 zero, so a byte at or above ED that
        // arrives in place of an option byte is "another command" (pages 4-9 and 4-11).
        private const byte KbdFirstCommand = 0xED;

        // What the next port-0x60 data byte means (a command parameter), if anything.
        // In the ROM a command written to 0x64 while one of these waits for its data byte
        // aborts it and is parsed as a new command (ROM 0516 and 05D7, "JF1 $0502").
        private enum PendingData
        {
            None,
            WriteControllerRam,
            WriteOutputPort,
            WriteKeyboardOutputBuffer,
            WriteAuxOutputBuffer,
            WriteAuxDevice,
            LoadPassword,
        }

        private readonly uint _dataPort;
        private readonly uint _statusPort;

        // Controller RAM, indexed by its real address. 20 is the command byte.
        private readonly byte[] _ram = new byte[RamBytes];

        // Single output buffer + OBF state.
        private byte _outputBuffer;
        private bool _outputFull;

        // The diagnostic dump (AC) still to be sent, one byte per host read. Any byte the
        // host writes aborts it ("Host sending aborts dumping", ROM 062E-0630).
        private readonly Queue<byte> _dumpOut = new Queue<byte>();

        // Status bits 4-7 as the ROM last wrote them ("MOV STS,A"). Every byte sent to
        // the host sets bit 4 from the keyboard-lock input (P17) and bits 5-7 from the
        // error code, 0 here (ROM 03D3-03DA); C1 / C2 copy input-port bits into them
        // (ROM 059B, 05A5); the dump sets 10 (ROM 0612).
        private byte _statusHigh;

        // Keyboard -> controller responses (ACK, BAT, ID, echo, resend). Page 4-3:
        // "Response codes do not occupy a buffer position." They are kept apart from the
        // scan-code buffer and sent ahead of it. ASSUMPTION: the manual says responses do
        // not take a buffer position but not in which order they leave against scan codes
        // already waiting; sending them first is how this model reads it.
        private readonly Queue<byte> _kbdResponses = new Queue<byte>();

        // The keyboard's own 16-byte scan-code buffer, as a ring. One extra slot holds the
        // overrun code: page 4-3 "An overrun code replaces byte 17", page 4-13 "An overrun
        // character is placed in the keyboard buffer and replaces the last code when the
        // buffer capacity has been exceeded". ASSUMPTION: read as 16 codes followed by the
        // overrun code in the 17th position; the two sentences can also be read as the
        // overrun code taking the 16th position.
        private readonly byte[] _kbdBuffer = new byte[KbdBufferBytes + 1];
        private int _kbdBufferHead;
        private int _kbdBufferCount;

        // True when the last byte stored in the scan-code buffer is the overrun code, so a
        // second overrun is not stored straight after it ("If more keys are pressed before
        // the system allows keyboard output, the additional data is lost", page 4-3).
        private bool _kbdOverrunStored;

        // True while the keyboard scans its keys. Off after Default Disable (F5) and while
        // waiting for the option byte of ED or F3; keys pressed while it is off are not
        // seen at all (pages 4-6, 4-9, 4-10).
        private bool _kbdScanning;

        // The command waiting for its option byte (ED, F0 or F3), or 0 for none, and the
        // scanning state to return to when it completes.
        private byte _kbdPendingCommand;
        private bool _kbdScanningBeforeCommand;

        // Which keyboard is plugged in (see AtKeyboardModel); the machine sets it.
        private AtKeyboardModel _keyboardModel = AtKeyboardModel.Ibm7531;

        // The scan code set the Enhanced keyboard reports for F0 with option 00. "After
        // returning the completion code, the keyboard defaults to scan code set 2"
        // (6183355, page 4-42). NOT MODELLED: the codes sent stay set 1 bytes injected by the
        // host whatever set is selected; only the answer to F0 00 follows the selection.
        private byte _kbdScanSet = 2;

        // True after Set Key Type (FB, FC, FD) on the Enhanced keyboard: the keyboard
        // "prepares to receive key identification", each key named by its set 3 scan code
        // (6183355, page 4-43).
        private bool _kbdKeyList;

        // The set 3 type of every key, indexed by its set 3 code (AtScanCodeSets.Type*), and
        // the type FB, FC or FD gives the keys of its list.
        private readonly byte[] _kbdKeyTypes = new byte[256];
        private byte _kbdKeyListType;

        // The controller's "F0 seen" flag while translating (ROM 1503033, RAM 2D, set at
        // 01B8-01BA and cleared at 01B0-01B1).
        private bool _translateBreakPending;

        private bool _sysFlag;
        private bool _lastWriteWasCommand;
        private PendingData _pending;
        private int _pendingRamIndex;
        // The last byte the keyboard sent, for Resend (FE). Page 4-7: "the keyboard sends
        // the previous output again (unless the previous output was Resend, in which case
        // the keyboard resends the last byte before the Resend command)" - so an FE the
        // keyboard sent is never stored here.
        private byte _lastKbdByte = KbdAck;

        // The keyboard-to-controller line. True while the keyboard is clocking a byte out;
        // _lineClock counts the clocks sent so far. The byte itself stays in the keyboard
        // (its response queue or scan-code buffer) until the 11th clock, so a transmission
        // stopped by line contention is simply sent again later.
        private bool _lineBusy;
        private int _lineClock;

        // A byte that finished crossing the line while the output buffer was already full
        // (the controller answered a host command meanwhile). It is placed when the host
        // reads the output buffer.
        private bool _lineHeld;
        private byte _lineHeldByte;

        // Output port (P2): bit 0 = CPU reset (1 = normal), bit 1 = A20 gate, bit 6 =
        // keyboard clock pull, bit 7 = keyboard data. Power-on value: see OutputPortAtReset.
        private byte _outputPort = OutputPortAtReset;

        // Input port (P1) — the motherboard configuration straps / DIP switches the BIOS
        // reads with command 0xC0 (READ INPUT PORT). The full, cited bit map (display type,
        // keyboard lock, manufacturing jumper, planar-RAM strap) lives on the
        // I8042InputPort flags enum. Power-on default 0xFF = the hardware "all pins high"
        // state (= MonochromeAtDefault: mono display, keyboard unlocked); the owning machine
        // overrides it via the InputPort property to advertise its real board straps (e.g.
        // I8042InputPort.ColorAtDefault = 0xBF for a colour CGA board, which clears the
        // bit-6 display strap so POST does not raise "EQUIPMENT CONFIGURATION ERROR").
        private byte _inputPort = 0xFF;

        // True while the byte in the output buffer came from the auxiliary device (D3, or
        // the time-out answer to D4): status bit 5 with bit 0 (84F9735, page 7).
        private bool _auxOutput;

        // The password loaded with A5, as the scan codes the host wrote, and whether one
        // is loaded. Loading goes on until a 00 byte (84F9735, page 11).
        private readonly List<byte> _password = new List<byte>();
        private bool _passwordLoaded;

        /// <summary>Raised when the keyboard interrupt (IRQ1) line changes.</summary>
        public event I8042LineHandler? OnKeyboardIrq;

        /// <summary>
        /// Raised when the auxiliary-device interrupt (IRQ12) line changes.
        /// </summary>
        /// <remarks>
        /// Command-byte bit 1: "Setting this bit to 1 causes the controller to generate an
        /// interrupt (IRQ 12) when it places auxiliary device data into its output buffer"
        /// (84F9735, page 11). A machine without a mouse port leaves it unconnected.
        /// </remarks>
        public event I8042LineHandler? OnAuxIrq;

        /// <summary>Raised when the A20 gate (output-port bit 1) changes.</summary>
        public event I8042LineHandler? OnA20Changed;

        /// <summary>Raised when the controller pulses the CPU-reset line.</summary>
        public event I8042ResetHandler? OnCpuReset;

        /// <summary>
        /// Construct an 8042 keyboard controller. It claims ports
        /// <paramref name="dataPort"/> (0x60) and <paramref name="dataPort"/>+4 (0x64).
        /// </summary>
        /// <param name="dataPort">The data port (0x60 on the IBM PC/AT); the status/command port is this + 4.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public I8042Controller(uint dataPort, string name)
        {
            _dataPort = dataPort;
            _statusPort = dataPort + 4;
            Name = name;
            Reset();
        }

        /// <summary>The current output-port value (bit 0 = reset, bit 1 = A20).</summary>
        public byte OutputPort => _outputPort;

        /// <summary>
        /// Which keyboard is plugged into the controller. The machine sets it once, after
        /// construction; the keyboards answer some commands differently (see
        /// <see cref="AtKeyboardModel"/>).
        /// </summary>
        public AtKeyboardModel KeyboardModel
        {
            get => _keyboardModel;
            set => _keyboardModel = value;
        }

        /// <summary>
        /// The 8042 input port (P1) value returned by the READ INPUT PORT command (0xC0).
        /// Carries the motherboard configuration straps: bit 7 keyboard-inhibit
        /// (1 = unlocked), bit 6 primary-display type (0 = colour, 1 = monochrome),
        /// bit 5 manufacturing jumper (1 = normal). The owning machine sets this to
        /// reflect its real board straps (e.g. clear bit 6 for a colour display).
        /// </summary>
        public byte InputPort
        {
            get => _inputPort;
            set => _inputPort = value;
        }

        /// <summary>True when the A20 gate (output-port bit 1) is currently enabled.</summary>
        public bool A20Enabled => (_outputPort & 0x02) != 0;

        /// <inheritdoc/>
        public uint StartPort => _dataPort;

        /// <inheritdoc/>
        public uint EndPort => _statusPort;

        /// <inheritdoc/>
        // The controller decodes ONLY 0x60 and 0x64 — not the 0x61-0x63 ports in between.
        public bool IsMappedPort(uint port) => port == _dataPort || port == _statusPort;

        /// <summary>
        /// One or more cycles of the keyboard's 'clock' line (<see cref="KeyboardClockHz"/>):
        /// a byte the keyboard is sending moves one bit per cycle and reaches the output
        /// buffer at the 11th.
        /// </summary>
        /// <remarks>
        /// "When the keyboard sends data to, or receives data from the system, it generates
        /// the 'clock' signal to time the data" (PC AT Technical Reference, page 4-14).
        /// While the command byte disables the keyboard the controller drives the clock line
        /// low; if that happens before the 10th clock the keyboard stops and keeps the byte
        /// (line contention, page 4-15).
        /// </remarks>
        /// <param name="tick">The scheduler tick; <see cref="SchedulerTick.Clocks"/> is the number of line cycles it stands for.</param>
        public override void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks < 1 ? 1 : tick.Clocks;
            for (long i = 0; i < clocks && _lineBusy; i++)
            {
                if (KeyboardClockHeldLow() && _lineClock < LineLastAbortableClock)
                {
                    StopLine();
                    return;
                }
                _lineClock++;
                if (_lineClock == LineClocksPerByte)
                {
                    FinishLineByte();
                }
            }
        }

        // ── IIODevice ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>Reading the data port (0x60) consumes the output buffer and de-asserts IRQ1; use <see cref="PeekPort"/> for a debug-safe read.</remarks>
        public byte ReadPort(uint port)
        {
            if (port == _statusPort) return BuildStatus();

            // Data port read — return + consume the output buffer.
            byte v = _outputBuffer;
            _outputFull = false;
            if (_auxOutput)
            {
                _auxOutput = false;
                OnAuxIrq?.Invoke(false);
            }
            OnKeyboardIrq?.Invoke(false);
            if (_dumpOut.Count > 0) PlaceDumpByte();
            else if (_lineHeld)
            {
                _lineHeld = false;
                PlaceResponse(_lineHeldByte);
            }
            else PumpKeyboard();
            return v;
        }

        /// <inheritdoc/>
        /// <remarks>Debug-safe read — same value as <see cref="ReadPort"/> but never consumes the output buffer or lowers IRQ1.</remarks>
        public override byte PeekPort(uint port)
            => port == _statusPort ? BuildStatus() : _outputBuffer;

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            switch ((I8042InternalRegister)registerIndex)
            {
                case I8042InternalRegister.CommandByte: return _ram[RamCommandByte];
                case I8042InternalRegister.InputPort: return _inputPort;
                case I8042InternalRegister.OutputPort: return _outputPort;
                case I8042InternalRegister.TestInputs: return ReadTestInputs();
                case I8042InternalRegister.OutputBuffer: return _outputBuffer;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            // Any host write aborts a diagnostic dump still being sent (ROM 062E-0630).
            _dumpOut.Clear();

            if (port == _statusPort)
            {
                _lastWriteWasCommand = true;
                // A command aborts a command still waiting for its data byte (ROM 0516,
                // 05D7: "JF1 $0502 ; command? abort").
                _pending = PendingData.None;
                HandleCommand(value);
                return;
            }

            // Data-port write (0x60).
            _lastWriteWasCommand = false;
            HandleData(value);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            for (int i = 0; i < _ram.Length; i++) _ram[i] = 0;
            _kbdResponses.Clear();
            ClearKeyboardBuffer();
            // Page 4-4: after the power-on self test "keyboard scanning begins".
            _kbdScanning = true;
            _kbdPendingCommand = 0;
            _kbdScanningBeforeCommand = true;
            _kbdScanSet = 2;
            _kbdKeyList = false;
            AtScanCodeSets.SetDefaultTypes(_kbdKeyTypes);
            _translateBreakPending = false;
            _outputBuffer = 0;
            _outputFull = false;
            _auxOutput = false;
            _password.Clear();
            _passwordLoaded = false;
            _dumpOut.Clear();
            // The chip's F0 flag (status bit 2, the system flag) is cleared by a chip reset.
            _sysFlag = false;
            _lastWriteWasCommand = false;
            _pending = PendingData.None;
            _pendingRamIndex = 0;
            _lastKbdByte = KbdAck;
            _lineBusy = false;
            _lineClock = 0;
            _lineHeld = false;
            _lineHeldByte = 0;
            // ROM 0045: "MOV A,#$CF / OUTL P2,A" - A20 on, clock held low, data high.
            _outputPort = OutputPortAtReset;
            _statusHigh = KeyboardLockStatusBit();
            // NOT MODELLED: after a chip reset the ROM does nothing but wait for self test
            // (AA) from the host (ROM 004F-005D), and its status bits 4-7 show the input
            // port meanwhile (ROM 004D). This model works from reset on, with the RAM all
            // zero (command byte 00: keyboard enabled, interrupts off).

            OnKeyboardIrq?.Invoke(false);
        }

        // ── Host input ──────────────────────────────────────────────────────

        /// <summary>
        /// Inject one keyboard scan code from the host, as one keystroke.
        /// </summary>
        /// <remarks>
        /// The byte goes into the keyboard's 16-byte buffer and reaches the CPU through
        /// the output buffer (OBF + IRQ1) when the controller is ready. It is dropped when
        /// the keyboard is not scanning; a full buffer stores the overrun code instead.
        /// </remarks>
        /// <param name="scanCode">
        /// The scan code (make or break).
        /// </param>
        public void InjectScanCode(byte scanCode)
        {
            InjectScanCodes(new ReadOnlySpan<byte>(ref scanCode));
        }

        /// <summary>
        /// Inject the bytes of ONE keystroke from the host, such as an E0-prefixed pair.
        /// </summary>
        /// <remarks>
        /// IBM 7531/7532 Technical Reference, page 4-3: "If keystrokes generate a
        /// multiple-byte sequence, the entire sequence must fit into the available buffer
        /// space or the keystroke is discarded and a buffer-overrun condition occurs." So
        /// the bytes are stored all together or not at all. Nothing is stored while the
        /// keyboard is not scanning.
        /// </remarks>
        /// <param name="set1Codes">
        /// The keystroke as scan code set 1 bytes, in the order sent; the keyboard sends it in
        /// the scan code set it is in.
        /// </param>
        public void InjectScanCodes(ReadOnlySpan<byte> set1Codes)
        {
            if (set1Codes.Length == 0 || !_kbdScanning) return;
            // The host gives the key as its set 1 code; the keyboard sends the codes of the
            // set it is in (AtScanCodeSets). A key with no code in that set sends nothing.
            Span<byte> codes = stackalloc byte[set1Codes.Length * 3];
            int count = AtScanCodeSets.Convert(set1Codes, ActiveScanSet(), _kbdKeyTypes, codes);
            if (count == 0) return;
            codes = codes.Slice(0, count);
            if (_kbdBufferCount + codes.Length <= KbdBufferBytes)
            {
                for (int i = 0; i < codes.Length; i++) StoreInKeyboardBuffer(codes[i]);
                _kbdOverrunStored = false;
            }
            else if (!_kbdOverrunStored && _kbdBufferCount <= KbdBufferBytes)
            {
                // The keystroke does not fit: it is discarded and the overrun code takes
                // its place. Later keystrokes are lost until the system reads bytes out.
                StoreInKeyboardBuffer(AtScanCodeSets.OverrunCode(ActiveScanSet()));
                _kbdOverrunStored = true;
            }
            PumpKeyboard();
        }

        // ── Command / data handling ─────────────────────────────────────────

        // A byte written to port 0x64. IBM AT 8042 ROM 1503033, command parser at 0502.
        private void HandleCommand(byte cmd)
        {
            if (cmd < 0x40)
            {
                // 00-3F: read RAM (ROM 050D). 20-3F read 20-3F; 00-1F read the value in
                // RAM 2B (20 after self test) plus the low 5 bits (ROM 0559-0561).
                int address = RamAddress(cmd);
                if (address < 0) return;
                PlaceResponse(_ram[address]);
                return;
            }
            if (cmd < 0x80)
            {
                // 40-7F: write RAM with the next data byte (ROM 0512), same addressing.
                int address = RamAddress(cmd);
                if (address < 0) return;
                _pending = PendingData.WriteControllerRam;
                _pendingRamIndex = address;
                return;
            }
            if (cmd >= CmdPulseOutputPortFirst)
            {
                PulseOutputPort(cmd);
                return;
            }

            switch (cmd)
            {
                case CmdSelfTest:
                    SelfTest();
                    break;
                case CmdInterfaceTest:
                    // AB (ROM 0669-0698): releases both lines and checks each can go high
                    // and low; 00 = no line stuck. The lines of this model never stick.
                    // NOT MODELLED: output-port bits 6-7 (the clock and data drivers). The
                    // ROM sets them here and in its main loop all the time; this model
                    // keeps whatever was last written to them.
                    PlaceResponse(InterfaceTestPass);
                    break;
                case CmdDiagnosticDump:
                    DiagnosticDump();
                    break;
                case CmdDisableKbd:
                    // AD (ROM 0579): set command-byte bit 4.
                    _ram[RamCommandByte] |= (byte)I8042CommandByte.DisableKeyboard;
                    break;
                case CmdEnableKbd:
                    // AE (ROM 0584): clear command-byte bit 4.
                    _ram[RamCommandByte] &= unchecked((byte)~(byte)I8042CommandByte.DisableKeyboard);
                    PumpKeyboard();
                    break;
                case CmdReadInputPort:
                    // C0 (ROM 0594): the input port (P1) straps - see _inputPort. bit 7 =
                    // keyboard not inhibited, bit 6 = primary-display type (0 = colour).
                    PlaceResponse(_inputPort);
                    break;
                case CmdPollInputPortLow:
                    // C1 (ROM 05A5-05AA): input-port bits 0-3 copied into status bits 4-7,
                    // again and again until the host writes a byte; that byte is then
                    // handled as usual. Here the copy is made once: the input port of this
                    // model only changes when the machine sets InputPort.
                    _statusHigh = (byte)((_inputPort & 0x0F) << 4);
                    break;
                case CmdPollInputPortHigh:
                    // C2 (ROM 059B-059F): input-port bits 4-7 into status bits 4-7, the
                    // same way.
                    _statusHigh = (byte)(_inputPort & 0xF0);
                    break;
                case CmdReadOutputPort:
                    // D0 (ROM 05DD): the output port (P2).
                    PlaceResponse(_outputPort);
                    break;
                case CmdReadTestInputs:
                    // "E0 Read Test Inputs-This command causes the controller to read its T0
                    // and T1 inputs. This data is placed in the output buffer." (IBM 7531/7532
                    // Technical Reference, page 1-38). The DTK 386sx BIOS keyboard test sends
                    // it at F000:8A6A with the keyboard disabled (command byte 0x54) and fails
                    // with "KEYBOARD error user check !" unless bit 0 (clock) reads 0. Before
                    // this command existed here it got no answer at all, the BIOS timed out
                    // and printed that message on every boot.
                    PlaceResponse(ReadTestInputs());
                    break;
                case CmdWriteOutputPort:
                    // D1 (ROM 05D5-05DA): the next data byte goes to the output port.
                    _pending = PendingData.WriteOutputPort;
                    break;
                case CmdTestPasswordInstalled:
                    // A4 (84F9735 page 11): FA when a password is installed, F1 when not.
                    PlaceResponse(_passwordLoaded ? PasswordInstalled : PasswordNotInstalled);
                    break;
                case CmdLoadPassword:
                    // A5 (84F9735 page 11): "the controller takes input from the data port
                    // until a null (0) is detected. The null terminates password entry."
                    _password.Clear();
                    _passwordLoaded = false;
                    _pending = PendingData.LoadPassword;
                    break;
                case CmdEnablePassword:
                    // A6 (84F9735 page 11) puts the controller in its password state: the
                    // keyboard is inhibited until the loaded password is typed. NOT
                    // MODELLED (Nuget/BUGS.md "Intel 8042, A6 enable password"): the keystroke
                    // matching is not built, so the command is refused loudly instead of
                    // claiming a lock that does not exist.
                    Logger.Log("[8042] command 0xA6 (enable password) is not modelled - the keyboard is not locked", Logger.LogLevel.Error);
                    break;
                case CmdDisableAux:
                    // A7 (84F9735 page 12): set command-byte bit 5, the auxiliary 'clock'
                    // line driven low.
                    _ram[RamCommandByte] |= (byte)I8042CommandByte.DisableAux;
                    break;
                case CmdEnableAux:
                    // A8 (84F9735 page 12): clear command-byte bit 5.
                    _ram[RamCommandByte] &= unchecked((byte)~(byte)I8042CommandByte.DisableAux);
                    break;
                case CmdAuxInterfaceTest:
                    // A9 (84F9735 page 12, figure 6): 00 = no error detected, as AB for the
                    // keyboard lines. The lines of this model never stick.
                    PlaceResponse(InterfaceTestPass);
                    break;
                case CmdWriteKeyboardOutputBuffer:
                    // D2 (84F9735 page 13): "The next byte written to address hex 0060 input
                    // buffer is written to address hex 0060 output buffer as if initiated by
                    // the keyboard. An interrupt occurs if the interrupt is enabled."
                    _pending = PendingData.WriteKeyboardOutputBuffer;
                    break;
                case CmdWriteAuxOutputBuffer:
                    // D3 (84F9735 page 13): the same "as if initiated by an auxiliary device".
                    _pending = PendingData.WriteAuxOutputBuffer;
                    break;
                case CmdWriteAuxDevice:
                    // D4 (84F9735 page 13): "The next byte written to address hex 0060 input
                    // buffer is transmitted to the auxiliary device."
                    _pending = PendingData.WriteAuxDevice;
                    break;
                default:
                    // Every other byte from 80 to EF: the IBM AT ROM ignores 80-A9 and AF-BF
                    // (ROM 0562-0582), C3-CF (05A1), D2-DF (05D2), E1-EF (05AE). The PS/2
                    // commands A4-A9 and D2-D4 are handled above. What is left differs per
                    // maker (Ralf Brown's PORTS.A table P0401: A0/A1 AMI copyright and
                    // version, A1 C&T extensions, C8-CB AMI line and mode commands, AF Award
                    // version) and is not modelled; the warning names it for whoever reads
                    // the log.
                    Logger.Log($"[8042] command 0x{cmd:X2} is not modelled (a maker-specific command)", Logger.LogLevel.Warning);
                    break;
            }
        }

        // The RAM address a read (00-3F) or write (40-7F) command names (ROM 0559-0561):
        // bit 5 set -> 20 + the low 5 bits; bit 5 clear -> the value in RAM 2B plus the low
        // 5 bits. Returns -1, after logging, for an address below 20 (the real chip's CPU
        // registers and stack, which this model does not have) or past the end of the RAM.
        private int RamAddress(byte cmd)
        {
            int address = cmd & 0x3F;
            if ((address & 0x20) == 0) address += _ram[RamIndirectBase];
            if (address < RamFirstVariable || address >= RamBytes)
            {
                Logger.Log($"[8042] command 0x{cmd:X2} addresses controller RAM 0x{address:X2}: registers, stack or past the RAM, not modelled - no answer", Logger.LogLevel.Error);
                return -1;
            }
            return address;
        }

        // AA, self test (ROM 0700-07CD, then 005F-008A). The ROM sets the output port to CF
        // (A20 on), tests every RAM byte - which leaves all 128 bytes 0 (ROM 074A) - checks
        // its ROM and timer, gives RAM 20-2C their start values and sends 55. It does not
        // touch the system flag (F0): only writing the command byte changes that (ROM 052E,
        // 054C).
        private void SelfTest()
        {
            SetOutputPort(OutputPortAtReset);
            for (int i = 0; i < _ram.Length; i++) _ram[i] = 0;
            _ram[0x20] = 0x10;   // command byte: keyboard disabled
            _ram[0x21] = 0x01;   // resends allowed after a parity error
            _ram[0x22] = 0x06;
            _ram[0x25] = 0x01;
            _ram[0x27] = 0xFB;   // timer reload when sending a byte to the keyboard
            _ram[0x28] = 0xE0;   // timer reload before reading a scan code
            _ram[0x29] = 0x06;
            _ram[0x2A] = 0x10;   // clock-hold loop count
            _ram[0x2B] = 0x20;   // base for the 00-1F / 40-5F commands
            _ram[0x2C] = 0x15;   // idle loop count for an XT keyboard
            PlaceResponse(SelfTestPass);
        }

        // AC, diagnostic dump (ROM 0612-0657). The ROM copies the input port to RAM 30, the
        // output port to 31, T0/T1 to 32 and its program status word to 33, then sends RAM
        // 20-33 (20 bytes), each as two scan codes for its hex digits (high digit first)
        // and a space (39). Any byte the host writes stops it.
        // The status word: the ROM is in register bank 0 (it only ever selects bank 0, ROM
        // 0705), one call deep (CALL $0612 from the parser, stack pointer 1), and the flags
        // come from "ADD A,#$56" at 0562 with A = AC, which carries out of both bit 3 and
        // bit 7 (carry and auxiliary carry set). F0 is the system flag; bit 3 always reads 1.
        // NOT MODELLED: the ROM's error counters (RAM 23, 24, 2F) and flags (2D, 2E) change
        // while it runs; this model never changes them, so they dump as self test left them.
        // NOT MODELLED: the delay loop between bytes (ROM 0658).
        private void DiagnosticDump()
        {
            _ram[RamDumpInputPort] = _inputPort;
            _ram[RamDumpOutputPort] = _outputPort;
            _ram[RamDumpTestInputs] = ReadTestInputs();
            const byte carry = 0x80;
            const byte auxiliaryCarry = 0x40;
            const byte flagF0 = 0x20;
            const byte alwaysOne = 0x08;
            const byte stackPointerOne = 0x01;
            byte psw = (byte)(carry | auxiliaryCarry | alwaysOne | stackPointerOne);
            if (_sysFlag) psw |= flagF0;
            _ram[RamDumpStatusWord] = psw;
            _statusHigh = 0x10;   // ROM 0612: "MOV A,#$10 / MOV STS,A"

            _dumpOut.Clear();
            for (int i = 0; i < DumpBytes; i++)
            {
                byte value = _ram[DumpFirstAddress + i];
                _dumpOut.Enqueue(DumpHexDigitScanCodes[value >> 4]);
                _dumpOut.Enqueue(DumpHexDigitScanCodes[value & 0x0F]);
                _dumpOut.Enqueue(DumpSeparatorScanCode);
            }
            // The ROM waits for the output buffer to be empty before each byte (ROM 0632).
            if (!_outputFull) PlaceDumpByte();
        }

        private void PlaceDumpByte()
        {
            byte value = _dumpOut.Dequeue();
            _outputBuffer = value;
            _outputFull = true;
            // The dump writes the data register directly, without the send routine at 03D3,
            // so the status bits stay at 10 while it runs.
            if ((_ram[RamCommandByte] & (byte)I8042CommandByte.KeyboardInterruptEnable) != 0)
                OnKeyboardIrq?.Invoke(true);
        }

        // F0-FF, pulse output-port bits 0-3 (ROM 05BC-05CB). A 0 in a command bit pulses
        // that bit low. The ROM first ORs command-byte bits 0-1 into port bits 4-5 (the
        // interrupt lines), writes the port with the chosen bits low, then writes them all
        // HIGH - not back to what they were - so pulsing bit 1 leaves A20 on.
        // NOT MODELLED: the pulse width (one instruction, about 6 microseconds).
        private void PulseOutputPort(byte cmd)
        {
            byte interruptLines = (byte)((_ram[RamCommandByte] & 0x03) << 4);
            byte during = (byte)((_outputPort | interruptLines) & cmd);
            SetOutputPort(during);
            SetOutputPort((byte)(during | (~cmd & 0x0F)));
        }

        private void HandleData(byte value)
        {
            if (_pending != PendingData.None)
            {
                PendingData what = _pending;
                _pending = PendingData.None;
                switch (what)
                {
                    case PendingData.WriteControllerRam:
                        _ram[_pendingRamIndex] = value;
                        if (_pendingRamIndex == RamCommandByte)
                        {
                            // Writing the command byte (ROM 0520-0557): bit 2 becomes the
                            // system flag F0 (052E, 054C), and bits 0-1 drive output-port
                            // bits 4-5, the interrupt lines (0526, 052A, 0542, 0546).
                            _sysFlag = (value & (byte)I8042CommandByte.SystemFlag) != 0;
                            _outputPort = (byte)((_outputPort & 0xCF) | ((value & 0x03) << 4));
                            PumpKeyboard();
                        }
                        break;
                    case PendingData.WriteOutputPort:
                        SetOutputPort(value);
                        break;
                    case PendingData.WriteKeyboardOutputBuffer:
                        // D2: placed as keyboard data (status bit 5 clear), IRQ1 when
                        // command-byte bit 0 is set.
                        PlaceResponse(value);
                        break;
                    case PendingData.WriteAuxOutputBuffer:
                        // D3: placed as auxiliary-device data (status bit 5 set), IRQ12
                        // when command-byte bit 1 is set.
                        PlaceAuxByte(value, timedOut: false);
                        break;
                    case PendingData.WriteAuxDevice:
                        // D4: no auxiliary device is attached to this controller, so the byte
                        // is never clocked out: a transmit time-out, status bit 6 and FE in
                        // the output buffer (84F9735 page 6, status bit 6).
                        // ASSUMPTION: the FE is marked as auxiliary data (status bit 5) - the
                        // manual does not say which source the time-out answer is given;
                        // it answers a byte sent to the auxiliary device.
                        PlaceAuxByte(TransmitTimeout, timedOut: true);
                        break;
                    case PendingData.LoadPassword:
                        if (value == 0)
                        {
                            _passwordLoaded = _password.Count > 0;
                        }
                        else
                        {
                            _password.Add(value);
                            _pending = PendingData.LoadPassword;
                        }
                        break;
                }
                return;
            }

            // Otherwise the byte is a command/data to the keyboard device itself. The ROM
            // first clears command-byte bit 4 (ROM 0204-0209, "ANL A,#$EF" on RAM 20), then
            // sends the byte and reads the keyboard's answer (0219-021A). Nothing on that path
            // sets bit 4 again before the return to the main loop (0230), so a byte sent to
            // the keyboard after AD both gets its answer and leaves the interface enabled.
            // OS/2 Warp 3's keyboard driver sends AD before each keyboard command; without
            // this the answer waited for its time-out and the driver lost step (2026-11-10).
            _ram[RamCommandByte] &= unchecked((byte)~(byte)I8042CommandByte.DisableKeyboard);
            HandleKeyboardCommand(value);
        }

        // A byte written to port 0x60 that the controller passes on to the keyboard.
        // IBM 7531/7532 Technical Reference, chapter 4, pages 4-6 to 4-11.
        private void HandleKeyboardCommand(byte value)
        {
            // "If the keyboard is sending but has not reached the tenth clock, the system
            // can override the keyboard output by forcing the 'clock' line to a negative
            // level. If the keyboard transmission is beyond the tenth clock, the system must
            // receive the transmission." (PC AT Technical Reference, page 4-15.) A byte past
            // the tenth clock finishes before this one is sent.
            // NOT MODELLED: the system-to-keyboard direction has no line timing here - the
            // keyboard takes the byte at once and queues its answer, which then crosses the
            // line in 11 clocks like any other byte. On the AT the send also takes 11 clocks
            // and the keyboard answers "within 20 milliseconds" (page 4-15). So a byte past
            // the tenth clock is completed now rather than one clock later.
            if (_lineBusy)
            {
                if (_lineClock < LineLastAbortableClock) StopLine();
                else FinishLineByte();
            }
            if (_kbdKeyList)
            {
                // The key list after FB, FC or FD. The manual says each key is named by its
                // set 3 scan code but not how the list ends or what the keyboard answers.
                // ASSUMPTION: each key code gets an ACK (the keyboard "issues an ACK
                // response to any valid input other than an Echo or Resend command",
                // 6183355, page 4-12), and a byte at or above ED is the next command,
                // which ends the list and is carried out.
                if (value < KbdFirstCommand)
                {
                    // "The type of each identified key is set to the value indicated by the
                    // command." (page 4-43.)
                    _kbdKeyTypes[value] = _kbdKeyListType;
                    EnqueueKbd(KbdAck);
                    return;
                }
                _kbdKeyList = false;
            }
            if (_kbdPendingCommand != 0)
            {
                byte pending = _kbdPendingCommand;
                _kbdPendingCommand = 0;
                // The command waiting for its option byte ends either way, and scanning
                // goes back to what it was before it ("continues scanning (if it was
                // previously enabled)", pages 4-9 and 4-11; F0 "returns to the scanning
                // state it was in", page 4-8).
                _kbdScanning = _kbdScanningBeforeCommand;

                // ED and F3: "If another command is received in place of the option byte,
                // execution of the Set/Reset Mode Indicators command is stopped, with no
                // change to the indicator states, and the new command is processed" (page
                // 4-11); F3 "stops without change to the existing rate" (page 4-9). The
                // manual says this for ED and F3 only, not for F0.
                bool isCommand = value >= KbdFirstCommand;
                if (!(isCommand && (pending == KbdCmdSetLeds || pending == KbdCmdSetTypematic)))
                {
                    // The option byte: ACK it. LEDs, typematic rate and scan code set are
                    // not modelled (the host injects set 1 codes directly).
                    EnqueueKbd(KbdAck);
                    if (pending == KbdCmdSelectScanSet && _keyboardModel == AtKeyboardModel.Enhanced101Key)
                    {
                        // "An option byte value of hex 01 selects scan code set 1, hex 02
                        // selects set 2, and hex 03 selects set 3. An option byte value of
                        // hex 00 causes the keyboard to acknowledge with ACK and send a byte
                        // telling the system which scan code set is currently in use."
                        // (6183355, page 4-42.)
                        if (value == 0x00) EnqueueKbd(_kbdScanSet);
                        else if (value >= 0x01 && value <= 0x03) _kbdScanSet = value;
                    }
                    return;
                }
            }

            switch (value)
            {
                case 0xFF:
                    // Reset (page 4-7): ACK, then the self test and its completion code AA.
                    // The keyboard is re-initialized, so its buffer is empty, and "Upon
                    // satisfactory completion of the BAT ... keyboard scanning begins"
                    // (page 4-4).
                    ClearKeyboardBuffer();
                    _kbdScanning = true;
                    // "After returning the completion code, the keyboard defaults to scan
                    // code set 2." (6183355, page 4-42.) The reset is power-on-like, so the
                    // key types go back to their defaults too.
                    _kbdScanSet = 2;
                    AtScanCodeSets.SetDefaultTypes(_kbdKeyTypes);
                    EnqueueKbd(KbdAck);
                    EnqueueKbd(KbdBatPass);
                    break;
                case 0xEE:
                    // Echo (page 4-7): answers EE, no ACK, scanning unchanged.
                    EnqueueKbd(0xEE);
                    break;
                case 0xF2:
                    if (_keyboardModel == AtKeyboardModel.IbmAt84Key)
                    {
                        // The 84-key keyboard has no Read ID: F2 is a no-operation command,
                        // acknowledged and nothing else (6183355, page 4-8).
                        EnqueueKbd(KbdAck);
                        break;
                    }
                    // Read ID (page 4-7): ACK, then 83AB with the low byte first. The
                    // Enhanced keyboard the same: "The Keyboard ID consists of 2 bytes, hex
                    // 83AB ... The low byte is sent first" (6183355, page 4-47).
                    EnqueueKbd(KbdAck);
                    EnqueueKbd(0xAB);
                    EnqueueKbd(0x83);
                    break;
                case KbdCmdSetLeds:
                case KbdCmdSetTypematic:
                    // ED (page 4-10) and F3 (page 4-9): ACK, stop scanning, wait for the
                    // option byte.
                    _kbdPendingCommand = value;
                    _kbdScanningBeforeCommand = _kbdScanning;
                    _kbdScanning = false;
                    EnqueueKbd(KbdAck);
                    break;
                case KbdCmdSelectScanSet when _keyboardModel == AtKeyboardModel.IbmAt84Key:
                    // On the 84-key keyboard F0 is in the no-operation range "Hex F2
                    // through EF": ACK, nothing else (6183355, page 4-8).
                    EnqueueKbd(KbdAck);
                    break;
                case KbdCmdSelectScanSet:
                    // F0 (page 4-8): ACK, "after which a Set Default occurs" - and Set
                    // Default clears the buffer (page 4-8) - then wait for the option byte.
                    ClearKeyboardBuffer();
                    _kbdPendingCommand = value;
                    _kbdScanningBeforeCommand = _kbdScanning;
                    EnqueueKbd(KbdAck);
                    break;
                case 0xF4:
                    // Enable (page 4-7): ACK, "clears its output buffer, and starts scanning".
                    ClearKeyboardBuffer();
                    _kbdScanning = true;
                    EnqueueKbd(KbdAck);
                    break;
                case 0xF5:
                    // Default Disable (page 4-6): ACK, "clears its output buffer, sets the
                    // default conditions, stops scanning".
                    // The Enhanced keyboard also "sets the default key types (scan code set 3
                    // operation only)" (6183355, page 4-40).
                    ClearKeyboardBuffer();
                    _kbdScanning = false;
                    AtScanCodeSets.SetDefaultTypes(_kbdKeyTypes);
                    EnqueueKbd(KbdAck);
                    break;
                case 0xF6:
                    // Set Default (page 4-8): ACK, "clears its output buffer, sets the
                    // default conditions, and continues scanning (if it was previously
                    // enabled)". The Enhanced keyboard also "sets the default key types"
                    // (6183355, page 4-43).
                    ClearKeyboardBuffer();
                    AtScanCodeSets.SetDefaultTypes(_kbdKeyTypes);
                    EnqueueKbd(KbdAck);
                    break;
                case KbdResend:
                    // Resend (page 4-7): send the previous output again.
                    EnqueueKbd(_lastKbdByte);
                    break;
                case 0xEF:
                case 0xF1:
                    if (_keyboardModel == AtKeyboardModel.IbmAt84Key)
                    {
                        // 84-key keyboard: no-operation, ACK (6183355, page 4-8).
                        EnqueueKbd(KbdAck);
                        break;
                    }
                    // 7531/7532 page 4-11, and the Enhanced keyboard: "Hex EF and hex F1 are
                    // invalid commands and are not supported. If one of these is sent, the
                    // keyboard does not acknowledge the command, but returns a Resend command
                    // and continues in its prior scanning state." (6183355, page 4-41.)
                    EnqueueKbd(KbdResend);
                    break;
                case 0xF7:
                case 0xF8:
                case 0xF9:
                case 0xFA:
                case 0xFB:
                case 0xFC:
                case 0xFD:
                    HandleKeyTypeCommand(value);
                    break;
                default:
                    // A byte below ED with no command waiting for it. The manual does not
                    // say what the keyboard does with one; this model ACKs it, as before.
                    EnqueueKbd(KbdAck);
                    break;
            }
        }

        // F7 to FD: what each keyboard does with them.
        private void HandleKeyTypeCommand(byte value)
        {
            switch (_keyboardModel)
            {
                case AtKeyboardModel.IbmAt84Key:
                    // "No-Operation (NOP) (Hex FD through F7) ... If sent, the keyboard will
                    // acknowledge the command and continue in its prior scanning state. No
                    // other operation will occur." (6183355, page 4-8.)
                    EnqueueKbd(KbdAck);
                    break;
                case AtKeyboardModel.Enhanced101Key:
                    // Set All Keys (F7-FA): "The keyboard responds with ACK, clears its
                    // output buffer, sets all keys to the type indicated by the command, and
                    // continues scanning (if it was previously enabled)." Set Key Type
                    // (FB-FD): "The keyboard responds with ACK, clears its output buffer, and
                    // prepares to receive key identification." (6183355, pages 4-43, 4-44.)
                    // NOT MODELLED: the key types themselves; they "affect only scan code
                    // set 3 operation", and the host injects set 1 codes.
                    ClearKeyboardBuffer();
                    EnqueueKbd(KbdAck);
                    byte type = KeyTypeOf(value);
                    if (value >= 0xFB)
                    {
                        _kbdKeyList = true;
                        _kbdKeyListType = type;
                    }
                    else
                    {
                        for (int i = 0; i < _kbdKeyTypes.Length; i++) _kbdKeyTypes[i] = type;
                    }
                    break;
                default:
                    // IBM 7531/7532 page 4-11: "Hex EF, hex F1, and hex FD through F7 are
                    // invalid commands ... the keyboard does not acknowledge the command,
                    // but returns a Resend command and continues in its prior scanning
                    // state."
                    EnqueueKbd(KbdResend);
                    break;
            }
        }

        // The key type a Set All Keys (F7-FA) or Set Key Type (FB-FD) command names
        // (6183355, page 4-43): F7/FB typematic, F8/FC make/break, F9/FD make, FA
        // typematic/make/break.
        private static byte KeyTypeOf(byte command)
        {
            switch (command)
            {
                case 0xF7:
                case 0xFB:
                    return AtScanCodeSets.TypeTypematic;
                case 0xF8:
                case 0xFC:
                    return AtScanCodeSets.TypeMakeBreak;
                case 0xF9:
                case 0xFD:
                    return AtScanCodeSets.TypeMake;
                default:
                    return AtScanCodeSets.TypeTypematicMakeBreak;
            }
        }

        // The set the keyboard sends in. Only the Enhanced keyboard selects one with F0; the
        // 84-key keyboard has the one set, the same codes as set 2 (6183355, page 4-12 and
        // the 84-key scan code table).
        private int ActiveScanSet()
        {
            return _keyboardModel == AtKeyboardModel.Enhanced101Key ? _kbdScanSet : 2;
        }

        // ── Output-buffer plumbing ──────────────────────────────────────────

        private void SetOutputPort(byte value)
        {
            byte old = _outputPort;
            _outputPort = value;

            // A20 gate = bit 1.
            if (((old ^ value) & 0x02) != 0)
                OnA20Changed?.Invoke((value & 0x02) != 0);

            // CPU reset = bit 0 driven low.
            if ((value & 0x01) == 0)
                OnCpuReset?.Invoke();
        }

        // Place a controller answer in the output buffer through the ROM's send routine
        // (ROM 03D3-03DC): status bit 4 from the keyboard-lock input, bits 5-7 = 0, then
        // OUT DBB. The output-buffer-full pin is routed to IRQ1 (EN FLAGS at ROM 0048) and
        // gated by command-byte bit 0 (ROM 0526, 0542), so an answer raises IRQ1 exactly as
        // a scan code does.
        // A byte placed as if the auxiliary device sent it (D3, or the time-out answer to
        // D4): status bit 5 marks the source (84F9735 page 7) and IRQ12 rises when
        // command-byte bit 1 is set (page 11). timedOut also sets status bit 6.
        private void PlaceAuxByte(byte value, bool timedOut)
        {
            _statusHigh = KeyboardLockStatusBit();
            if (timedOut) _statusHigh |= (byte)I8042Status.Timeout;
            _outputBuffer = value;
            _outputFull = true;
            _auxOutput = true;
            if ((_ram[RamCommandByte] & (byte)I8042CommandByte.AuxInterruptEnable) != 0)
                OnAuxIrq?.Invoke(true);
        }

        private void PlaceResponse(byte value)
        {
            _statusHigh = KeyboardLockStatusBit();
            _auxOutput = false;
            _outputBuffer = value;
            _outputFull = true;
            if ((_ram[RamCommandByte] & (byte)I8042CommandByte.KeyboardInterruptEnable) != 0)
                OnKeyboardIrq?.Invoke(true);
        }

        // Status bit 4 as the send routine sets it: input-port bit 7 (keyboard lock, 1 =
        // not inhibited) shifted to bit 4 (ROM 03D3-03D8).
        private byte KeyboardLockStatusBit()
        {
            return (byte)((_inputPort & 0x80) >> 3);
        }

        // Queue a keyboard response (never counted against the 16-byte buffer).
        private void EnqueueKbd(byte value)
        {
            _kbdResponses.Enqueue(value);
            PumpKeyboard();
        }

        private void StoreInKeyboardBuffer(byte value)
        {
            int tail = _kbdBufferHead + _kbdBufferCount;
            if (tail >= _kbdBuffer.Length) tail -= _kbdBuffer.Length;
            _kbdBuffer[tail] = value;
            _kbdBufferCount++;
        }

        // Empty the keyboard's scan-code buffer (Reset, F0, F4, F5, F6). Responses already
        // queued are not part of that buffer and are kept.
        private void ClearKeyboardBuffer()
        {
            _kbdBufferHead = 0;
            _kbdBufferCount = 0;
            _kbdOverrunStored = false;
        }

        // Let the keyboard start sending its next byte when the line allows it: the output
        // buffer is empty ("At the end of a transmission, the keyboard controller disables
        // the interface until the system accepts the byte", PC AT Technical Reference,
        // page 1-31), the command byte does not disable the keyboard, and no byte is on the
        // line already. The byte arrives 11 clocks later (Clock).
        private void PumpKeyboard()
        {
            if (_lineBusy || _outputFull || _lineHeld) return;
            if (_kbdResponses.Count == 0 && _kbdBufferCount == 0) return;
            if (KeyboardClockHeldLow()) return;
            _lineBusy = true;
            _lineClock = 0;
        }

        // The 11th clock: the byte is in the controller. Responses go first, then the
        // scan-code buffer. The byte leaves the keyboard only now, so a command that
        // emptied the keyboard's buffer meanwhile leaves nothing to deliver.
        private void FinishLineByte()
        {
            _lineBusy = false;
            _lineClock = 0;
            if (_kbdResponses.Count == 0 && _kbdBufferCount == 0) return;

            byte value;
            if (_kbdResponses.Count > 0)
            {
                value = _kbdResponses.Dequeue();
            }
            else
            {
                value = _kbdBuffer[_kbdBufferHead];
                _kbdBufferHead++;
                if (_kbdBufferHead == _kbdBuffer.Length) _kbdBufferHead = 0;
                _kbdBufferCount--;
                if (_kbdBufferCount == 0) _kbdOverrunStored = false;
            }
            if (value != KbdResend) _lastKbdByte = value;

            if ((_ram[RamCommandByte] & (byte)I8042CommandByte.Translate) != 0)
            {
                // Command byte bit 6: the controller translates what the keyboard sent from
                // set 2 to set 1 before the host sees it (ROM 1503033, 0185-01BA). An F0
                // only sets the break flag; nothing reaches the host for it.
                if (!AtScanCodeSets.Translate(value, ref _translateBreakPending, out byte translated))
                {
                    PumpKeyboard();
                    return;
                }
                value = translated;
            }

            if (_outputFull)
            {
                // The controller answered a host command while the byte was on the line;
                // the byte waits in the controller until the host reads the buffer.
                _lineHeld = true;
                _lineHeldByte = value;
                return;
            }

            // Scan codes leave through the same send routine as answers (ROM 03D3).
            PlaceResponse(value);
        }

        // Line contention before the 10th clock: the keyboard releases the lines and keeps
        // the byte, to send it again when the line allows (page 4-15).
        private void StopLine()
        {
            _lineBusy = false;
            _lineClock = 0;
        }

        // True when the controller holds the keyboard clock line low: command-byte bit 4
        // ("disables the keyboard interface by driving the 'clock' line low").
        private bool KeyboardClockHeldLow()
        {
            return (_ram[RamCommandByte] & (byte)I8042CommandByte.DisableKeyboard) != 0;
        }

        // The level of the keyboard clock (T0) and data (T1) lines as the controller reads
        // them. Both lines rest high: the system lets the keyboard send by "raising the
        // 'clock' and 'data' lines" (IBM 7531/7532 Technical Reference, page 4-7). The clock
        // line is low when command-byte bit 4 is set ("disables the keyboard interface by
        // driving the 'clock' line low", page 1-37), and while a received byte waits in the
        // output buffer ("At the end of a transmission, the keyboard controller disables the
        // interface until the system accepts the byte", page 1-27). No keyboard transmission
        // is in progress at the moment the CPU's command is handled, so the data line is high.
        // The answer has bits 2-7 zero (ROM 05B2-05BA builds it from 0).
        // NOT MODELLED: the ROM drives these lines through output-port bit 6 (clock,
        // inverted) and bit 7 (data) and changes them all the time in its main loop; this
        // model takes the clock level from the two conditions above instead.
        private byte ReadTestInputs()
        {
            bool clockLow = (_ram[RamCommandByte] & (byte)I8042CommandByte.DisableKeyboard) != 0
                            || _outputFull;
            byte t = TestInputKeyboardData;
            if (!clockLow) t |= TestInputKeyboardClock;
            return t;
        }

        private byte BuildStatus()
        {
            byte s = _statusHigh;
            if (_outputFull) s |= (byte)I8042Status.OutputBufferFull;
            if (_outputFull && _auxOutput) s |= (byte)I8042Status.AuxOutputBufferFull;
            // IBF is always 0 — writes are consumed synchronously.
            if (_sysFlag) s |= (byte)I8042Status.SystemFlag;
            if (_lastWriteWasCommand) s |= (byte)I8042Status.CommandData;
            return s;
        }
    }
}
