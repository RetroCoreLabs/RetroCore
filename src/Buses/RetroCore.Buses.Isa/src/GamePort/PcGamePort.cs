//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Sources for the PC game port (the circuit of the IBM Game Control Adapter, which other cards
// copy):
//  - IBM Technical Reference Options and Adapters, Volume 2, April 1984, "Game Control Adapter"
//    pages 1-7: an Out fires all four one-shots; an In gives the buttons on bits 7-4 (open reads
//    1, pressed reads 0, "not debounced in hardware") and the one-shot outputs on bits 3-0 (1
//    while running); each potentiometer is 0 to 100 kilohms "measured to +5 Vdc"; "Time = 24.2
//    us + 0.011 (r) us"; the bit table for two joysticks (7 B #2, 6 B #1, 5 A #2, 4 A #1, 3 B Y,
//    2 B X, 1 A Y, 0 A X); IRQ, DRQ and RESET DRV are not used.
//  - IBM Personal Computer Technical Reference, 6025008, August 1981, p.2-117 to 2-122 (the same
//    text), logic p.D-49 (the 2.2 K series resistors RP2 and 0.01 uF capacitors C11-C14 into a
//    NE558 whose RESET is tied to +5 V), BIOS p.A-17 (POST reads the port without firing and
//    finds the card by 0 in bits 3-0, so the one-shots read 0 until the first fire).
//  - Sound Blaster User Reference Manual (version 1.5), chapter 3 and appendix B: the Sound
//    Blaster's joystick port "is identical to that on the standard PC Game Control Adaptor" and
//    uses "the standard joystick I/O addresses from 200H to 207H".
//

using System;
using RetroCore.Abstractions.Controllers;
using RetroCore.Chips.Base;

namespace RetroCore.Buses.Isa.GamePort
{
    /// <summary>
    /// The PC game port: four resistive inputs timed by a NE558 quad timer and four button
    /// inputs, read and fired through one I/O port. The IBM Game Control Adapter and the Sound
    /// Blaster both carry it; each card puts it on the bus at its own addresses
    /// (<see cref="PcGamePortDevice"/>).
    /// </summary>
    /// <remarks>
    /// <para><b>The one-shots.</b> 24.2 us + 0.011 us per ohm (IBM's equation), which is the
    /// 2.2 K series resistor and the 0.01 uF capacitor of IBM's logic with the factor 1.1:
    /// <see cref="Ne558QuadTimer"/> with those values, counted in nanoseconds of the machine's
    /// time. A potentiometer of 0 to 100 K gives 24.2 us to 1124.2 us.</para>
    /// <para><b>The joysticks.</b> Joystick A is bits 0 (X), 1 (Y), 4 (button 1) and 5 (button
    /// 2); joystick B is bits 2 (X), 3 (Y), 6 and 7. IBM gives the range of each potentiometer (0
    /// to 100 K) but not which end of the stick is 0 ohm: here full left and full up are 0 ohm
    /// (Nuget/BUGS.md, row "Game Control Adapter"). Both joysticks are plugged in and centred
    /// (50 K) from power on.</para>
    /// <para><b>No reset.</b> RESET DRV is not used and the timer's RESET pin is tied to +5 V, so a
    /// machine reset changes nothing.</para>
    /// </remarks>
    public sealed class PcGamePort
    {
        // ── Fields ──

        private readonly Ne558QuadTimer _timer;

        // The buttons held down, bit n for button n (bit 0 is A #1, the byte's bit 4).
        private int _buttonsDown;

        // ── Constants ──

        /// <summary>
        /// The number of resistive inputs and of button inputs.
        /// </summary>
        public const int InputCount = Ne558QuadTimer.Sections;

        /// <summary>
        /// The highest resistance of a joystick potentiometer: 100 K.
        /// </summary>
        public const long PotentiometerMaxOhms = 100_000;

        /// <summary>
        /// The resistance of an input with nothing connected.
        /// </summary>
        public const long OpenInput = Ne558QuadTimer.OpenInput;

        /// <summary>
        /// The resistor between each input and its timer: 2.2 K (RP2, IBM logic p.D-49).
        /// </summary>
        public const long SeriesOhms = 2_200;

        /// <summary>
        /// The timing capacitor of each input: 0.01 uF (C11-C14, IBM logic p.D-49).
        /// </summary>
        public const long TimingPicofarads = 10_000;

        /// <summary>
        /// IBM's factor in its equation, 1.1, in thousandths: 1.1 x 0.01 uF is the 0.011 us per
        /// ohm, and 1.1 x 2.2 K x 0.01 uF the 24.2 us.
        /// </summary>
        public const long IbmFactorThousandths = 1_100;

        /// <summary>
        /// Bit 0 of the byte read: joystick A, X.
        /// </summary>
        public const int JoystickAX = 0;

        /// <summary>
        /// Bit 1 of the byte read: joystick A, Y.
        /// </summary>
        public const int JoystickAY = 1;

        /// <summary>
        /// Bit 2 of the byte read: joystick B, X.
        /// </summary>
        public const int JoystickBX = 2;

        /// <summary>
        /// Bit 3 of the byte read: joystick B, Y.
        /// </summary>
        public const int JoystickBY = 3;

        // ── Constructors ──

