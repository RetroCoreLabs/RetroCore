//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using RetroCore.Common;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    // The general purpose port: eight lines I0 to I7, each an input or an output, each with an interrupt channel
    // (MC68901 data sheet, Motorola, January 1984, sections 2.1.5 and 4, pages 2-3, 4-1 and 4-2), and the two timer
    // inputs TAI and TBI, which share the edge bits and the channels of lines I4 and I3 (section 2.1.6.2, page 2-4).
    public partial class MC68901MFP
    {
        // The three registers of Figure 4-1, page 4-2.
        private byte _portData;
        private byte _activeEdge;
        private byte _direction;

        // The levels driven from outside onto the eight lines, and onto TAI and TBI.
        private byte _pins;
        private bool _inputOfA;
        private bool _inputOfB;

        // What the transition detector of each line's channel last gave: 1 = at the level that ends an active
        // transition. See LookAtInputs.
        private int _detected;

        // What the port last told its listener: the lines driven high, and the direction register then.
        private byte _toldDrivenHigh;
        private byte _toldDirection;

        // The port lines whose edge bit and channel a timer input shares (section 2.1.6.2, page 2-4).
        private const int LineOfInputA = 4;
        private const int LineOfInputB = 3;

        /// <summary>
        /// Tells which output lines of the port are high, each time the program changes that.
        /// </summary>
        public event MfpPortOutputHandler? OnGPIO;

        /// <summary>
        /// Asks the board for the levels of the input lines each time the program reads the port's data register.
        /// </summary>
        /// <remarks>
        /// For a line whose level the board works out only when it is asked for. A level the board changes here is
        /// a change of the line like any other, and can make an interrupt. A debugger's look does not ask.
        /// </remarks>
        public event MfpPortReadHandler? OnGpipRead;

        /// <summary>
        /// The level from outside on port line I5. Setting it is <see cref="gpio_input"/> for line 5.
        /// </summary>
        public bool GPIO_5
        {
            get => (_pins & (1 << 5)) != 0;
            set => gpio_input(5, value);
        }

        /// <summary>
        /// The level from outside on port line I6. Setting it is <see cref="gpio_input"/> for line 6.
        /// </summary>
        public bool GPIO_6
        {
            get => (_pins & (1 << 6)) != 0;
            set => gpio_input(6, value);
        }

        /// <summary>
        /// The level from outside on port line I7. Setting it is <see cref="gpio_input"/> for line 7.
        /// </summary>
        public bool GPIO_7
        {
            get => (_pins & (1 << 7)) != 0;
            set => gpio_input(7, value);
        }

        /// <summary>
        /// The board drives a port line to a level.
        /// </summary>
        /// <remarks>
        /// Section 2.1.5, page 2-3: "As an input, each line can generate an interrupt on the user selected
        /// transition of the input signal." A call with the level the line already has is no transition.
        /// </remarks>
        /// <param name="bit">
        /// The line, 0 to 7.
        /// </param>
        /// <param name="state">
        /// True for high, false for low.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="bit"/> is not 0 to 7.
        /// </exception>
        public void gpio_input(int bit, bool state)
        {
            if ((uint)bit > 7) throw new ArgumentOutOfRangeException(nameof(bit));
            int mask = 1 << bit;
            bool current = (_pins & mask) != 0;
            if (LogOn) Logger.Log($"gpio_input({bit}, {state}): current={current} gpio_input_before=0x{_pins:X2}", Logger.LogLevel.Device);
            if (current == state) return;

            _pins ^= (byte)mask;
            if (LogOn) Logger.Log($"gpio_input({bit}, {state}): gpio_input_after=0x{_pins:X2}", Logger.LogLevel.Device);
            LookAtInputs();
        }

        /// <summary>
        /// The board drives the input of timer A (TAI) to a level.
        /// </summary>
        /// <param name="level">
        /// True for high, false for low.
        /// </param>
        public void TimerInputA(bool level)
        {
            if (level == _inputOfA) return;

            // Only in the pulse width mode does this input start and stop the count of clocks, so only there must
            // a sleeping chip take the clocks up to this moment first.
            if (_timers[TimerA].Mode > EventCountMode) _wake?.Invoke();
            _inputOfA = level;
            LookAtInputs();
        }

        /// <summary>
        /// The board drives the input of timer B (TBI) to a level.
        /// </summary>
        /// <param name="level">
        /// True for high, false for low.
        /// </param>
        public void TimerInputB(bool level)
        {
            if (level == _inputOfB) return;
            if (_timers[TimerB].Mode > EventCountMode) _wake?.Invoke();
            _inputOfB = level;
            LookAtInputs();
        }

        // Section 4.2.1, page 4-1: "When the GPIP is read, data will be passed directly from the bits of the data
        // register for pins which are defined as outputs. Data from pins defined as inputs will come from the input
        // buffers."
        private byte ReadPortData(bool look)
        {
            if (!look && OnGpipRead != null)
            {
                byte pins = _pins;
                OnGpipRead(ref pins);
                if (pins != _pins)
                {
                    _pins = pins;
                    LookAtInputs();
                }
            }

            byte value = (byte)((_portData & _direction) | (_pins & ~_direction));
            if (!look && LogOn)
            {
                Logger.Log($"GPDR READ: gpip=0x{_portData:X2} ddr=0x{_direction:X2} gpio_input=0x{_pins:X2} => 0x{value:X2}", Logger.LogLevel.Device);
            }

            return value;
        }

        // Section 4.2.1, page 4-1: "those pins which are defined as inputs will remain in the high-impedance state.
        // Pins which are defined as outputs will assume the state (high or low) of their corresponding bit in the
        // data register." (Decision of Ronny: a write to the port is no change of its inputs.)
        private void WritePortData(byte value)
        {
            _portData = value;
            LookAtInputs();
            TellPortOutputs();
        }

        // Section 4.2.2, page 4-2, note: "writing the AER may cause an interrupt-producing transition, depending upon
        // the state of the input". The same bits are the active level of TAI and TBI (sections 5.1.2 and 5.1.3).
        private void WriteActiveEdge(byte value)
        {
            _activeEdge = value;
            LookAtInputs();
        }

        // Section 4.2.3, page 4-2: 0 makes the line a high-impedance input, 1 a push-pull output.
        private void WriteDirection(byte value)
        {
            _direction = value;
            LookAtInputs();
            TellPortOutputs();
        }

        private void TellPortOutputs()
        {
            byte drivenHigh = (byte)(_portData & _direction);
            if (drivenHigh == _toldDrivenHigh && _direction == _toldDirection) return;
            _toldDrivenHigh = drivenHigh;
            _toldDirection = _direction;
            OnGPIO?.Invoke(drivenHigh);
        }

        // Works out what the transition detectors see after any change of a line, of a timer input, of the edge,
        // direction or data register, or of a timer's mode, and makes the interrupts and the count pulses that
        // the change gives.
        //
        // THE DETECTOR OF A LINE. Section 4.2.2, page 4-2, note: "The transition detector is an exclusive-OR gate
        // whose inputs are the edge bit and the input buffer." An active transition ends with the input equal to
        // its edge bit (1 = rising, 0 = falling, Figure 4-1(b)), so the detector is taken as "input equals edge
        // bit", and an interrupt is that going from false to true. That gives the interrupt of the note for a write
        // to the edge register as well.
        //
        // OUTPUT LINES. The data sheet says of inputs only that they interrupt (section 2.1.5, page 2-3) and does
        // not say what the detector of an output line sees. Chosen: the level the chip drives, and no interrupt
        // while the line is an output. A line that is turned from output to input then goes from the driven level
        // to the level from outside, which is a transition like any other.
        //
        // PULSE WIDTH MODE. Section 5.1.2, page 5-2, and Figure 5-1: the channel of I4 (I3) is switched from the
        // line to TAI (TBI). Page 5-3: "the interrupt generated by a transition on TAI or TBI will occur on the
        // opposite transition as that normally defined by the edge bit", so the detector is "input differs from
        // edge bit". Page 5-3 also: "an interrupt may be generated as the result of placing the timer into the pulse
        // width measurement mode or by reprogramming the timer for another mode"; when, it does not say. Chosen:
        // when the switch takes the detector from false to true.
        //
        // EVENT COUNT MODE. The data sheet says two things about lines I4 and I3. Section 2.1.6.2, page 2-4: "While
        // I4 and I3 do not have interrupt capability when the timers are operated in the pulse width measurement
        // mode or the event count mode, I4 and I3 may still be used for I/O." Section 5.1.3, page 5-3: "the
        // interrupt channels normally associated with I4 and I3 will respond to transitions on TAI and TBI,
        // respectively. General purpose lines I3 and I4 still function normally." Decision of Ronny: in the event
        // count mode the line keeps its own interrupt, and the active transition of the timer input interrupts on
        // the same channel as well (page 5-4: it "will also produce an interrupt on the I3 or I4 interrupt
        // channel"); only the pulse width mode takes the line's interrupt away.
        private void LookAtInputs()
        {
            int seen = (_portData & _direction) | (_pins & ~_direction);
            int detected = ~(seen ^ _activeEdge) & 0xFF;
            int inputs = ~_direction & 0xFF;

            bool pulseFromA = LookAtTimerInput(TimerA, LineOfInputA, _inputOfA, ref detected, ref inputs);
            bool pulseFromB = LookAtTimerInput(TimerB, LineOfInputB, _inputOfB, ref detected, ref inputs);

            int asked = detected & ~_detected & inputs;
            _detected = detected;

            if (pulseFromA)
            {
                asked |= 1 << LineOfInputA;
                if (_timers[TimerA].Mode == EventCountMode) CountPulse(TimerA);
            }

            if (pulseFromB)
            {
                asked |= 1 << LineOfInputB;
                if (_timers[TimerB].Mode == EventCountMode) CountPulse(TimerB);
            }

            while (asked != 0)
            {
                int line = BitOperations.TrailingZeroCount(asked);
                asked &= asked - 1;
                Receive(ChannelOfLine[line]);
            }
        }

        // The part of LookAtInputs for one of the timers A and B and its input.
        //
        // In the pulse width mode the input takes the place of the port line at the channel's detector, and it
        // gates the timer: "When the edge bit is a one, the auxiliary input will be active high, enabling the timer
        // while the input signal is at a high level" (section 5.1.2, page 5-2).
        //
        // In the event count mode the input is a second signal on the channel: "a count pulse will be generated" on
        // its active transition (section 5.1.3, page 5-4), also by a change of the edge bit ("changing the state of
        // the edge bit while the timer is in the event count mode may produce a count pulse").
        //
        // The input's own signal is followed from one call to the next only while a mode uses it. What it gives at
        // the moment a mode starts to use it, the data sheet does not say. Chosen: it starts from the level it has,
        // with no pulse; from then on each change from false to true is a pulse, also the change of sense between
        // the pulse width mode and the event count mode.
        //
        // Returns true when the input gives an interrupt on the channel (and, in the event count mode, a count).
        private bool LookAtTimerInput(int timer, int line, bool level, ref int detected, ref int inputs)
        {
            ref Countdown t = ref _timers[timer];
            int bit = 1 << line;
            bool active = level == ((_activeEdge & bit) != 0);
            bool wasUsed = t.InputUsed;
            bool was = t.InputSignal;

            if (t.Mode > EventCountMode)
            {
                // Pulse width: the channel's detector looks at the timer input, with the opposite sense, whatever
                // the direction of the port line.
                detected = active ? detected & ~bit : detected | bit;
                inputs |= bit;
                t.InputUsed = true;
                t.InputSignal = !active;
                t.CountsClocks = active;
            }
            else if (t.Mode == EventCountMode)
            {
                t.InputUsed = true;
                t.InputSignal = active;
                t.CountsClocks = false;
            }
            else
            {
                t.InputUsed = false;
                t.InputSignal = false;
                t.CountsClocks = t.Mode != StoppedMode;
            }

            return wasUsed && t.InputUsed && t.InputSignal && !was;
        }
    }
}
