//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.IKBD
{
    /// <summary>
    /// Pushes a single byte from the IKBD into the keyboard ACIA receive
    /// register. Wired by the host to the ACIA's <c>ReceiveData</c> method.
    /// </summary>
    /// <param name="data">Byte the IKBD wants the host to receive.</param>
    public delegate void IKBDByteSent(byte data);

    /// <summary>
    /// Software-level IKBD (Intelligent Keyboard) controller emulation for the Atari ST.
    /// </summary>
    /// <remarks>
    /// The real Atari ST uses an HD6301 microcontroller running firmware to handle keyboard
    /// scanning, mouse tracking, and joystick reading. This class emulates the IKBD protocol
    /// at the command/response level without emulating the HD6301.
    ///
    /// Communication is via the keyboard ACIA (MC6850):
    /// - Host sends commands to IKBD via ACIA transmit
    /// - IKBD sends responses/events to host via ACIA receive
    ///
    /// Key protocol elements:
    /// - Reset command: 0x80, 0x01 — response 0xF0 after a delay
    /// - Key press: scancode with bit 7 clear
    /// - Key release: scancode with bit 7 set
    /// - Mouse packet: 0xF8|buttons, dx, dy (relative mode, default)
    ///
    /// <para><b>Joysticks and the shared mouse port.</b> Source: Atari Corp., "Intelligent
    /// Keyboard (ikbd) Protocol", revised 26 February 1985 (sections 5, 8, 9.12 to 9.21 and 9.27),
    /// and for the wiring "The Concise Atari ST 68K Programmer's Reference Guide" page 1.16 and
    /// Abacus "Atari ST Internals" chapter 2.1.1 (port 0 pin 6 is the left mouse button and
    /// joystick 0 fire; port 0 pin 9, the right mouse button, is the same line as joystick 1
    /// fire, keyboard connector pin K6). What the model does:</para>
    ///  - After a reset port 0 is a mouse, joystick 1 reports events, and both buttons belong to
    ///    the mouse (section 8).
    ///  - Any joystick command (0x14 to 0x1A) makes port 0 a joystick and gives each fire button
    ///    to its joystick. Any mouse command (0x07 to 0x10) makes port 0 a mouse again with both
    ///    buttons. A MOUSE DISABLE (0x12) while port 0 is a mouse gives the button to joystick 1.
    ///  - Event reporting 0x14 (two-byte record 0xFE or 0xFF, then %x000yyyy), interrogation mode
    ///    0x15 and interrogate 0x16 (0xFD, joystick 0, joystick 1), monitoring 0x17, fire button
    ///    monitoring 0x18, keycode mode 0x19, disable 0x1A, and the status inquiries 0x94, 0x95,
    ///    0x99 and 0x9A.
    ///  - PAUSE OUTPUT 0x13 stops the output at the end of the current record; any other command
    ///    resumes it (section 9.12, 9.14).
    /// <para>Which of the four <c>yyyy</c> bits is which direction is not in the protocol
    /// document; see <see cref="SetJoystick"/> and the Nuget/BUGS.md row "Atari ST joystick
    /// direction bits".</para>
    /// </remarks>
    public partial class IKBDController : ChipBase
    {
        /// <summary>Raised when the IKBD has a byte ready to deliver to the keyboard ACIA RX register.</summary>
        public event IKBDByteSent? OnSendByte;

        // Command parsing state.
        //
        // The IKBD command set is multi-byte: many commands carry a fixed number
        // of parameter bytes (e.g. 0x0B SET-THRESHOLD takes 2, 0x09 ABS-MODE
        // takes 4, 0x1B SET-CLOCK takes 6). The parser MUST consume exactly that
        // many bytes before treating the next byte as a new command — otherwise a
        // parameter byte that happens to equal a command opcode (a clock digit, a
        // mouse position, ...) is mis-executed and silently corrupts the device
        // mode. The parameter counts are those of the command descriptions in "Intelligent
        // Keyboard (ikbd) Protocol", section 9.
        private byte _pendingCmd;              // command whose parameters we are collecting
        private int _paramsRemaining;          // parameter bytes still expected (0 = idle)
        private int _loadBytesRemaining;       // data bytes of MEMORY LOAD still expected
        private int _paramCount;               // parameter bytes collected so far
        private readonly byte[] _paramBuffer = new byte[8];  // max command is 7 bytes (cmd + 6 params)

        // Output queue for bytes to be sent to the host via ACIA, and the length of each record
        // in it, in order. PAUSE OUTPUT stops only between records ("If the PAUSE OUTPUT command
        // is received in the middle of a multiple byte report, the packet will still be
        // transmitted to conclusion", section 9.14), so the drain has to know where they end.
        private readonly Queue<byte> _outputQueue = new Queue<byte>();
        private readonly Queue<int> _recordLengths = new Queue<int>();
        private int _recordBytesLeft;          // bytes of the record being sent that are not sent yet
        private byte _lineByte;                // the byte on the line to the ACIA
        private int _lineTicksLeft;            // ticks until its last bit is there (0 = line at rest)
        private bool _paused;                  // 0x13 PAUSE OUTPUT in force

        // Reset delay tracking
        private bool _resetPending;
        private int _resetDelayCycles;
        // Power-on self-test delay, in IKBD ticks. The ST schedules the IKBD at
        // 500 kHz (one tick per 16 CPU clocks — it does NOT need a
        // per-instruction tick), so the cadence constants here are 1/16 of the old
        // 8 MHz-tick values; the wall-clock behaviour is unchanged.
        private const int ResetDelayDefault = 25_000;

        // The tick rate the machine schedules the IKBD at (AtariSTMachine registers it at
        // 500 kHz), so ticks are emulated time: the joystick timing commands give their times in
        // tenths and hundredths of a second.
        private const int TicksPerSecond = 500_000;
        private const int TicksPerHundredth = TicksPerSecond / 100;
        private const int TicksPerTenth = TicksPerSecond / 10;

        // FIRE BUTTON MONITORING (0x18) takes "8 samples ... in the time it takes for the previous
        // byte to be sent to the host (i.e. scan_rate = 8/10 * baud_rate)". The keyboard line
        // runs at 7812.5 baud (Atari ST Internals 2.1: the ACIA clock is 500 kHz, divided by 64).
        // 8/10 of 7812.5 is 6250 samples a second, so one sample every 80 ticks. (78125 is the
        // baud rate times 10, kept whole.)
        private const int FireMonitorSampleTicks = TicksPerSecond * 100 / (78125 * 8);

        // One byte on that line: a start bit, eight data bits and a stop bit (TOS sets the ACIA to
        // 8 data bits and 1 stop bit, control byte 0x96), so 1.28 ms.
        private const int BitsPerByte = 10;
        internal const int TicksPerByte = TicksPerSecond * 10 * BitsPerByte / 78125;

        // Mouse state
        private bool _mouseEnabled = true;
        private byte _mouseButtons;

        // Mouse vertical-axis origin: +1 = "Y=0 at top" (IKBD command 0x10, the
        // power-on default), -1 = "Y=0 at bottom" (command 0x0F). The reported dy
        // byte is multiplied by this so EmuTOS/TOS see the convention they asked
        // for (protocol 9.10: "motion toward the user to be negative in sign"; 9.11: positive).
        private int _mouseYAxis = 1;
        private byte _mouseButtonAction;       // 0x07 SET-BUTTON-ACTION mask (stored; reporting handled elsewhere)

        // Relative-mouse accumulator (the canonical "receive" model — same as the
        // Apple ADB mouse's SetMouseDelta: host movement is ACCUMULATED here and
        // the device emits ONE coalesced packet at its own scan rate, instead of
        // one packet per host event which would flood the keyboard ACIA and lag
        // the cursor). The real HD6301 IKBD scans the mouse and reports relative
        // movement on its internal loop; we model that with a tick throttle.
        private int _mouseAccumX;             // pending horizontal movement (host px)
        private int _mouseAccumY;             // pending vertical movement (host px)
        private bool _mouseLeft;              // current host left-button state
        private bool _mouseRight;             // current host right-button state
        private bool _mousePrevLeft;          // last-reported button states (to detect a change)
        private bool _mousePrevRight;
        private int _mouseReportCounter;      // ticks since the last mouse report

        // Mouse + joystick report cadence, in IKBD ticks. With the IKBD scheduled at
        // 500 kHz (one tick per 16 CPU clocks) this is the same per-second
        // report rate as the old 80 000-at-8 MHz value — smooth, well within the
        // keyboard serial bandwidth. A report is emitted only when there is pending
        // movement or a button / joystick change.
        private const int MouseReportTicks = 5_000;

        // ── Joystick state ──────────────────────────────────────────────────
        // What is plugged in: index 0 is the mouse socket (port 0), index 1 joystick 1. Bits 0-3
        // are the four direction switches, bit 7 the fire button (see SetJoystick). The fire
        // buttons are the same wires as the mouse buttons, so the reports are built from the
        // lines (LeftLine, RightLine), never from this byte alone.
        private readonly byte[] _joyData = new byte[2];
        private readonly byte[] _joyPrev = new byte[2];   // last-reported record byte (event mode)
        private JoystickMode _joystickMode = JoystickMode.EventReporting;
        private bool _joysticksDisabled;                  // 0x1A, until a joystick mode command

        // Port 0 is scanned as a mouse (true after reset) or as joystick 0 (after any joystick
        // command). See section 8 of the protocol document.
        private bool _port0IsMouse = true;

        // A MOUSE DISABLE while port 0 is a mouse gives the button to joystick 1 "until the mouse
        // is reenabled by another mouse command" (section 8).
        private bool _buttonToJoystick1;

        // 0x17 SET JOYSTICK MONITORING: the sample interval and the ticks since the last sample.
        private int _monitorIntervalTicks;
        private int _monitorCounter;

        // 0x18 SET FIRE BUTTON MONITORING: samples collected for the next byte, first in the MSB.
        private int _fireSampleCounter;
        private int _fireSamples;
        private int _fireSampleCount;

        // 0x19 SET JOYSTICK KEYCODE MODE: RX, RY, TX, TY, VX, VY in tenths of a second, and the
        // state of each axis of joystick 0 (index 0 across, 1 up and down).
        private readonly byte[] _keycodeParams = new byte[6];
        private readonly KeycodeAxis[] _keycodeAxes = new KeycodeAxis[2];
        private bool _keycodeFire0;
        private bool _keycodeFire1;

        // Scan codes of the cursor keys and of the joystick buttons in keycode mode (appendix A
        // and section 5.5 of the protocol document).
        private const byte ScanUpArrow = 0x48;
        private const byte ScanLeftArrow = 0x4B;
        private const byte ScanRightArrow = 0x4D;
        private const byte ScanDownArrow = 0x50;
        private const byte ScanJoystick0Fire = 0x74;
        private const byte ScanJoystick1Fire = 0x75;

        // The direction bits of a joystick byte (see SetJoystick for the source).
        private const byte DirectionUp = 0x01;
        private const byte DirectionDown = 0x02;
        private const byte DirectionLeft = 0x04;
        private const byte DirectionRight = 0x08;
        private const byte DirectionBits = 0x0F;
        private const byte FireBit = 0x80;

        /// <summary>
        /// Construct the IKBD controller.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public IKBDController(string name = "AtariST-IKBD")
        {
            Name = name;
        }

        /// <summary>
        /// Gets a value indicating whether port 0 is scanned as a mouse (true after a reset and
        /// after a mouse command) rather than as joystick 0 (after a joystick command).
        /// </summary>
        public bool Port0IsMouse => _port0IsMouse;

        /// <summary>
        /// Called when the host writes a byte to the keyboard ACIA transmit register.
        /// Parses IKBD commands.
        /// </summary>
        /// <param name="data">Byte the host transmitted to the IKBD.</param>
        public void ReceiveFromHost(byte data)
        {
            _wake?.Invoke();
            // The data of MEMORY LOAD (section 9.24) are not commands. The controller's memory is not
            // modelled, so they go nowhere.
            if (_loadBytesRemaining > 0)
            {
                _loadBytesRemaining--;
                return;
            }

            // Collecting the fixed parameter tail of a multi-byte command.
            if (_paramsRemaining > 0)
            {
                if (_paramCount < _paramBuffer.Length)
                    _paramBuffer[_paramCount++] = data;
                _paramsRemaining--;
                if (_paramsRemaining == 0)
                    ExecuteCommand(_pendingCmd);
                return;
            }

            // First byte of a new command — look up its total length, the command byte
            // included. Single-byte commands run now; multi-byte commands latch and
            // wait for their parameter tail.
            int total = CommandLength(data);
            if (total <= 1)
            {
                ExecuteCommand(data);
            }
            else
            {
                _pendingCmd = data;
                _paramCount = 0;
                _paramsRemaining = total - 1;
            }
        }

        /// <summary>
        /// Gives the number of bytes of a command, the command byte included. Atari, "Intelligent
        /// Keyboard (ikbd) Protocol", section 9; the numbers below are its sections.
        /// </summary>
        /// <param name="cmd">The command byte.</param>
        /// <returns>1 to 7; 1 for a code the document does not give ("should perform no operation").</returns>
        /// <remarks>
        /// MEMORY LOAD (0x20) is followed by as many data bytes as its last parameter says. They are not
        /// in the 4 returned for it.
        /// </remarks>
        private static int CommandLength(byte cmd)
        {
            switch (cmd)
            {
                case 0x80: return 2;   // 9.1  RESET: 0x80 0x01
                case 0x07: return 2;   // 9.2  SET MOUSE BUTTON ACTION: mode
                case 0x08: return 1;   // 9.3  SET RELATIVE MOUSE POSITION REPORTING
                case 0x09: return 5;   // 9.4  SET ABSOLUTE MOUSE POSITIONING: X and Y maximum, two bytes each
                case 0x0A: return 3;   // 9.5  SET MOUSE KEYCODE MODE: X and Y distance
                case 0x0B: return 3;   // 9.6  SET MOUSE THRESHOLD: X, Y
                case 0x0C: return 3;   // 9.7  SET MOUSE SCALE: X, Y
                case 0x0D: return 1;   // 9.8  INTERROGATE MOUSE POSITION
                case 0x0E: return 6;   // 9.9  LOAD MOUSE POSITION: filler, X and Y, two bytes each
                case 0x0F: return 1;   // 9.10 SET Y=0 AT BOTTOM
                case 0x10: return 1;   // 9.11 SET Y=0 AT TOP
                case 0x11: return 1;   // 9.12 RESUME
                case 0x12: return 1;   // 9.13 DISABLE MOUSE
                case 0x13: return 1;   // 9.14 PAUSE OUTPUT
                case 0x14: return 1;   // 9.15 SET JOYSTICK EVENT REPORTING
                case 0x15: return 1;   // 9.16 SET JOYSTICK INTERROGATION MODE
                case 0x16: return 1;   // 9.17 JOYSTICK INTERROGATE
                case 0x17: return 2;   // 9.18 SET JOYSTICK MONITORING: rate
                case 0x18: return 1;   // 9.19 SET FIRE BUTTON MONITORING
                case 0x19: return 7;   // 9.20 SET JOYSTICK KEYCODE MODE: RX, RY, TX, TY, VX, VY
                case 0x1A: return 1;   // 9.21 DISABLE JOYSTICKS
                case 0x1B: return 7;   // 9.22 TIME-OF-DAY CLOCK SET: year, month, day, hour, minute, second
                case 0x1C: return 1;   // 9.23 INTERROGATE TIME-OF-DAY CLOCK
                case 0x20: return 4;   // 9.24 MEMORY LOAD: address, two bytes, and count; then the data
                case 0x21: return 3;   // 9.25 MEMORY READ: address, two bytes
                case 0x22: return 3;   // 9.26 CONTROLLER EXECUTE: address, two bytes
                default: return 1;     // 9.27 STATUS INQUIRIES (0x87 and up), and codes not given
            }
        }

        /// <summary>
        /// Execute a fully-received IKBD command. Any parameter bytes are in
        /// <c>_paramBuffer[0.._paramCount-1]</c>.
        /// </summary>
        /// <param name="cmd">The IKBD command opcode whose parameters are complete.</param>
        private void ExecuteCommand(byte cmd)
        {
            // "Any command received by the ikbd after its output has been paused also causes an
            // implicit RESUME" (section 9.12).
            if (cmd != 0x13)
            {
                _paused = false;
            }

            // Port 0 follows the last mouse or joystick command (section 8): "After any joystick
            // command, the ikbd assumes that joysticks are connected to both Joystick0 and
            // Joystick1. Any mouse command (except MOUSE DISABLE) then causes port 0 to again be
            // scanned as if it were a mouse, and both buttons are logically connected to it."
            if (cmd >= 0x14 && cmd <= 0x1A)
            {
                _port0IsMouse = false;
                _buttonToJoystick1 = false;
                _mouseAccumX = 0;
                _mouseAccumY = 0;
            }
            else if (cmd >= 0x07 && cmd <= 0x10)
            {
                _port0IsMouse = true;
                _buttonToJoystick1 = false;
            }

            switch (cmd)
            {
                case 0x20:
                    // Memory load: address (two bytes) and the number of data bytes that follow.
                    _loadBytesRemaining = _paramBuffer[2];
                    break;

                case 0x80:
                    // Reset — only the documented 0x80 0x01 sequence resets.
                    if (_paramCount >= 1 && _paramBuffer[0] == 0x01)
                        StartReset();
                    break;

                case 0x07:
                    // Set mouse button action mask (consumed; reporting unchanged).
                    _mouseButtonAction = _paramCount >= 1 ? _paramBuffer[0] : (byte)0;
                    break;

                case 0x08:
                    // Set relative mouse position reporting (default mode).
                    _mouseEnabled = true;
                    break;

                case 0x09:
                    // Set absolute mouse position reporting — treated as relative
                    // for now, but the 4 parameter bytes are consumed correctly.
                    _mouseEnabled = true;
                    break;

                case 0x0A:
                    // Set mouse cursor keycode mode — params consumed. Like 0x08 and 0x09 it is a
                    // "valid mouse mode command" that turns a disabled mouse back on (section 9.13).
                    _mouseEnabled = true;
                    break;

                case 0x0B:
                    // Set mouse threshold — params consumed, no-op (we report every
                    // accumulated move; threshold only affects report granularity).
                    break;

                case 0x0C:
                    // Set mouse scale — params consumed, no-op.
                    break;

                case 0x0E:
                    // Load mouse position — params consumed, no-op (relative mode).
                    break;

                case 0x0F:
                    // Set Y=0 at bottom — invert reported dy.
                    _mouseYAxis = -1;
                    break;

                case 0x10:
                    // Set Y=0 at top (power-on default) — dy reported as-is.
                    _mouseYAxis = 1;
                    break;

                case 0x11:
                    // Resume output (done above, as for every command).
                    break;

                case 0x12:
                    // Turn mouse off. "If a mouse disable command is received while port 0 is
                    // presumed to be a mouse, the button is logically assigned to Joystick1"
                    // (section 8).
                    _mouseEnabled = false;
                    if (_port0IsMouse)
                    {
                        _buttonToJoystick1 = true;
                    }
                    break;

                case 0x13:
                    // Pause output: stop at the end of the current record (see DrainOneByte).
                    _paused = true;
                    break;

                case 0x14:
                    // Set joystick event reporting: a record for each opening or closing of a
                    // switch. What the sticks show now is not an event.
                    EnterJoystickMode(JoystickMode.EventReporting);
                    _joyPrev[0] = ReportByte(0);
                    _joyPrev[1] = ReportByte(1);
                    break;

                case 0x15:
                    // Set joystick interrogation mode: no records; the host polls with 0x16.
                    EnterJoystickMode(JoystickMode.Interrogation);
                    break;

                case 0x16:
                    // Interrogate joystick: "valid in either the JOYSTICK EVENT REPORTING mode or
                    // the JOYSTICK INTERROGATION MODE" (section 9.17).
                    if (!_joysticksDisabled
                        && (_joystickMode == JoystickMode.EventReporting || _joystickMode == JoystickMode.Interrogation))
                    {
                        QueueRecord(0xFD, ReportByte(0), ReportByte(1));
                    }
                    break;

                case 0x17:
                    // Set joystick monitoring: two-byte samples every 'rate' hundredths of a second.
                    if (_paramBuffer[0] == 0)
                    {
                        // The document gives no meaning to a rate of 0 (Nuget/BUGS.md "Atari ST IKBD
                        // joystick modes, gaps in the protocol document").
                        throw new NotSupportedException(
                            "IKBD: SET JOYSTICK MONITORING (0x17) with a rate of 0 is not described in the ikbd protocol document; not modelled.");
                    }
                    EnterJoystickMode(JoystickMode.Monitoring);
                    _monitorIntervalTicks = _paramBuffer[0] * TicksPerHundredth;
                    _monitorCounter = 0;
                    break;

                case 0x18:
                    // Set fire button monitoring: joystick 1's fire button, eight samples a byte.
                    EnterJoystickMode(JoystickMode.FireButtonMonitoring);
                    _fireSampleCounter = 0;
                    _fireSamples = 0;
                    _fireSampleCount = 0;
                    break;

                case 0x19:
                    // Set joystick keycode mode: joystick 0 becomes cursor keys.
                    EnterJoystickMode(JoystickMode.Keycode);
                    for (int i = 0; i < _keycodeParams.Length; i++)
                    {
                        _keycodeParams[i] = _paramBuffer[i];
                    }
                    _keycodeAxes[0] = default;
                    _keycodeAxes[1] = default;
                    _keycodeFire0 = LeftLine;
                    _keycodeFire1 = RightLine;
                    break;

                case 0x1A:
                    // Disable joysticks — no joystick records until a joystick mode command.
                    _joysticksDisabled = true;
                    break;

                case 0x87:
                    // Status inquiry, mouse button action: the command that sets it, with the mode in
                    // force, padded to a packet of 8 bytes (section 9.27).
                    if (!InMonitoringMode)
                    {
                        QueueRecord(0xF6, 0x07, _mouseButtonAction, 0x00, 0x00, 0x00, 0x00, 0x00);
                    }
                    break;

                case 0x94:
                case 0x95:
                case 0x99:
                    // Joystick mode status: the SET command of the mode and its parameters, padded
                    // to eight bytes, so the host can send it back to restore the mode (section
                    // 9.27). Not valid in the two monitoring modes.
                    if (!InMonitoringMode)
                    {
                        QueueJoystickModeStatus();
                    }
                    break;

                case 0x9A:
                    // Joystick enable/disable status: 0x00 enabled, 0x1A disabled.
                    if (!InMonitoringMode)
                    {
                        QueueRecord(0xF6, _joysticksDisabled ? (byte)0x1A : (byte)0x00, 0, 0, 0, 0, 0, 0);
                    }
                    break;

                default:
                    // Unknown / not-yet-modelled command — parameters already
                    // consumed by the length table; nothing to do.
                    break;
            }
        }

        private void StartReset()
        {
            _resetPending = true;
            _resetDelayCycles = ResetDelayDefault;
            ClearOutput();
            _mouseEnabled = true;
            _mouseYAxis = 1;            // power-on default: Y=0 at top
            // Abandon any half-received command tail so reset resynchronises.
            _paramsRemaining = 0;
            _paramCount = 0;
            ResetJoystickModes();
        }

        /// <summary>
        /// Power-on initialization. Queues the reset response after delay.
        /// </summary>
        public void PowerOn()
        {
            _wake?.Invoke();
            StartReset();
        }

        /// <summary>
        /// Clock the IKBD controller. Call this periodically (e.g., every CPU cycle).
        /// Handles reset delay and drains the output queue to the ACIA via <see cref="OnSendByte"/>.
        /// </summary>
        public override void Tick()
        {
            // Handle reset delay
            if (_resetPending)
            {
                _resetDelayCycles--;
                if (_resetDelayCycles <= 0)
                {
                    _resetPending = false;
                    // Reset-complete response = the version byte of the controller's ROM. "The first
                    // release of the ikbd is version 0xF0, should there be a second release it will be
                    // 0xF1" (protocol, "Power-Up Mode"). Here it is the second: some demos (e.g.
                    // Dragonnels) wait for 0xF1.
                    // EmuTOS accepts either (it masks with 0xF0).
                    QueueRecord(0xF1);
                }
                return; // Don't drain queue during reset delay
            }

            // The two monitoring modes sample on their own clocks; PAUSE OUTPUT "also temporarily
            // stops the monitoring process (i.e. the samples are not enqueued for transmission)"
            // (section 9.14).
            if (!_joysticksDisabled && !_paused)
            {
                if (_joystickMode == JoystickMode.Monitoring)
                {
                    if (++_monitorCounter >= _monitorIntervalTicks)
                    {
                        _monitorCounter = 0;
                        QueueMonitoringSample();
                    }
                }
                else if (_joystickMode == JoystickMode.FireButtonMonitoring)
                {
                    if (++_fireSampleCounter >= FireMonitorSampleTicks)
                    {
                        _fireSampleCounter = 0;
                        SampleFireButton();
                    }
                }
            }

            // Mouse + joystick scan: at the report cadence, coalesce the accumulated
            // movement (and any button change) into ONE relative-position packet,
            // and — in auto-report mode — emit a joystick packet for any port whose
            // state changed. The real IKBD scans both on its internal loop.
            if (++_mouseReportCounter >= MouseReportTicks)
            {
                _mouseReportCounter = 0;
                ReportMouseIfPending();
                ReportJoysticksIfChanged();
                ScanKeycodeJoystick(MouseReportTicks);
            }

            ClockSerialLine();
        }

        /// <summary>
        /// Accumulate host pointer movement + latch the button state — the
        /// canonical "receive" path (mirrors the Apple ADB mouse's
        /// <c>SetMouseDelta</c>). The accumulated delta is emitted as a single
        /// relative-position packet at the IKBD's scan rate (see <see cref="Tick"/>),
        /// so rapid host motion is coalesced instead of flooding the ACIA.
        /// </summary>
        /// <remarks>
        /// The mouse buttons are the same wires as the joystick fire buttons: the left button is
        /// joystick 0's fire, the right button joystick 1's. While port 0 is scanned as a joystick
        /// the movement is not read at all.
        /// </remarks>
        /// <param name="dx">Horizontal movement since the last call (host pixels, +right).</param>
        /// <param name="dy">Vertical movement since the last call (host pixels, +down).</param>
        /// <param name="leftBtn">Current left-button state.</param>
        /// <param name="rightBtn">Current right-button state.</param>
        public void AccumulateMouse(int dx, int dy, bool leftBtn, bool rightBtn)
        {
            if (_port0IsMouse)
            {
                _mouseAccumX += dx;
                _mouseAccumY += dy;
            }
            _mouseLeft = leftBtn;
            _mouseRight = rightBtn;
        }

        /// <summary>
        /// Emit one relative-mouse packet IF there is pending movement or a button
        /// change since the last report, then clear the accumulator. The host
        /// movement is split into multiple packets when it exceeds the signed-byte
        /// range a single packet can carry (the IKBD reports at most ±127 per axis
        /// per packet).
        /// </summary>
        private void ReportMouseIfPending()
        {
            if (!_mouseEnabled || !_port0IsMouse || InMonitoringMode) return;

            // The button lines, as far as they belong to the mouse: the right button is
            // joystick 1's after a MOUSE DISABLE (section 8).
            bool left = LeftLine;
            bool right = RightLine && !_buttonToJoystick1;

            bool buttonChanged = left != _mousePrevLeft || right != _mousePrevRight;
            if (_mouseAccumX == 0 && _mouseAccumY == 0 && !buttonChanged)
                return;

            // While output is paused the motion is accumulated; "Pressing or releasing either
            // mouse button causes any accumulated motion to be immediately queued as packets"
            // (section 9.14).
            if (_paused && !buttonChanged)
                return;

            // Emit at least one packet (a pure button change sends a zero-delta
            // packet); large movement is chunked into ±127 steps per axis.
            do
            {
                int stepX = _mouseAccumX > 127 ? 127 : (_mouseAccumX < -128 ? -128 : _mouseAccumX);
                int stepY = _mouseAccumY > 127 ? 127 : (_mouseAccumY < -128 ? -128 : _mouseAccumY);
                _mouseAccumX -= stepX;
                _mouseAccumY -= stepY;
                SendMousePacket(stepX, stepY, left, right);
            }
            while (_mouseAccumX != 0 || _mouseAccumY != 0);

            _mousePrevLeft = left;
            _mousePrevRight = right;
        }

        /// <summary>
        /// Sets what is plugged into one joystick port now: the four direction switches and the
        /// fire button. The host calls this when a pad or the keyboard joystick changes.
        /// </summary>
        /// <remarks>
        /// <para>The byte has the layout of the joystick record <c>%x000yyyy</c> of the protocol
        /// document: bit 7 the fire button ("trigger"), bits 0 to 3 the stick. The document does
        /// not say which of the four bits is which direction. This model uses up
        /// <c>0x01</c>, down <c>0x02</c>, left <c>0x04</c>, right <c>0x08</c>: the order of the
        /// joystick socket pins 1 to 4 (up, down, left, right; Atari ST Internals 2.1.1), which is
        /// also what published ST joystick reading code expects. No Atari document confirming it
        /// was found: Nuget/BUGS.md row "Atari ST joystick direction bits".</para>
        /// <para>What the IKBD reports depends on its mode: port 0 is not read as a joystick
        /// while it is a mouse, and the fire buttons are the mouse buttons' wires.</para>
        /// </remarks>
        /// <param name="stick">Joystick port: 0 (the mouse socket, records with header <c>0xFE</c>) or 1 (header <c>0xFF</c>). Out-of-range values are ignored.</param>
        /// <param name="state">The direction bits and the fire bit.</param>
        public void SetJoystick(int stick, byte state)
        {
            if ((uint)stick > 1) return;
            _joyData[stick] = (byte)(state & (DirectionBits | FireBit));
        }

        /// <summary>
        /// In event reporting mode, emit a joystick record for each joystick whose record byte
        /// changed since the last scan (header <c>0xFE</c> for joystick 0, <c>0xFF</c> for
        /// joystick 1, then the byte). Records made while output is paused are queued (section
        /// 9.14).
        /// </summary>
        private void ReportJoysticksIfChanged()
        {
            if (_joysticksDisabled || _joystickMode != JoystickMode.EventReporting) return;

            // Joystick 0 — header 0xFE. Not read while port 0 is a mouse, so ReportByte(0) is 0
            // then and nothing changes.
            byte joy0 = ReportByte(0);
            if (joy0 != _joyPrev[0])
            {
                QueueRecord(0xFE, joy0);
                _joyPrev[0] = joy0;
            }

            // Joystick 1 — header 0xFF.
            byte joy1 = ReportByte(1);
            if (joy1 != _joyPrev[1])
            {
                QueueRecord(0xFF, joy1);
                _joyPrev[1] = joy1;
            }
        }

        /// <summary>
        /// Send a key press event (scancode with bit 7 clear).
        /// </summary>
        /// <param name="scancode">Atari ST scancode (low 7 bits).</param>
        public void SendKeyDown(byte scancode)
        {
            // In the two monitoring modes the ikbd does "nothing but monitor the serial command
            // line, maintain the time-of-day clock, and monitor the joystick" (9.18, 9.19).
            if (InMonitoringMode) return;
            _wake?.Invoke();
            QueueRecord((byte)(scancode & 0x7F));
        }

        /// <summary>
        /// Send a key release event (scancode with bit 7 set).
        /// </summary>
        /// <param name="scancode">Atari ST scancode (low 7 bits).</param>
        public void SendKeyUp(byte scancode)
        {
            if (InMonitoringMode) return;
            _wake?.Invoke();
            QueueRecord((byte)(scancode | 0x80));
        }

        /// <summary>
        /// Send a relative mouse movement packet.
        /// Format: header byte (0xF8 | button_bits), dx, dy.
        /// </summary>
        /// <param name="dx">Horizontal movement, clamped to signed byte range.</param>
        /// <param name="dy">Vertical movement, clamped to signed byte range.</param>
        /// <param name="leftBtn">Left mouse button state.</param>
        /// <param name="rightBtn">Right mouse button state.</param>
        public void SendMousePacket(int dx, int dy, bool leftBtn, bool rightBtn)
        {
            if (!_mouseEnabled) return;

            _wake?.Invoke();
            byte buttons = 0;
            if (leftBtn) buttons |= 0x02;
            if (rightBtn) buttons |= 0x01;

            // Apply the Y-axis origin convention (0x0F/0x10) BEFORE clamping, so a
            // "Y=0 at bottom" host sees an inverted dy exactly like real silicon.
            dy *= _mouseYAxis;

            // Clamp deltas to signed byte range
            if (dx > 127) dx = 127;
            if (dx < -128) dx = -128;
            if (dy > 127) dy = 127;
            if (dy < -128) dy = -128;

            QueueRecord((byte)(0xF8 | buttons), (byte)dx, (byte)dy);
        }

        /// <summary>
        /// Update button state for mouse click without movement.
        /// </summary>
        /// <param name="leftBtn">Left mouse button state.</param>
        /// <param name="rightBtn">Right mouse button state.</param>
        public void SendMouseButtons(bool leftBtn, bool rightBtn)
        {
            byte buttons = 0;
            if (leftBtn) buttons |= 0x02;
            if (rightBtn) buttons |= 0x01;

            if (buttons != _mouseButtons)
            {
                _wake?.Invoke();
                _mouseButtons = buttons;
                QueueRecord((byte)(0xF8 | buttons), 0x00, 0x00);   // dx=0, dy=0
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            // Clear any half-received multi-byte command tail.
            _loadBytesRemaining = 0;
            _paramsRemaining = 0;
            _paramCount = 0;
            _pendingCmd = 0;
            ClearOutput();
            _resetPending = false;
            _mouseEnabled = true;
            _mouseButtons = 0;
            _mouseButtonAction = 0;
            _mouseYAxis = 1;           // power-on default: Y=0 at top
            _mouseAccumX = _mouseAccumY = 0;
            _mouseLeft = _mouseRight = false;
            _mousePrevLeft = _mousePrevRight = false;
            _mouseReportCounter = 0;

            // Joysticks: power-on default is event reporting with port 0 a mouse. What is
            // plugged in (_joyData) is not part of the IKBD and stays as it is, so a stick held
            // across a reset is still held.
            ResetJoystickModes();
        }

        // ── Private helpers ──

        // True in the two modes that do nothing but sample the joysticks.
        private bool InMonitoringMode =>
            !_joysticksDisabled
            && (_joystickMode == JoystickMode.Monitoring || _joystickMode == JoystickMode.FireButtonMonitoring);

        // The left mouse button line: port 0 pin 6, which is also joystick 0's fire button.
        private bool LeftLine => _mouseLeft || (_joyData[0] & FireBit) != 0;

        // The right mouse button line: port 0 pin 9, wired to joystick 1's fire button (both are
        // keyboard connector pin K6).
        private bool RightLine => _mouseRight || (_joyData[1] & FireBit) != 0;

        // The record byte %x000yyyy of one joystick as the IKBD reports it now.
        private byte ReportByte(int stick)
        {
            if (stick == 0)
            {
                // Port 0 is not read as a joystick while it is a mouse.
                if (_port0IsMouse) return 0;
                return (byte)((_joyData[0] & DirectionBits) | (LeftLine ? FireBit : 0));
            }

            // Joystick 1's button belongs to the mouse while port 0 is a mouse, unless a MOUSE
            // DISABLE gave it to joystick 1.
            bool ownsButton = !_port0IsMouse || _buttonToJoystick1;
            return (byte)((_joyData[1] & DirectionBits) | (ownsButton && RightLine ? FireBit : 0));
        }

        // A joystick mode command (0x14, 0x15, 0x17, 0x18, 0x19): the new mode, and "Any valid
        // joystick mode command resumes joystick monitoring" after a DISABLE JOYSTICKS (9.21).
        private void EnterJoystickMode(JoystickMode mode)
        {
            _joystickMode = mode;
            _joysticksDisabled = false;
        }

        private void ResetJoystickModes()
        {
            _joystickMode = JoystickMode.EventReporting;
            _joysticksDisabled = false;
            _port0IsMouse = true;
            _buttonToJoystick1 = false;
            _paused = false;
            _monitorIntervalTicks = 0;
            _monitorCounter = 0;
            _fireSampleCounter = 0;
            _fireSamples = 0;
            _fireSampleCount = 0;
            _keycodeAxes[0] = default;
            _keycodeAxes[1] = default;
            _keycodeFire0 = false;
            _keycodeFire1 = false;
            _joyPrev[0] = ReportByte(0);
            _joyPrev[1] = ReportByte(1);
        }

        // 0x17: one sample, "%000000xy" (x joystick 0 fire, y joystick 1 fire) then "%nnnnmmmm"
        // (nnnn joystick 0, mmmm joystick 1) (section 9.18).
        private void QueueMonitoringSample()
        {
            byte buttons = (byte)((LeftLine ? 0x02 : 0) | (RightLine ? 0x01 : 0));
            byte sticks = (byte)(((_joyData[0] & DirectionBits) << 4) | (_joyData[1] & DirectionBits));
            QueueRecord(buttons, sticks);
        }

        // 0x18: one sample of joystick 1's fire button; eight make a byte, "the first sample is
        // the MSB" (section 9.19). Atari ST Internals says the opposite ("bit 7 is the most
        // recent"); this follows the Atari document, see Nuget/BUGS.md.
        private void SampleFireButton()
        {
            _fireSamples = (_fireSamples << 1) | (RightLine ? 1 : 0);
            if (++_fireSampleCount == 8)
            {
                QueueRecord((byte)_fireSamples);
                _fireSamples = 0;
                _fireSampleCount = 0;
            }
        }

        // 0x19 keycode mode: joystick 0 as cursor keys, and the fire buttons as the keys 0x74 and
        // 0x75 (sections 5.5 and 9.20). Runs once a scan; elapsed is the time since the last scan.
        private void ScanKeycodeJoystick(int elapsed)
        {
            if (_joysticksDisabled || _joystickMode != JoystickMode.Keycode || _paused) return;

            byte directions = (byte)(_joyData[0] & DirectionBits);
            ScanKeycodeAxis(ref _keycodeAxes[0], directions, DirectionLeft, ScanLeftArrow, DirectionRight, ScanRightArrow,
                _keycodeParams[0], _keycodeParams[2], _keycodeParams[4], elapsed);
            ScanKeycodeAxis(ref _keycodeAxes[1], directions, DirectionUp, ScanUpArrow, DirectionDown, ScanDownArrow,
                _keycodeParams[1], _keycodeParams[3], _keycodeParams[5], elapsed);

            // The fire buttons "produce pseudo key scan codes": a key's make code when it closes
            // and its break code when it opens (section 3).
            bool fire0 = LeftLine;
            if (fire0 != _keycodeFire0)
            {
                QueueRecord(fire0 ? ScanJoystick0Fire : (byte)(ScanJoystick0Fire | 0x80));
                _keycodeFire0 = fire0;
            }
            bool fire1 = RightLine;
            if (fire1 != _keycodeFire1)
            {
                QueueRecord(fire1 ? ScanJoystick1Fire : (byte)(ScanJoystick1Fire | 0x80));
                _keycodeFire1 = fire1;
            }
        }

        // One axis of keycode mode (section 9.20): "On initial closure, a keystroke pair
        // (make/break) is generated. Then up to Rn tenths of seconds later, keystroke pairs are
        // generated every Tn tenths of seconds. After the Rn breakpoint is reached, keystroke
        // pairs are generated every Vn tenths of seconds." With Rn zero only Vn counts.
        private void ScanKeycodeAxis(ref KeycodeAxis axis, byte directions, byte lowBit, byte lowKey, byte highBit, byte highKey,
            byte breakpoint, byte slowInterval, byte fastInterval, int elapsed)
        {
            byte key = 0;
            if ((directions & lowBit) != 0) key = lowKey;
            else if ((directions & highBit) != 0) key = highKey;

            if (key == 0)
            {
                axis = default;
                return;
            }

            if (key != axis.Key)
            {
                axis.Key = key;
                axis.HeldTicks = 0;
                axis.SinceKeyTicks = 0;
                QueueKeyPair(key);
                return;
            }

            axis.HeldTicks += elapsed;
            axis.SinceKeyTicks += elapsed;
            bool beforeBreakpoint = breakpoint != 0 && axis.HeldTicks < breakpoint * TicksPerTenth;
            int interval = beforeBreakpoint ? slowInterval : fastInterval;
            if (interval == 0)
            {
                // The document gives no meaning to an interval of 0 (Nuget/BUGS.md "Atari ST IKBD
                // joystick modes, gaps in the protocol document").
                throw new NotSupportedException(
                    "IKBD: SET JOYSTICK KEYCODE MODE (0x19) with a repeat time of 0 is not described in the ikbd protocol document; not modelled.");
            }
            if (axis.SinceKeyTicks >= interval * TicksPerTenth)
            {
                axis.SinceKeyTicks = 0;
                QueueKeyPair(key);
            }
        }

        // "Joystick events produce the make code, immediately followed by the break code".
        private void QueueKeyPair(byte key)
        {
            QueueRecord(key);
            QueueRecord((byte)(key | 0x80));
        }

        // 0x94 / 0x95 / 0x99: 0xF6, the mode's SET command and its parameters, zero padding to
        // eight bytes. A disabled joystick still reports the mode it will return to (0x9A says
        // whether it is disabled).
        private void QueueJoystickModeStatus()
        {
            if (_joystickMode == JoystickMode.Keycode)
            {
                QueueRecord(0xF6, 0x19, _keycodeParams[0], _keycodeParams[1], _keycodeParams[2],
                    _keycodeParams[3], _keycodeParams[4], _keycodeParams[5]);
                return;
            }
            byte mode = _joystickMode == JoystickMode.Interrogation ? (byte)0x15 : (byte)0x14;
            QueueRecord(0xF6, mode, 0, 0, 0, 0, 0, 0);
        }

        private void QueueRecord(params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                _outputQueue.Enqueue(bytes[i]);
            }
            _recordLengths.Enqueue(bytes.Length);
        }

        private void ClearOutput()
        {
            _outputQueue.Clear();
            _recordLengths.Clear();
            _recordBytesLeft = 0;
            _lineTicksLeft = 0;
            _paused = false;
        }

        // One tick of the serial line to the ACIA: the byte on it arrives when its last bit is there,
        // and only then does the next one start. A record that has started is always finished; a new
        // one starts only while output is not paused.
        private void ClockSerialLine()
        {
            if (_lineTicksLeft > 0)
            {
                if (--_lineTicksLeft > 0) return;
                OnSendByte?.Invoke(_lineByte);
            }
            if (_recordBytesLeft == 0)
            {
                if (_paused || _recordLengths.Count == 0) return;
                _recordBytesLeft = _recordLengths.Dequeue();
            }
            _recordBytesLeft--;
            _lineByte = _outputQueue.Dequeue();
            _lineTicksLeft = TicksPerByte;
        }

        /// <summary>
        /// IKBD joystick modes, selected by commands 0x14, 0x15, 0x17, 0x18 and 0x19. DISABLE
        /// JOYSTICKS (0x1A) is a separate switch on top of the mode.
        /// </summary>
        private enum JoystickMode
        {
            /// <summary>0x14 (power-on default) — a record for each opening or closing of a switch.</summary>
            EventReporting,

            /// <summary>0x15 — no records; the host polls with 0x16.</summary>
            Interrogation,

            /// <summary>0x17 — two-byte samples of both joysticks at a set rate.</summary>
            Monitoring,

            /// <summary>0x18 — joystick 1's fire button, eight samples a byte.</summary>
            FireButtonMonitoring,

            /// <summary>0x19 — joystick 0 as cursor keys.</summary>
            Keycode,
        }

        /// <summary>
        /// One axis of joystick 0 in keycode mode: the cursor key held and for how long.
        /// </summary>
        private struct KeycodeAxis
        {
            /// <summary>The cursor key the stick holds on this axis, 0 for none.</summary>
            public byte Key;

            /// <summary>Ticks since the stick closed in this direction.</summary>
            public int HeldTicks;

            /// <summary>Ticks since the last key pair.</summary>
            public int SinceKeyTicks;
        }
    }
}
