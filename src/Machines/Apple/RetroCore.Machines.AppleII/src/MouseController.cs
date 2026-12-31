//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The small processor of the AppleMouse II card: it counts the movements of the mouse, keeps the position inside
    /// its limits and interrupts the 6502 when a picture ends.
    /// </summary>
    /// <remarks>
    /// <para>The program of the real one, a 6805, is not read here. The commands and answers are those that the card's
    /// ROM 342-0270-C sends and takes, and what they mean is in the Apple IIc Technical Reference Manual, chapter 9
    /// and appendix E, which describes the same calls. Two things are in neither: the button
    /// interrupts when it goes down and when it goes up, and the commands of the ROM that are for tests are taken and
    /// have no effect.</para>
    /// <para>It is clocked once for each line of the picture. The ROM sends <c>$50</c> when the last shown line has
    /// passed, and from then on 262 lines are one picture.</para>
    /// </remarks>
    public sealed class MouseController : ISchedulableDevice
    {
        // The high half of a command.
        private const int CommandSetMode = 0x00;
        private const int CommandRead = 0x10;
        private const int CommandServe = 0x20;
        private const int CommandClear = 0x30;
        private const int CommandPosition = 0x40;
        private const int CommandInitialize = 0x50;
        private const int CommandClamp = 0x60;
        private const int CommandHome = 0x70;
        private const int CommandOn = 0x80;
        private const int CommandTime = 0x90;
        private const int CommandTestA = 0xA0;
        private const int CommandMemory = 0xF0;

        // The mode: bit 0 turns the mouse on, the others the interrupts. The same bits say why there was one.
        private const byte ModeOn = 0x01;
        private const byte CauseMovement = 0x02;
        private const byte CauseButton = 0x04;
        private const byte CausePictureEnd = 0x08;

        private const byte StatusButtonDown = 0x80;
        private const byte StatusButtonWasDown = 0x40;
        private const byte StatusMoved = 0x20;

        private const short DefaultLimit = 1023;

        /// <summary>Asks for the interrupt line, or lets it go.</summary>
        /// <param name="asserted">True to ask.</param>
        public delegate void InterruptHandler(bool asserted);

        private readonly InterruptHandler _setInterrupt;
        private readonly byte[] _command = new byte[5];
        private readonly byte[] _answer = new byte[5];
        private int _commandLength;
        private int _answerLength;
        private int _answerAt;

        // Set by the host, on any thread.
        private int _hostX;
        private int _hostY;
        private volatile bool _hostButton;

        private byte _mode;
        private short _x, _y;
        private short _minX, _minY;
        private short _maxX = DefaultLimit, _maxY = DefaultLimit;
        private bool _movedSinceRead;
        private bool _movedInPicture;
        private bool _buttonAtRead;
        private bool _buttonAtPictureEnd;
        private byte _causes;
        private int _line;

        /// <summary>Makes the processor.</summary>
        /// <param name="setInterrupt">Its interrupt line to the 6502.</param>
        public MouseController(InterruptHandler setInterrupt) => _setInterrupt = setInterrupt;

        /// <summary>True while a byte of an answer waits.</summary>
        public bool HasAnswer => _answerAt < _answerLength;

        /// <summary>The byte of the answer that waits; 0 when there is none.</summary>
        public byte Answer => HasAnswer ? _answer[_answerAt] : (byte)0;

        /// <summary>The 6502 has taken the byte.</summary>
        public void TakeAnswer()
        {
            if (HasAnswer) _answerAt++;
        }

        /// <summary>The mouse on the table moves. Any thread may call it.</summary>
        /// <param name="deltaX">To the right.</param>
        /// <param name="deltaY">Towards the user.</param>
        /// <param name="button">True while the button is held.</param>
        public void Move(int deltaX, int deltaY, bool button)
        {
            Interlocked.Add(ref _hostX, deltaX);
            Interlocked.Add(ref _hostY, deltaY);
            _hostButton = button;
        }

        /// <summary>The RESET line: the mouse is off, at 0, and its limits are 0 and 1023.</summary>
        public void Reset()
        {
            _commandLength = 0;
            _answerLength = _answerAt = 0;
            _mode = 0;
            _x = _y = _minX = _minY = 0;
            _maxX = _maxY = DefaultLimit;
            _movedSinceRead = _movedInPicture = _buttonAtRead = _buttonAtPictureEnd = false;
            _line = 0;
            ClearInterrupt();
        }

        /// <summary>The 6502 sends a byte: a command, or one of the bytes that belong to it.</summary>
        /// <param name="value">The byte.</param>
        public void Receive(byte value)
        {
            _command[_commandLength++] = value;
            if (_commandLength < LengthOf(_command[0])) return;
            _commandLength = 0;
            _answerLength = _answerAt = 0;
            Execute(_command[0]);
        }

        private static int LengthOf(byte command) => (command & 0xF0) switch
        {
            CommandPosition or CommandClamp => 5,
            CommandTime => 1 + ((command & 4) != 0 ? 2 : 0) + ((command & 8) != 0 ? 1 : 0),
            CommandTestA => 2,
            CommandMemory => 3 + (command & 1),
            _ => 1,
        };

        private void Execute(byte command)
        {
            TakeMovement();
            switch (command & 0xF0)
            {
                case CommandSetMode:
                    _mode = (byte)(command & 0x0F);
                    break;
                case CommandOn:
                    // What PRINT CHR$(1) sends; PRINT CHR$(0) sends CommandSetMode.
                    _mode = ModeOn;
                    break;
                case CommandRead:
                    SendPosition();
                    break;
                case CommandServe:
                    _answer[_answerLength++] = _causes;
                    ClearInterrupt();
                    break;
                case CommandClear:
                    _x = _y = 0;
                    break;
                case CommandPosition:
                    _x = Word(1, 2);
                    _y = Word(3, 4);
                    break;
                case CommandInitialize:
                    // The ROM takes one byte back and does not look at it.
                    Reset();
                    _answer[_answerLength++] = 0;
                    break;
                case CommandClamp:
                    // The low halves of both limits come first, then the high halves.
                    if ((command & 1) == 0) (_minX, _maxX) = (Word(1, 3), Word(2, 4));
                    else (_minY, _maxY) = (Word(1, 3), Word(2, 4));
                    break;
                case CommandHome:
                    _x = _minX;
                    _y = _minY;
                    break;
                case CommandMemory:
                    _answer[_answerLength++] = 0;
                    break;
            }
        }

        private short Word(int low, int high) => (short)(_command[low] | (_command[high] << 8));

        private void SendPosition()
        {
            bool button = _hostButton;
            _answer[0] = (byte)_x;
            _answer[1] = (byte)(_x >> 8);
            _answer[2] = (byte)_y;
            _answer[3] = (byte)(_y >> 8);
            _answer[4] = (byte)((button ? StatusButtonDown : 0) | (_buttonAtRead ? StatusButtonWasDown : 0) | (_movedSinceRead ? StatusMoved : 0));
            _answerLength = 5;
            _buttonAtRead = button;
            _movedSinceRead = false;
        }

        // Adds what the host has moved. A mouse that is off does not count.
        private void TakeMovement()
        {
            int dx = Interlocked.Exchange(ref _hostX, 0);
            int dy = Interlocked.Exchange(ref _hostY, 0);
            if ((dx | dy) == 0 || (_mode & ModeOn) == 0) return;
            _x = Clamp(_x + dx, _minX, _maxX);
            _y = Clamp(_y + dy, _minY, _maxY);
            _movedSinceRead = _movedInPicture = true;
        }

        private static short Clamp(int value, short min, short max) => (short)Math.Max(Math.Min(value, max), min);

        /// <summary>One line of the picture has passed.</summary>
        /// <param name="tick">The scheduler's tick.</param>
        public void Clock(in SchedulerTick tick)
        {
            if (++_line < AppleIIClock.LinesPerPicture) return;
            _line = 0;
            TakeMovement();

            bool button = _hostButton;
            byte causes = CausePictureEnd;
            if (_movedInPicture) causes |= CauseMovement;
            if (button != _buttonAtPictureEnd) causes |= CauseButton;
            _movedInPicture = false;
            _buttonAtPictureEnd = button;

            causes &= _mode;
            if (causes == 0) return;
            _causes |= causes;
            _setInterrupt(true);
        }

        private void ClearInterrupt()
        {
            _causes = 0;
            _setInterrupt(false);
        }
    }
}
