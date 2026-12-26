//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Controllers;

namespace RetroCore.Chips.Motorola.Input
{
    /// <summary>
    /// The analog joystick interface of the Tandy Color Computer family and the Dragon 32 / 64:
    /// two joystick sockets, each with an X and a Y potentiometer and one or two buttons, a 4529
    /// analog multiplexer that picks one of the four potentiometers, and a comparator that
    /// compares it with the 6-bit DAC. The program finds a stick's position by stepping the DAC
    /// and watching the comparator.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> TRS-80 Color Computer Technical Reference Manual (Radio Shack, 1981):
    /// page 30, "Digital to Analog (D/A)" and "Joystick Interface"; page 40, "Joysticks" and
    /// figure 16. Color Computer 3 Service Manual (Tandy, 26-3334): section 1.4, "I/O Control
    /// Registers" (FF00 to FF03), and section 5.14, "Joysticks" with figure 5-15. Dragon 32 BASIC
    /// Programming Manual, page 86 and 87 (JOYSTK and the button value at 65280).</para>
    /// <para><b>A stick.</b> Each potentiometer has 5 volts on one end and ground on the other,
    /// "This allows the center wiper to vary from 0 to 5 volts as the handle is moved" (1981
    /// page 40, CoCo 3 section 5.14). A stick position (<see cref="ControllerPortState"/>) becomes
    /// a voltage through the shared conversion, <see cref="AnalogInput.Microvolts"/>: full left or
    /// full up is 0 V, full right or full down 5 V. Which end of the potentiometer is 5 V is not
    /// in the books (Nuget/BUGS.md).</para>
    /// <para><b>The DAC.</b> "VOLTAGE = (N x 0.0715) + 0.25, N = the 6-bit value (0-63)" (1981
    /// page 30), N being bits 7-2 of FF20 (PIA1 port A). <see cref="DacMicrovolts"/>.</para>
    /// <para><b>The multiplexer.</b> SEL 1 is CA2 of PIA0 (FF01 bit 3), "LSB of the two analog
    /// MUX select lines"; SEL 2 is CB2 of PIA0 (FF03 bit 3), the MSB (CoCo 3 section 1.4). Here
    /// SEL 1 picks the axis (0 = X, 1 = Y) and SEL 2 the socket (0 = socket 0, 1 = socket 1);
    /// which socket is which on the case each machine says (<see cref="Ports"/>).</para>
    /// <para><b>The comparator.</b> Bit 7 of FF00 (PIA0 port A), "JOYSTICK COMPARISON INPUT". It
    /// reads 1 while the selected potentiometer's voltage is above the DAC's voltage
    /// (<see cref="ComparatorHigh"/>). The books do not say which way round (Nuget/BUGS.md).</para>
    /// <para><b>The buttons.</b> "One side of each switch is connected to ground, and the other
    /// side is connected to a PIA input. These two PIA inputs are also shared by rows 1 and 2 of
    /// the keyboard" (1981 page 30): a button held pulls its bit of FF00 low, a button let go
    /// leaves the keyboard's bit alone. Which bit is each machine's (the constructor).</para>
    /// <para><b>Reset.</b> The sticks are not part of the computer: a reset leaves them where they
    /// are. The PIAs' reset clears the DAC register and the select lines, so they start at 0.</para>
    /// </remarks>
    public class AnalogJoystick
    {
        // ── Fields ──

        // The two sockets' controller ports, socket 0 (SEL 2 low) first.
        private readonly ControllerPortInfo[] _ports;

        // The FF00 bit each button pulls low, per socket.
        private readonly byte[][] _buttonBits;

        // Each potentiometer's voltage in microvolts: [socket, axis], axis 0 = X, 1 = Y.
        private readonly long[,] _microvolts = new long[2, 2];

        // The buttons held, a bit per button, per socket.
        private readonly int[] _buttonsDown = new int[2];

        // The multiplexer's select lines: SEL 1 (axis) and SEL 2 (socket).
        private int _selectedAxis;
        private int _selectedSocket;

        // The 6-bit value the DAC is set to (bits 7-2 of FF20).
        private int _dacValue;

        // ── Constants ──

        /// <summary>
        /// The voltage across a potentiometer: 5 volts, in microvolts (1981 page 40).
        /// </summary>
        public const long SupplyMicrovolts = 5_000_000;

        /// <summary>
        /// The DAC's voltage at 0, in microvolts: 0.25 V (1981 page 30).
        /// </summary>
        public const long DacOffsetMicrovolts = 250_000;

        /// <summary>
        /// The DAC's voltage per step, in microvolts: 0.0715 V (1981 page 30).
        /// </summary>
        public const long DacStepMicrovolts = 71_500;

        /// <summary>
        /// The bit of FF00 (PIA0 port A) the comparator drives.
        /// </summary>
        public const byte ComparatorBit = 0x80;

