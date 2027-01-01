//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Atari.IKBD
{
    /// <summary>
    /// Takes a byte that has arrived at the computer's end of the keyboard line.
    /// </summary>
    /// <param name="data">
    /// The byte.
    /// </param>
    public delegate void IKBDByteSent(byte data);

    /// <summary>
    /// The intelligent keyboard of the Atari ST: keys, mouse, two joysticks and a clock behind one serial line.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from these documents, named in the comments by the word in front:
    /// </para>
    ///  - Protocol: Atari Corp., "Intelligent Keyboard (ikbd) Protocol", revised 26 February 1985. The page numbers are
    ///    its own.
    ///  - Hitachi: "HD6301/HD6303 Series Handbook", U07, 1989.
    ///  - Drawing: Atari's circuit drawings of the Mega ST keyboard, C100264 and C100069, 1987.
    /// <para>
    /// The commands are carried out here directly. The HD6301V1 processor in the keyboard and its program are not
    /// emulated, so CONTROLLER EXECUTE (Protocol page 16) does nothing: a program that loads its own code into the
    /// keyboard does not work.
    /// </para>
    /// <para>
    /// This file takes the commands, IKBDController.Reports.cs makes the reports, and IKBDController.Sleep.cs has the
    /// time: the line, the scan and the scheduler.
    /// </para>
    /// <para><b>Where the protocol is silent</b></para>
    ///  - How often the mouse, buttons and joysticks are looked at. It is every 10 ms here.
    ///  - How long the self-test takes: "within 300 mS" (page 6) is only the longest time.
    ///    It is 100 ms here, a round number inside that limit and not a measured one.
    ///  - How many bytes can wait to be sent: "up to the maximum supported by the microcontroller" (page 11). There is
    ///    room for 4096 here, more than in the real one, so that text typed by the host is not lost. A report that
    ///    does not fit is dropped whole.
    ///  - What the time-of-day clock shows at power-up. It is 00-00-00 00:00:00 here until a program sets it.
    ///  - Which bits of a joystick report are which direction. <see cref="SetJoystick"/> says what is used.
    /// </remarks>
    [Chip(1_000_000,
        Name = "IKBD",
        Manufacturer = "Hitachi",
        Description = "Atari ST intelligent keyboard — HD6301V1 with keys, mouse, two joysticks and a clock on a serial line",
        PartNumber = "HD6301V1",
        Year = 1985)]
    public sealed partial class IKBDController : ChipBase
    {
        // Commands (Protocol section 9).
        private const byte ButtonAction = 0x07;
        private const byte RelativeMouse = 0x08;
        private const byte AbsoluteMouse = 0x09;
        private const byte KeycodeMouse = 0x0A;
        private const byte MouseThreshold = 0x0B;
        private const byte MouseScale = 0x0C;
        private const byte InterrogateMouse = 0x0D;
        private const byte LoadMousePosition = 0x0E;
        private const byte OriginAtBottom = 0x0F;
        private const byte OriginAtTop = 0x10;
        private const byte Resume = 0x11;
        private const byte DisableMouse = 0x12;
        private const byte Pause = 0x13;
        private const byte JoystickEvents = 0x14;
        private const byte JoystickInterrogation = 0x15;
        private const byte InterrogateJoysticks = 0x16;
        private const byte JoystickMonitoring = 0x17;
        private const byte FireMonitoring = 0x18;
        private const byte JoystickKeycodes = 0x19;
        private const byte DisableJoysticks = 0x1A;
        private const byte SetClock = 0x1B;
        private const byte InterrogateClock = 0x1C;
        private const byte MemoryLoad = 0x20;
        private const byte MemoryRead = 0x21;
        private const byte ControllerExecute = 0x22;
        private const byte ResetCommand = 0x80;
        private const byte Inquiry = 0x80;          // ORed with a SET command (Protocol page 17)

        // The RAM of the HD6301V1: 128 bytes from $0080 (Hitachi, memory map of the HD6301V1).
        private const int RamStart = 0x80;
        private const int RamSize = 0x80;

        // MEMORY LOAD is the longest command: address, count and up to 255 data bytes.
        private readonly byte[] _command = new byte[4 + 255];
        private readonly byte[] _ram = new byte[RamSize];
        private int _commandLength;
        private int _commandNeeds;

        // Mouse settings. The defaults are in SetDefaults.
        private byte _mouseMode;
        private bool _mouseEnabled;
        private byte _buttonAction;
        private bool _originAtBottom;
        private byte _thresholdX;
        private byte _thresholdY;
        private byte _scaleX;
        private byte _scaleY;
        private byte _keycodeStepX;
        private byte _keycodeStepY;
        private int _maxX;
        private int _maxY;

        // Joystick settings.
        private byte _joystickMode;
        private bool _joysticksEnabled;
        private readonly byte[] _keycodeTimes = new byte[6];    // RX, RY, TX, TY, VX, VY

        private bool _paused;

        /// <summary>
        /// Raised for each byte when its stop bit has reached the computer.
        /// </summary>
        public event IKBDByteSent? OnSendByte;

        /// <summary>
        /// Makes the keyboard in its power-up state. It sends nothing before <see cref="PowerOn"/> or a command.
        /// </summary>
        /// <param name="name">
        /// The name shown in logs and chip lists.
        /// </param>
        public IKBDController(string name = "AtariST-IKBD")
        {
            Name = name;
            SetDefaults();
        }

        /// <summary>
        /// True while port 0 is read as a mouse, false while it is read as joystick 0.
        /// </summary>
        /// <remarks>
        /// "After any joystick command, the ikbd assumes that joysticks are connected to both Joystick0 and Joystick1.
        /// Any mouse command (except MOUSE DISABLE) then causes port 0 to again be scanned as if it were a mouse"
        /// (Protocol page 5).
        /// </remarks>
        public bool Port0IsMouse { get; private set; }

        private bool Monitoring => _joysticksEnabled && _joystickMode is JoystickMonitoring or FireMonitoring;

        /// <summary>
        /// Puts the keyboard in its power-up state without a self-test and without sending anything.
        /// </summary>
        /// <remarks>
        /// Bytes waiting to be sent are gone. What the host holds down stays down, and the time-of-day clock goes on:
        /// a reset "does not affect the time-of-day clock" (Protocol page 6).
        /// </remarks>
        public override void Reset()
        {
            _wake?.Invoke();
            SetDefaults();
        }

        /// <summary>
        /// Does the self-test of power-up: the version code follows, then the keys that are down.
        /// </summary>
        public void PowerOn()
        {
            _wake?.Invoke();
            SelfTest();
        }

        /// <summary>
        /// Takes a byte from the computer.
        /// </summary>
        /// <param name="data">
        /// The byte: a command, or the next parameter of one.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Thrown for joystick monitoring with a rate of 0, for which the protocol gives no meaning.
        /// </exception>
        public void ReceiveFromHost(byte data)
        {
            _wake?.Invoke();
            if (_commandLength == 0) _commandNeeds = 1 + ParameterCount(data);
            _command[_commandLength++] = data;

            // The third parameter of MEMORY LOAD says how many data bytes follow.
            if (_command[0] == MemoryLoad && _commandLength == 4) _commandNeeds = 4 + data;
            if (_commandLength < _commandNeeds) return;

            _commandLength = 0;
            CarryOut();
        }

        /// <summary>
        /// A key goes down: its make code is sent.
        /// </summary>
        /// <param name="scancode">
        /// The code from the protocol's appendix A, 1 to $7F.
        /// </param>
        public void SendKeyDown(byte scancode)
        {
            _wake?.Invoke();
            int key = scancode & 0x7F;
            _keysDown[key] = true;
            SendKey((byte)key);
        }

        /// <summary>
        /// A key comes up: its break code is sent, "obtained by ORing 0x80 with the make code" (Protocol page 1).
        /// </summary>
        /// <param name="scancode">
        /// The code from the protocol's appendix A, 1 to $7F.
        /// </param>
        public void SendKeyUp(byte scancode)
        {
            _wake?.Invoke();
            int key = scancode & 0x7F;
            _keysDown[key] = false;
            SendKey((byte)(key | BreakBit));
        }

        /// <summary>
        /// The host's mouse has moved or a button has changed. The next scan reports it.
        /// </summary>
        /// <param name="dx">
        /// Movement to the right, in clicks of the mouse.
        /// </param>
        /// <param name="dy">
        /// Movement towards the user, in clicks of the mouse.
        /// </param>
        /// <param name="leftBtn">
        /// The left button is down.
        /// </param>
        /// <param name="rightBtn">
        /// The right button is down.
        /// </param>
        public void AccumulateMouse(int dx, int dy, bool leftBtn, bool rightBtn)
        {
            _wake?.Invoke();

            // A second button change before the scan would hide the first: a click shorter than a scan.
            if (leftBtn != _leftButton || rightBtn != _rightButton) ReportButtons();
            Move(dx, dy);
            _leftButton = leftBtn;
            _rightButton = rightBtn;
        }

        /// <summary>
        /// Moves the mouse and reports it at once, without waiting for the scan or the threshold.
        /// </summary>
        /// <param name="dx">
        /// Movement to the right, in clicks of the mouse.
        /// </param>
        /// <param name="dy">
        /// Movement towards the user, in clicks of the mouse.
        /// </param>
        /// <param name="leftBtn">
        /// The left button is down.
        /// </param>
        /// <param name="rightBtn">
        /// The right button is down.
        /// </param>
        public void SendMousePacket(int dx, int dy, bool leftBtn, bool rightBtn)
        {
            _wake?.Invoke();
            _leftButton = leftBtn;
            _rightButton = rightBtn;
            Move(dx, dy);
            if (MouseIsRead && _mouseMode == RelativeMouse && !ButtonsAreKeys)
            {
                NoteButtons();
                SendMotion();
                return;
            }

            ReportButtons();
            if (MouseIsRead && _mouseMode == RelativeMouse) SendMotion();
        }

        /// <summary>
        /// Sets the mouse buttons and reports a change at once.
        /// </summary>
        /// <param name="leftBtn">
        /// The left button is down.
        /// </param>
        /// <param name="rightBtn">
        /// The right button is down.
        /// </param>
        public void SendMouseButtons(bool leftBtn, bool rightBtn)
        {
            _wake?.Invoke();
            _leftButton = leftBtn;
            _rightButton = rightBtn;
            ReportButtons();
        }

        /// <summary>
        /// Sets the switches of a joystick. The next scan sees them.
        /// </summary>
        /// <remarks>
        /// The report has the trigger in bit 7 and the stick in bits 3-0 (Protocol page 4); which of the four is which
        /// direction is not written there. Bit 0 is up, bit 1 down, bit 2 left and bit 3 right here, the order in which
        /// the pins of the joystick socket are numbered.
        /// </remarks>
        /// <param name="stick">
        /// 0 for the mouse socket, 1 for the joystick socket. Other numbers are ignored.
        /// </param>
        /// <param name="state">
        /// The switches: up $01, down $02, left $04, right $08, fire $80.
        /// </param>
        public void SetJoystick(int stick, byte state)
        {
            if (stick is not (0 or 1)) return;
            _wake?.Invoke();
            _sticks[stick] = (byte)(state & (Fire | Directions));
        }

        /// <summary>
        /// The number of bytes that follow a command byte (Protocol section 9).
        /// </summary>
        private static int ParameterCount(byte command)
        {
            switch (command)
            {
                case ButtonAction: return 1;
                case AbsoluteMouse: return 4;
                case KeycodeMouse: return 2;
                case MouseThreshold: return 2;
                case MouseScale: return 2;
                case LoadMousePosition: return 5;
                case JoystickMonitoring: return 1;
                case JoystickKeycodes: return 6;
                case SetClock: return 6;
                case MemoryLoad: return 3;
                case MemoryRead: return 2;
                case ControllerExecute: return 2;
                case ResetCommand: return 1;
                default: return 0;
            }
        }

        private void SetDefaults()
        {
            // Protocol page 5, section 8, and the pages of the single commands.
            _mouseMode = RelativeMouse;
            _mouseEnabled = true;
            _buttonAction = 0;
            _originAtBottom = false;
            _thresholdX = 1;
            _thresholdY = 1;
            _scaleX = 1;        // the default scale is not given; 1 leaves the clicks as they are
            _scaleY = 1;
            _keycodeStepX = 1;
            _keycodeStepY = 1;
            _maxX = 0;
            _maxY = 0;
            _joystickMode = JoystickEvents;
            _joysticksEnabled = true;
            for (int i = 0; i < _keycodeTimes.Length; i++) _keycodeTimes[i] = 0;
            Port0IsMouse = true;
            _paused = false;
            _commandLength = 0;

            ClearLine();
            _absoluteX = 0;
            _absoluteY = 0;
            _buttonsSinceReport = 0;
            StartFromWiresAsTheyAre();
            StartJoystickMode();
        }

        /// <summary>
        /// Sends the version code after the time of the self-test, and a break code for each key that is down.
        /// </summary>
        /// <remarks>
        /// "The first release of the ikbd is version 0xF0, should there be a second release it will be 0xF1" (Protocol
        /// page 5). This is the second.
        /// </remarks>
        private void SelfTest()
        {
            ClearLine();
            _lineFreeAt = _now + SelfTestTicks;
            Send(VersionCode);
            for (int key = 1; key < _keysDown.Length; key++)
            {
                if (_keysDown[key]) Send((byte)(key | BreakBit));
            }
        }

        private void CarryOut()
        {
            byte command = _command[0];
            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                Logger.Log($"[{Name}] command {command:X2}, {_commandNeeds - 1} parameter bytes", Logger.LogLevel.Device);

            if (command == ResetCommand)
            {
                // Another byte than 01 "is ignored (and causes the 0x80 to be ignored)" (Protocol page 6).
                if (_command[1] != 0x01) return;
                SetDefaults();
                SelfTest();
                return;
            }

            // "Any command received by the ikbd after its output has been paused also causes an implicit RESUME" (page 10).
            if (_paused && command != Pause)
            {
                _paused = false;
                StartSampling();
            }

            if ((command & Inquiry) != 0)
            {
                AnswerInquiry((byte)(command & ~Inquiry));
                return;
            }

            int wiresBefore = WiresInUse();
            if (command is >= ButtonAction and <= OriginAtTop)
            {
                Port0IsMouse = true;
                CarryOutMouse(command);
            }
            else if (command is >= JoystickEvents and <= DisableJoysticks)
            {
                Port0IsMouse = false;
                CarryOutJoystick(command, wiresBefore);
                return;
            }
            else
            {
                CarryOutOther(command);
            }

            if (WiresInUse() != wiresBefore) StartFromWiresAsTheyAre();
        }

        private void CarryOutMouse(byte command)
        {
            switch (command)
            {
                case ButtonAction:
                    _buttonAction = (byte)(_command[1] & 0x07);
                    break;
                case RelativeMouse:
                    StartMouseMode(command);
                    break;
                case AbsoluteMouse:
                    StartMouseMode(command);
                    _maxX = Word(1);
                    _maxY = Word(3);
                    _absoluteX = 0;        // "Resets the ikbd maintained X and Y coordinates" (Protocol page 8)
                    _absoluteY = 0;
                    _buttonsSinceReport = 0;
                    break;
                case KeycodeMouse:
                    StartMouseMode(command);
                    _keycodeStepX = AtLeastOne(_command[1]);
                    _keycodeStepY = AtLeastOne(_command[2]);
                    break;
                case MouseThreshold:
                    _thresholdX = AtLeastOne(_command[1]);
                    _thresholdY = AtLeastOne(_command[2]);
                    break;
                case MouseScale:
                    _scaleX = AtLeastOne(_command[1]);
                    _scaleY = AtLeastOne(_command[2]);
                    break;
                case InterrogateMouse:
                    // "Valid when in the ABSOLUTE MOUSE POSITIONING mode" (Protocol page 9).
                    if (MouseIsRead && _mouseMode == AbsoluteMouse) SendAbsolutePosition();
                    break;
                case LoadMousePosition:
                    _absoluteX = Math.Min(Word(2), _maxX);
                    _absoluteY = Math.Min(Word(4), _maxY);
                    break;
                case OriginAtBottom:
                    _originAtBottom = true;
                    break;
                case OriginAtTop:
                    _originAtBottom = false;
                    break;
            }
        }

        /// <summary>
        /// One of the three mouse modes. Each also turns a disabled mouse on again (Protocol page 11) and ends the two
        /// monitoring modes, which last "until reset or commanded into another mode" (page 4).
        /// </summary>
        private void StartMouseMode(byte mode)
        {
            if (Monitoring)
            {
                _joystickMode = JoystickEvents;
                StartJoystickMode();
            }

            _mouseMode = mode;
            _mouseEnabled = true;
            _moveX = 0;
            _moveY = 0;
        }

        private void CarryOutJoystick(byte command, int wiresBefore)
        {
            byte modeBefore = _joystickMode;
            bool enabledBefore = _joysticksEnabled;
            switch (command)
            {
                case InterrogateJoysticks:
                    break;
                case DisableJoysticks:
                    if (Monitoring) _joystickMode = JoystickEvents;
                    _joysticksEnabled = false;
                    break;
                default:
                    if (command == JoystickMonitoring && _command[1] == 0)
                        throw new NotSupportedException("Joystick monitoring with a rate of 0 has no meaning in the ikbd protocol.");
                    if (command == JoystickMonitoring) _sampleTicks = _command[1] * HundredthTicks;
                    if (command == JoystickKeycodes) Array.Copy(_command, 1, _keycodeTimes, 0, _keycodeTimes.Length);
                    _joystickMode = command;
                    _joysticksEnabled = true;
                    break;
            }

            if (WiresInUse() != wiresBefore) StartFromWiresAsTheyAre();
            if (_joystickMode != modeBefore || _joysticksEnabled != enabledBefore || command is JoystickMonitoring or JoystickKeycodes)
                StartJoystickMode();

            // "Valid in either the JOYSTICK EVENT REPORTING mode or the JOYSTICK INTERROGATION MODE" (Protocol page 12).
            if (command == InterrogateJoysticks && _joysticksEnabled && _joystickMode is JoystickEvents or JoystickInterrogation)
                Send(0xFD, JoystickState(0), JoystickState(1));
        }

        private void CarryOutOther(byte command)
        {
            switch (command)
            {
                case Pause:
                    _paused = true;
                    break;
                case DisableMouse:
                    _mouseEnabled = false;
                    break;
                case SetClock:
                    SetTimeOfDay();
                    break;
                case InterrogateClock:
                    SendTimeOfDay();
                    break;
                case MemoryLoad:
                    for (int i = 0; i < _command[3]; i++)
                    {
                        int offset = Word(1) + i - RamStart;
                        if ((uint)offset < RamSize) _ram[offset] = _command[4 + i];
                    }

                    break;
                case MemoryRead:
                    // Only the RAM is known here. The registers and the program ROM of the processor read as 0.
                    BeginReport(0xF6, MemoryLoad);
                    for (int i = 0; i < 6; i++)
                    {
                        int offset = Word(1) + i - RamStart;
                        AddToReport((uint)offset < RamSize ? _ram[offset] : (byte)0);
                    }

                    EndReport();
                    break;
                case ControllerExecute:
                    if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                        Logger.Log($"[{Name}] program at ${Word(1):X4} is not carried out", Logger.LogLevel.Device);
                    break;
            }

            // RESUME has done its work already, and codes that are not in the protocol "perform no operation" (page 6).
        }

        /// <summary>
        /// Answers a status inquiry with the command that would set the same state, padded with zeros to 8 bytes
        /// (Protocol pages 17 and 18).
        /// </summary>
        private void AnswerInquiry(byte setting)
        {
            // "Not valid if the ikbd is in JOYSTICK MONITORING mode or FIRE BUTTON MONITORING mode" (page 18).
            if (Monitoring) return;

            switch (setting)
            {
                case ButtonAction:
                    SendStatus(ButtonAction, _buttonAction);
                    break;
                case RelativeMouse:
                case AbsoluteMouse:
                case KeycodeMouse:
                    if (_mouseMode == AbsoluteMouse)
                        SendStatus(AbsoluteMouse, (byte)(_maxX >> 8), (byte)_maxX, (byte)(_maxY >> 8), (byte)_maxY);
                    else if (_mouseMode == KeycodeMouse) SendStatus(KeycodeMouse, _keycodeStepX, _keycodeStepY);
                    else SendStatus(RelativeMouse);
                    break;
                case MouseThreshold:
                    SendStatus(MouseThreshold, _thresholdX, _thresholdY);
                    break;
                case MouseScale:
                    SendStatus(MouseScale, _scaleX, _scaleY);
                    break;
                case OriginAtBottom:
                case OriginAtTop:
                    SendStatus(_originAtBottom ? OriginAtBottom : OriginAtTop);
                    break;
                case DisableMouse:
                    SendStatus(_mouseEnabled ? (byte)0 : DisableMouse);
                    break;
                case JoystickEvents:
                case JoystickInterrogation:
                case JoystickKeycodes:
                    if (_joystickMode == JoystickKeycodes) SendStatus(JoystickKeycodes, _keycodeTimes);
                    else SendStatus(_joystickMode);
                    break;
                case DisableJoysticks:
                    SendStatus(_joysticksEnabled ? (byte)0 : DisableJoysticks);
                    break;
            }
        }

        // The protocol asks for "positive integers". A 0 would mean no distance at all and counts as 1.
        private static byte AtLeastOne(byte value) => value == 0 ? (byte)1 : value;

        private int Word(int index) => (_command[index] << 8) | _command[index + 1];
    }
}