        /// <summary>
        /// Builds the game port with both joysticks plugged in and centred, no button down, and
        /// the one-shots at rest.
        /// </summary>
        /// <param name="clock">
        /// The machine's time in nanoseconds; it must never go backwards, also not across a reset.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="clock"/> is null.
        /// </exception>
        public PcGamePort(Ne558Clock clock)
        {
            if (clock == null) throw new ArgumentNullException(nameof(clock));
            _timer = new Ne558QuadTimer(clock, 1_000_000_000L, SeriesOhms, TimingPicofarads, IbmFactorThousandths);
            ControllerPortState centred = ControllerPortState.Idle;
            SetJoystick(0, centred);
            SetJoystick(1, centred);
        }

        // ── Properties ──

        /// <summary>
        /// Gets joystick A as a controller port: an analog stick and two buttons, read as 0 to
        /// 100 K.
        /// </summary>
        public static ControllerPortInfo JoystickPortA { get; } =
            new ControllerPortInfo("joystickA", "Joystick A", ControllerPortKind.AnalogStick, fireButtons: 2, axisMinimum: 0, axisMaximum: (int)PotentiometerMaxOhms);

        /// <summary>
        /// Gets joystick B as a controller port: an analog stick and two buttons.
        /// </summary>
        public static ControllerPortInfo JoystickPortB { get; } =
            new ControllerPortInfo("joystickB", "Joystick B", ControllerPortKind.AnalogStick, fireButtons: 2, axisMinimum: 0, axisMaximum: (int)PotentiometerMaxOhms);

        /// <summary>
        /// Gets the port's timer.
        /// </summary>
        public Ne558QuadTimer Timer => _timer;

        // ── Public methods ──

        /// <summary>
        /// Gets how long a one-shot runs for a resistance, by IBM's equation.
        /// </summary>
        /// <param name="ohms">
        /// The resistance on the input, 0 or more.
        /// </param>
        /// <returns>
        /// The time in nanoseconds, rounded down.
        /// </returns>
        public static long PulseNanoseconds(long ohms)
        {
            return AnalogInput.TimerNanoseconds(ohms, SeriesOhms, TimingPicofarads, IbmFactorThousandths);
        }

        /// <summary>
        /// Sets the resistance on one input, as a potentiometer on the cable would.
        /// </summary>
        /// <param name="input">
        /// The input, 0 to 3, the bit it is read on.
        /// </param>
        /// <param name="ohms">
        /// The resistance, 0 or more, or <see cref="OpenInput"/>.
        /// </param>
        public void SetResistance(int input, long ohms)
        {
            _timer.SetResistance(input, ohms);
        }

        /// <summary>
        /// Gets the resistance on one input.
        /// </summary>
        /// <param name="input">
        /// The input, 0 to 3.
        /// </param>
        /// <returns>
        /// The resistance in ohms, or <see cref="OpenInput"/>.
        /// </returns>
        public long Resistance(int input) => _timer.Resistance(input);

        /// <summary>
        /// Presses or releases one button.
        /// </summary>
        /// <param name="button">
        /// The button, 0 to 3: 0 is joystick A #1 (bit 4), 1 A #2 (bit 5), 2 B #1 (bit 6), 3 B #2
        /// (bit 7).
        /// </param>
        /// <param name="down">
        /// True while the button is held down.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="button"/> is not 0 to 3.
        /// </exception>
        public void SetButton(int button, bool down)
        {
            if ((uint)button >= InputCount) throw new ArgumentOutOfRangeException(nameof(button), button, "The port has buttons 0 to 3.");
            if (down)
            {
                _buttonsDown |= 1 << button;
            }
            else
            {
                _buttonsDown &= ~(1 << button);
            }
        }

        /// <summary>
        /// Moves a joystick and its two buttons from what its controller port sees.
        /// </summary>
        /// <param name="joystick">
        /// 0 is joystick A, 1 joystick B; others are ignored.
        /// </param>
        /// <param name="state">
        /// The port state: X and Y through <see cref="AnalogInput.Ohms"/> from 0 ohm (full left,
        /// full up) to 100 K; fire button 1 is the joystick's button #1, fire button 2 its #2.
        /// </param>
        public void SetJoystick(int joystick, in ControllerPortState state)
        {
            if ((uint)joystick > 1)
            {
                return;
            }
            _timer.SetResistance(joystick * 2, AnalogInput.Ohms(state.X, 0, PotentiometerMaxOhms));
            _timer.SetResistance(joystick * 2 + 1, AnalogInput.Ohms(state.Y, 0, PotentiometerMaxOhms));
            SetButton(joystick * 2, state.IsFireDown(1));
            SetButton(joystick * 2 + 1, state.IsFireDown(2));
        }

        /// <summary>
        /// Reads the port: the buttons on bits 7-4 (0 while pressed) and the one-shots on bits 3-0
        /// (1 while running). A read changes nothing.
        /// </summary>
        /// <returns>
        /// The byte read.
        /// </returns>
        public byte Read()
        {
            return (byte)(((~_buttonsDown & 0x0F) << 4) | _timer.Outputs);
        }

        /// <summary>
        /// Writes the port: fires the four one-shots, whatever the byte. A one-shot already
        /// running goes on to the end it has.
        /// </summary>
        public void Fire()
        {
            _timer.TriggerAll();
        }
    }
}