        // ── Constructors ──

        /// <summary>
        /// Builds the interface with both sticks centred (2.5 V) and no button held.
        /// </summary>
        /// <param name="socket0">
        /// The controller port of the socket SEL 2 low picks; the machine declares it first.
        /// </param>
        /// <param name="socket0Buttons">
        /// The FF00 bit each of that socket's buttons pulls low, button 1 first.
        /// </param>
        /// <param name="socket1">
        /// The controller port of the socket SEL 2 high picks.
        /// </param>
        /// <param name="socket1Buttons">
        /// The FF00 bit each of that socket's buttons pulls low.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when a port or a button list is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when a port does not have as many buttons as its list.
        /// </exception>
        public AnalogJoystick(ControllerPortInfo socket0, byte[] socket0Buttons, ControllerPortInfo socket1, byte[] socket1Buttons)
        {
            if (socket0 == null) throw new ArgumentNullException(nameof(socket0));
            if (socket1 == null) throw new ArgumentNullException(nameof(socket1));
            if (socket0Buttons == null) throw new ArgumentNullException(nameof(socket0Buttons));
            if (socket1Buttons == null) throw new ArgumentNullException(nameof(socket1Buttons));
            if (socket0.FireButtons != socket0Buttons.Length || socket1.FireButtons != socket1Buttons.Length)
            {
                throw new ArgumentException("Each joystick port needs one FF00 bit per button.");
            }
            _ports = new[] { socket0, socket1 };
            _buttonBits = new[] { (byte[])socket0Buttons.Clone(), (byte[])socket1Buttons.Clone() };
            for (int socket = 0; socket < 2; socket++)
            {
                _microvolts[socket, 0] = SupplyMicrovolts / 2;
                _microvolts[socket, 1] = SupplyMicrovolts / 2;
            }
        }

        // ── Properties ──

        /// <summary>
        /// Gets the two sockets' controller ports, socket 0 (SEL 2 low) first; a machine declares
        /// them in this order, so a port's index is its socket.
        /// </summary>
        public ReadOnlySpan<ControllerPortInfo> Ports => _ports;

        /// <summary>
        /// Gets the 6-bit value the DAC is set to.
        /// </summary>
        public int DacValue => _dacValue;

        /// <summary>
        /// Gets whether the comparator reads 1: the selected potentiometer's voltage is above the
        /// DAC's voltage.
        /// </summary>
        public bool ComparatorHigh => _microvolts[_selectedSocket, _selectedAxis] > DacMicrovolts(_dacValue);

        // ── Public methods ──

        /// <summary>
        /// Builds a controller port for one socket: an analog stick whose axes read 0 to 5 volts
        /// (in microvolts), with the given number of buttons.
        /// </summary>
        /// <param name="id">
        /// The port's id.
        /// </param>
        /// <param name="name">
        /// The port's name in plain words.
        /// </param>
        /// <param name="buttons">
        /// The number of buttons on the joystick.
        /// </param>
        /// <returns>
        /// The port.
        /// </returns>
        public static ControllerPortInfo SocketPort(string id, string name, int buttons)
        {
            return new ControllerPortInfo(id, name, ControllerPortKind.AnalogStick, buttons, axisMinimum: 0, axisMaximum: (int)SupplyMicrovolts);
        }

        /// <summary>
        /// Gets the DAC's output voltage for a 6-bit value: N x 0.0715 V + 0.25 V (1981 page 30).
        /// </summary>
        /// <param name="value">
        /// The 6-bit value, 0 to 63.
        /// </param>
        /// <returns>
        /// The voltage in microvolts.
        /// </returns>
        public static long DacMicrovolts(int value)
        {
            return DacOffsetMicrovolts + (value & 0x3F) * DacStepMicrovolts;
        }

        /// <summary>
        /// Puts the select lines and the DAC back to 0, as the PIAs' reset does. The sticks and
        /// the buttons stay as they are.
        /// </summary>
        public void Reset()
        {
            _selectedAxis = 0;
            _selectedSocket = 0;
            _dacValue = 0;
        }

        /// <summary>
        /// Takes what a socket's controller port sees now: the two axes through the shared
        /// conversion (<see cref="AnalogInput.Microvolts"/>), and the buttons.
        /// </summary>
        /// <param name="socket">
        /// The socket, 0 or 1.
        /// </param>
        /// <param name="state">
        /// The port state.
        /// </param>
        public void Set(int socket, in ControllerPortState state)
        {
            CheckSocket(socket);
            _microvolts[socket, 0] = AnalogInput.Microvolts(state.X, 0, SupplyMicrovolts);
            _microvolts[socket, 1] = AnalogInput.Microvolts(state.Y, 0, SupplyMicrovolts);
            int down = 0;
            int buttons = _buttonBits[socket].Length;
            for (int button = 0; button < buttons; button++)
            {
                if (state.IsFireDown(button + 1)) down |= 1 << button;
            }
            _buttonsDown[socket] = down;
        }

