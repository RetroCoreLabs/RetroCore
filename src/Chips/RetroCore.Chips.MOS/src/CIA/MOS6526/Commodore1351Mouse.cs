//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The Commodore 1351 mouse, plugged into control port 1 or 2 of a Commodore 64 or 128.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> "Commodore 1351 Mouse User's Guide", part 2 "Proportional Mouse
    /// Developer's Guide" (sections 2.2 to 2.4, the driver listings of appendix A and B, and the
    /// pin table of appendix C), called "the manual" below; and the GEOS driver
    /// <c>input/mse1351.s</c> of the GEOS source, the program this model has to satisfy.</para>
    /// <para><b>Proportional mode</b> (the mode the mouse powers up in, manual 2.1 and 2.3).</para>
    ///  - The mouse keeps a position counter for each direction and puts "the position of the
    ///    mouse MOD 64" on the POT X and POT Y lines "every 512 microsecond". The SID register
    ///    then holds: bit 7 "a don't care bit", bits 6 to 1 the position modulo 64, bit 0 "a
    ///    special (noise) bit".
    ///  - The left button is the joystick FIRE line of the port, the right button the joystick
    ///    UP line (manual 2.3 points 2 and 3; pin table: pin 6 and pin 1).
    /// <para><b>The byte this model shows</b> for a counter value c (0 to 63) is
    /// <c>$40 + 2 * ((c + 32) modulo 64)</c> (<see cref="PotValue"/>): $80 for counter 0, up to
    /// $BE for 31, then $40 for 32 up to $7E for 63. OUR CHOICE where the manual leaves it open:
    ///  - bit 0 (noise) always reads 0;
    ///  - the bytes stay in $40 to $BE, the middle half of the converter's range, so bit 7
    ///    changes as the counter goes round. The manual only hints at the real range ("it is
    ///    possible for the POT register to oscillate between $80 and $7F", so bit 7 does move
    ///    with the position on the real mouse); the range $40 to $BF is not measured;
    ///  - a new mouse (counter 0) shows $80, whose low 7 bits are 0. What the real counters hold
    ///    at power-up is unknown. With $80 a driver whose saved "old" byte starts at 0 (GEOS:
    ///    <c>mseX: .byte 0</c>) reads no movement the first time, so the pointer does not jump
    ///    when the driver starts.
    /// Both drivers (the manual's MOVCHK and the GEOS CountDelta) subtract the old byte from the
    /// new one and keep 7 bits, so apart from that first read neither can see where the range
    /// starts.</para>
    /// <para><b>Directions.</b> Moving the mouse to the right counts X up: both drivers add the X
    /// difference to the pointer's X. Moving the mouse AWAY from the user counts Y up: both
    /// drivers subtract the Y difference from the pointer's Y (manual: "DECREASE Y FOR INCREASE
    /// IN POT"; GEOS label UM_7: <c>sec / eor #$ff / adc mouseYPos</c>), and screen Y grows
    /// downwards. That the real mouse counts Y up when pushed away is INFERRED from those two
    /// drivers (a pointer has to go up when the mouse is pushed away); the manual does not say it
    /// in words. <see cref="Move"/> takes host movement (right and down positive) and turns the
    /// Y sign round.</para>
    /// <para><b>How far the mouse may move between two reads.</b> Both drivers work out
    /// (new - old) AND $7F and take $00 to $3F as forwards, $40 to $7F as backwards. In counts
    /// that is +31 to -32: a movement of +32 counts between two reads is read as -32. So the
    /// counter here never moves faster than one count every <see cref="SamplesPerCount"/> samples
    /// of 512 microseconds; what the host moved beyond that waits (<see cref="PendingX"/>,
    /// <see cref="PendingY"/>) and is counted out on the following samples. With the default of
    /// 2 that is 31 counts in 31.7 ms, more than one screen frame (20 ms at 50 Hz), which is how
    /// often GEOS and the manual's driver read. The real mouse has no such limit: moved too fast
    /// it is simply misread. OUR CHOICE.</para>
    /// <para><b>Why a tick and not "on every read".</b> The paddle value reaches the SID by
    /// being pushed (<see cref="CommodorePaddleSwitch.SetPort"/>, then
    /// <c>MOS6581.SetPotInputs</c>); the SID does not ask anyone when $D419 is read, so the
    /// mouse cannot know about a read. The real mouse also changes its value in step with the
    /// SID's 512-cycle conversion and not with the program's reads. The machine therefore calls
    /// <see cref="Sample"/> (or registers the mouse with its scheduler) once every 512 CPU clock
    /// cycles.</para>
    /// <para><b>Joystick mode</b> (manual 2.2: chosen on the real mouse by holding the right
    /// button while the computer is switched on; here <see cref="JoystickMode"/>, because a
    /// machine reset is not a power-up of the mouse). Movement "activates the appropriate
    /// joystick lines for a period of 20 ms", the left button is FIRE, and the right button is
    /// on the POT X line: "a number &lt; $80" while held, "&gt;= $80" when not. OUR CHOICE
    /// where the manual gives no number: $00 and $FF for the right button; POT Y reads $FF (the
    /// pin table lists pin 5 as unused in this mode); every count of movement starts the 20 ms
    /// again; how much movement the real mouse needs for one pulse is unknown.</para>
    /// <para><b>Not modelled.</b> The noise bit; the manual's caution (2.4) that the POT lines
    /// must have been connected to the mouse for more than 1.6 ms before the value is valid
    /// (here the value is there at once, see <see cref="CommodorePaddleSwitch"/>).</para>
    /// <para>All calls come from the machine's own thread (the host hands pointer movement over
    /// on that thread), so nothing here is locked. Nothing is allocated after construction.</para>
    /// </remarks>
    public sealed class Commodore1351Mouse : ISchedulableDevice
    {
        // ── Fields ──

        private readonly CommodorePaddleSwitch _paddles;

        // 0 = not plugged in, 1 or 2 = the control port.
        private int _port;

        // The two position counters, 0 to 63.
        private int _countX;
        private int _countY;

        // Movement not yet counted, in counts, already in the counter's direction
        // (X: right is up, Y: away from the user is up).
        private int _pendingX;
        private int _pendingY;

        private bool _leftButton;
        private bool _rightButton;
        private bool _joystickMode;

        private int _samplesPerCount = DefaultSamplesPerCount;
        private int _samplesSinceCount;

        // Joystick mode: samples each direction line stays low for.
        private int _holdUp;
        private int _holdDown;
        private int _holdLeft;
        private int _holdRight;

        // The line levels last reported, so LinesChanged fires on a change only.
        private byte _lineMask = AllLinesHigh;

        // ── Constants ──

        /// <summary>
        /// CPU clock cycles between two samples: the mouse sends its position "every 512
        /// microsecond" (manual 2.3), in step with the SID, whose converters take a new reading
        /// "every 512 (phi-2) clock cycles" (6581 specification, Programmer's Reference Guide
        /// p.469). Register the mouse at the CPU clock divided by this.
        /// </summary>
        public const int CyclesPerSample = 512;

        /// <summary>
        /// The largest number of counts between two reads that the drivers still read with the
        /// right sign: (new - old) AND $7F below $40, less the noise bit, is 0 to 31 counts
        /// (manual MOVCHK; GEOS <c>CountDelta</c>). Backwards the limit is 32.
        /// </summary>
        public const int MaxCountsPerRead = 31;

        /// <summary>The default of <see cref="SamplesPerCount"/>.</summary>
        public const int DefaultSamplesPerCount = 2;

        /// <summary>
        /// The most movement kept waiting in one direction, in counts; more is dropped. OUR
        /// CHOICE: at the default speed this is about half a second of pointer travel, and a
        /// pointer that keeps going for longer after the hand has stopped is worse than a
        /// shortened flick.
        /// </summary>
        public const int MaxPendingCounts = 512;

        /// <summary>The lowest byte the mouse shows, for counter value 32 (our choice, see the class remarks).</summary>
        public const byte PotBase = 0x40;

        /// <summary>The FIRE line of a control port, CIA bit 4: the left button.</summary>
        public const byte FireLine = 0x10;

        /// <summary>The UP line of a control port, CIA bit 0: the right button in proportional mode.</summary>
        public const byte UpLine = 0x01;

        /// <summary>The DOWN line of a control port, CIA bit 1.</summary>
        public const byte DownLine = 0x02;

        /// <summary>The LEFT line of a control port, CIA bit 2.</summary>
        public const byte LeftLine = 0x04;

        /// <summary>The RIGHT line of a control port, CIA bit 3.</summary>
        public const byte RightLine = 0x08;

        /// <summary>
        /// Joystick mode: samples a direction line stays low after a count of movement. The
        /// manual says 20 ms; 39 samples of 512 microseconds are 19.97 ms.
        /// </summary>
        public const int JoystickHoldSamples = 39;

        private const byte AllLinesHigh = 0xFF;
        private const int CounterMask = 0x3F;

        // Counter 0 shows the byte of step 32 of the range, $80 (see the class remarks).
        private const int CounterZeroOffset = 32;

        // ── Delegates ──

        /// <summary>
        /// Tells the machine that the joystick lines of the mouse changed (a button, or a
        /// direction line in joystick mode), so it drives the control ports again.
        /// </summary>
        /// <param name="mouse">The mouse.</param>
        public delegate void LinesChangedHandler(Commodore1351Mouse mouse);

        // ── Events ──

        /// <summary>Raised when <see cref="LineMask"/> or <see cref="Port"/> changed.</summary>
        public event LinesChangedHandler? LinesChanged;

        // ── Constructors ──

        /// <summary>Builds a mouse in proportional mode with both counters at 0.</summary>
        /// <param name="paddles">The paddle lines of the machine's two control ports.</param>
        /// <param name="port">The control port it is plugged into, 1 or 2; 0 for not plugged in.</param>
        public Commodore1351Mouse(CommodorePaddleSwitch paddles, int port = 0)
        {
            _paddles = paddles ?? throw new ArgumentNullException(nameof(paddles));
            CheckPort(port);
            _port = port;
            PushPots();
        }

        // ── Properties ──

        /// <summary>
        /// Gets or sets the control port the mouse is plugged into: 1, 2, or 0 for not plugged
        /// in. The paddle lines of the port it leaves go back to "nothing connected".
        /// </summary>
        public int Port
        {
            get
            {
                return _port;
            }

            set
            {
                CheckPort(value);
                if (value == _port)
                {
                    return;
                }
                if (_port != 0)
                {
                    _paddles.SetPort(_port, CommodorePaddleSwitch.NotConnected, CommodorePaddleSwitch.NotConnected);
                }
                _port = value;
                PushPots();
                LinesChanged?.Invoke(this);
            }
        }

        /// <summary>
        /// Gets or sets joystick mode (manual 2.2). False, the default, is proportional mode.
        /// Changing it drops movement that was still waiting.
        /// </summary>
        public bool JoystickMode
        {
            get
            {
                return _joystickMode;
            }

            set
            {
                if (value == _joystickMode)
                {
                    return;
                }
                _joystickMode = value;
                _pendingX = 0;
                _pendingY = 0;
                _holdUp = 0;
                _holdDown = 0;
                _holdLeft = 0;
                _holdRight = 0;
                PushPots();
                ReportLines();
            }
        }

        /// <summary>
        /// Gets or sets how many samples of 512 microseconds pass for each count the counters
        /// move, 1 or more: the top speed of the mouse. A driver that reads every T samples sees
        /// at most T / SamplesPerCount counts (rounded up) between two reads, and that has to
        /// stay at or below <see cref="MaxCountsPerRead"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for a value below 1.</exception>
        public int SamplesPerCount
        {
            get
            {
                return _samplesPerCount;
            }

            set
            {
                if (value < 1)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "SamplesPerCount is 1 or more.");
                }
                _samplesPerCount = value;
            }
        }

        /// <summary>Gets the X position counter, 0 to 63.</summary>
        public int CountX => _countX;

        /// <summary>Gets the Y position counter, 0 to 63 (up = away from the user).</summary>
        public int CountY => _countY;

        /// <summary>Gets the X movement still waiting to be counted, in counts (positive = right).</summary>
        public int PendingX => _pendingX;

        /// <summary>Gets the Y movement still waiting to be counted, in counts (positive = away from the user).</summary>
        public int PendingY => _pendingY;

        /// <summary>Gets what the mouse puts on the POT X line: what the SID reads at $D419 with this port connected.</summary>
        public byte PotX
        {
            get
            {
                if (_joystickMode)
                {
                    // Manual 2.2 point 3: below $80 while the right button is held, $80 or more
                    // when not. $00 and $FF are our choice.
                    return _rightButton ? (byte)0x00 : (byte)0xFF;
                }
                return PotValue(_countX);
            }
        }

        /// <summary>Gets what the mouse puts on the POT Y line: what the SID reads at $D41A with this port connected.</summary>
        public byte PotY
        {
            get
            {
                if (_joystickMode)
                {
                    // Pin table: pin 5 (POT Y) is unused in joystick mode, so an open line.
                    return CommodorePaddleSwitch.NotConnected;
                }
                return PotValue(_countY);
            }
        }

        /// <summary>Gets whether the left button is held.</summary>
        public bool LeftButton => _leftButton;

        /// <summary>Gets whether the right button is held.</summary>
        public bool RightButton => _rightButton;

        /// <summary>
        /// Gets the joystick lines of the mouse as the CIA reads them: bits 0 to 4 are up, down,
        /// left, right and fire, 0 while the mouse pulls the line low; bits 5 to 7 are 1. The
        /// same form as <see cref="CommodoreControlPorts.LineMask"/>.
        /// </summary>
        public byte LineMask => _lineMask;

        // ── Public methods ──

        /// <summary>
        /// The POT byte for a counter value: <c>$40 + 2 * ((count + 32) modulo 64)</c>, so $80
        /// for counter 0 (see the class remarks).
        /// </summary>
        /// <param name="count">The position counter; only its low 6 bits are used.</param>
        /// <returns>The byte, $40 to $BE, bit 0 clear.</returns>
        public static byte PotValue(int count)
        {
            return (byte)(PotBase + (((count + CounterZeroOffset) & CounterMask) << 1));
        }

        /// <summary>
        /// The host moved the mouse or changed a button. One host pixel is one mouse count, as
        /// with the other mice of this code base. Buttons show at once; movement is counted out
        /// by <see cref="Sample"/>.
        /// </summary>
        /// <param name="deltaX">Movement to the right in host pixels (negative: left).</param>
        /// <param name="deltaY">Movement down in host pixels (negative: up, away from the user).</param>
        /// <param name="leftButton">True while the left button is held.</param>
        /// <param name="rightButton">True while the right button is held.</param>
        public void Move(int deltaX, int deltaY, bool leftButton, bool rightButton)
        {
            _pendingX = Limit((long)_pendingX + deltaX);
            // The Y counter counts up when the mouse goes away from the user; the host counts
            // down the screen as positive.
            _pendingY = Limit((long)_pendingY - deltaY);

            if (leftButton != _leftButton || rightButton != _rightButton)
            {
                _leftButton = leftButton;
                _rightButton = rightButton;
                if (_joystickMode)
                {
                    PushPots();   // the right button is on POT X in this mode
                }
                ReportLines();
            }
        }

        /// <summary>
        /// One sample period of 512 CPU clock cycles has passed: counts out at most one count of
        /// waiting movement in each direction every <see cref="SamplesPerCount"/> samples and
        /// puts the new values on the paddle lines.
        /// </summary>
        public void Sample()
        {
            int stepX = 0;
            int stepY = 0;
            _samplesSinceCount++;
            if (_samplesSinceCount >= _samplesPerCount)
            {
                _samplesSinceCount = 0;
                stepX = TakeOne(ref _pendingX);
                stepY = TakeOne(ref _pendingY);
            }

            if (_joystickMode)
            {
                SampleJoystickMode(stepX, stepY);
                return;
            }

            if (stepX != 0 || stepY != 0)
            {
                _countX = (_countX + stepX) & CounterMask;
                _countY = (_countY + stepY) & CounterMask;
                PushPots();
            }
        }

        /// <summary>
        /// The scheduler's call: one <see cref="Sample"/> for each clock the call stands for.
        /// Register the mouse at the CPU clock divided by <see cref="CyclesPerSample"/>.
        /// </summary>
        /// <param name="tick">The scheduler's timing for this call.</param>
        public void Clock(in SchedulerTick tick)
        {
            for (long i = 0; i < tick.Clocks; i++)
            {
                Sample();
            }
        }

        /// <summary>
        /// Drives both control ports into CIA #1 as <see cref="CommodoreControlPorts.Drive"/>
        /// does, with the lines of this mouse pulled low as well on the port it is plugged into.
        /// A machine with a mouse calls this where it called <see cref="CommodoreControlPorts.Drive"/>,
        /// and again from <see cref="LinesChanged"/>.
        /// </summary>
        /// <param name="cia1">CIA #1.</param>
        /// <param name="port1">What the joystick in control port 1 does.</param>
        /// <param name="port2">What the joystick in control port 2 does.</param>
        public void DriveControlPorts(MOS6526 cia1, in ControllerPortState port1, in ControllerPortState port2)
        {
            byte lines1 = CommodoreControlPorts.LineMask(port1);
            byte lines2 = CommodoreControlPorts.LineMask(port2);
            if (_port == 1)
            {
                lines1 &= _lineMask;
            }
            else if (_port == 2)
            {
                lines2 &= _lineMask;
            }
            // Control port 2 is on CIA #1 port A, control port 1 on port B (CommodoreControlPorts).
            cia1.SetPortAInputMask(lines2);
            cia1.SetPortBInputMask(lines1);
        }

        // ── Private methods ──

        private static void CheckPort(int port)
        {
            if (port < 0 || port > 2)
            {
                throw new ArgumentOutOfRangeException(nameof(port), port, "The mouse is in control port 1 or 2, or 0 for not plugged in.");
            }
        }

        private static int Limit(long pending)
        {
            if (pending > MaxPendingCounts) return MaxPendingCounts;
            if (pending < -MaxPendingCounts) return -MaxPendingCounts;
            return (int)pending;
        }

        // Takes one count off waiting movement: +1, -1, or 0 when nothing waits.
        private static int TakeOne(ref int pending)
        {
            if (pending > 0)
            {
                pending--;
                return 1;
            }
            if (pending < 0)
            {
                pending++;
                return -1;
            }
            return 0;
        }

        // Joystick mode: each count of movement holds its direction line low for 20 ms
        // (manual 2.2 point 1); the counters do not move.
        private void SampleJoystickMode(int stepX, int stepY)
        {
            if (_holdUp > 0) _holdUp--;
            if (_holdDown > 0) _holdDown--;
            if (_holdLeft > 0) _holdLeft--;
            if (_holdRight > 0) _holdRight--;

            if (stepX > 0)
            {
                _holdRight = JoystickHoldSamples;
                _holdLeft = 0;
            }
            else if (stepX < 0)
            {
                _holdLeft = JoystickHoldSamples;
                _holdRight = 0;
            }
            if (stepY > 0)
            {
                _holdUp = JoystickHoldSamples;      // away from the user is up
                _holdDown = 0;
            }
            else if (stepY < 0)
            {
                _holdDown = JoystickHoldSamples;
                _holdUp = 0;
            }
            ReportLines();
        }

        // Works out the joystick lines and raises LinesChanged when they changed.
        private void ReportLines()
        {
            int low = 0;
            if (_leftButton) low |= FireLine;
            if (_joystickMode)
            {
                if (_holdUp > 0) low |= UpLine;
                if (_holdDown > 0) low |= DownLine;
                if (_holdLeft > 0) low |= LeftLine;
                if (_holdRight > 0) low |= RightLine;
            }
            else if (_rightButton)
            {
                low |= UpLine;
            }
            byte mask = (byte)~low;
            if (mask == _lineMask)
            {
                return;
            }
            _lineMask = mask;
            LinesChanged?.Invoke(this);
        }

        // Puts the two POT values on the paddle lines of the port the mouse is in.
        private void PushPots()
        {
            if (_port != 0)
            {
                _paddles.SetPort(_port, PotX, PotY);
            }
        }
    }
}