        /// <summary>
        /// Sets one potentiometer's voltage.
        /// </summary>
        /// <param name="socket">
        /// The socket, 0 or 1.
        /// </param>
        /// <param name="axis">
        /// 0 = X, 1 = Y.
        /// </param>
        /// <param name="microvolts">
        /// The voltage on the wiper, 0 to 5 V in microvolts.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the socket, the axis or the voltage is out of range.
        /// </exception>
        public void SetMicrovolts(int socket, int axis, long microvolts)
        {
            CheckSocket(socket);
            if ((uint)axis > 1u) throw new ArgumentOutOfRangeException(nameof(axis));
            if (microvolts < 0 || microvolts > SupplyMicrovolts) throw new ArgumentOutOfRangeException(nameof(microvolts));
            _microvolts[socket, axis] = microvolts;
        }

        /// <summary>
        /// Gets one potentiometer's voltage.
        /// </summary>
        /// <param name="socket">
        /// The socket, 0 or 1.
        /// </param>
        /// <param name="axis">
        /// 0 = X, 1 = Y.
        /// </param>
        /// <returns>
        /// The voltage in microvolts.
        /// </returns>
        public long Microvolts(int socket, int axis)
        {
            CheckSocket(socket);
            if ((uint)axis > 1u) throw new ArgumentOutOfRangeException(nameof(axis));
            return _microvolts[socket, axis];
        }

        /// <summary>
        /// Holds or lets go one button of a socket.
        /// </summary>
        /// <param name="socket">
        /// The socket, 0 or 1.
        /// </param>
        /// <param name="button">
        /// The button, 1 first.
        /// </param>
        /// <param name="down">
        /// True while it is held.
        /// </param>
        public void SetButton(int socket, int button, bool down)
        {
            CheckSocket(socket);
            if (button < 1 || button > _buttonBits[socket].Length) throw new ArgumentOutOfRangeException(nameof(button));
            int bit = 1 << (button - 1);
            _buttonsDown[socket] = down ? _buttonsDown[socket] | bit : _buttonsDown[socket] & ~bit;
        }

        /// <summary>
        /// Gets whether a button of a socket is held.
        /// </summary>
        /// <param name="socket">
        /// The socket, 0 or 1.
        /// </param>
        /// <param name="button">
        /// The button, 1 first.
        /// </param>
        /// <returns>
        /// True while it is held.
        /// </returns>
        public bool IsButtonDown(int socket, int button)
        {
            CheckSocket(socket);
            if (button < 1 || button > _buttonBits[socket].Length) throw new ArgumentOutOfRangeException(nameof(button));
            return (_buttonsDown[socket] & (1 << (button - 1))) != 0;
        }

        /// <summary>
        /// SEL 1 (CA2 of PIA0): the axis.
        /// </summary>
        /// <param name="high">
        /// The line's level; high picks Y.
        /// </param>
        public void SelectAxis(bool high)
        {
            _selectedAxis = high ? 1 : 0;
        }

        /// <summary>
        /// SEL 2 (CB2 of PIA0): the socket.
        /// </summary>
        /// <param name="high">
        /// The line's level; high picks socket 1.
        /// </param>
        public void SelectPort(bool high)
        {
            _selectedSocket = high ? 1 : 0;
        }

        /// <summary>
        /// Sets the DAC from a write to FF20 (PIA1 port A): its bits 7-2 are the DAC's 6 bits.
        /// </summary>
        /// <param name="portA">
        /// The byte on PIA1 port A.
        /// </param>
        public void SetDacFromPortA(byte portA)
        {
            _dacValue = (portA >> 2) & 0x3F;
        }

        /// <summary>
        /// What FF00 (PIA0 port A) reads with the joysticks connected: each held button pulls its
        /// bit low, a button let go leaves the keyboard's bit as it is, and bit 7 is the
        /// comparator.
        /// </summary>
        /// <param name="keyboardRow">
        /// The byte the keyboard puts on the port (1 = no key).
        /// </param>
        /// <returns>
        /// The byte the program reads.
        /// </returns>
        public byte OverlayPortAByte(byte keyboardRow)
        {
            int value = keyboardRow;
            for (int socket = 0; socket < 2; socket++)
            {
                byte[] bits = _buttonBits[socket];
                for (int button = 0; button < bits.Length; button++)
                {
                    if ((_buttonsDown[socket] & (1 << button)) != 0) value &= ~bits[button];
                }
            }
            value = ComparatorHigh ? value | ComparatorBit : value & ~ComparatorBit;
            return (byte)value;
        }

        // ── Private methods ──

        private static void CheckSocket(int socket)
        {
            if ((uint)socket > 1u) throw new ArgumentOutOfRangeException(nameof(socket), "A joystick socket is 0 or 1.");
        }
    }
}
