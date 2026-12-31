//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

/*
 The PIA is most commonly packaged in a 40 pin DIP package.
 The pintout of the Motorola MC6821 PIA
	    ┌─────⊔︀─────┐
	Vss ┤ 1       40├ CA1
	PA0 ┤ 2       39├ CA2
	PA1 ┤ 3       38├ !IRQA
	PA2 ┤ 4       37├ !IRQB
	PA3 ┤ 5       36├ RS0
	PA4 ┤ 6       35├ RS1
	PA5 ┤ 7       34├ !RES
	PA6 ┤ 8       33├ D0
	PA7 ┤ 9       32├ D1
	PB0 ┤10       31├ D2
	PB1 ┤11       30├ D3
	PB2 ┤12       29├ D4
	PB3 ┤13       28├ D5
	PB4 ┤14       27├ D6
	PB5 ┤15       26├ D7
	PB6 ┤16       25├ E
	PB7 ┤17       24├ CS1
	CB1 ┤18       23├ !CS2
	CB2 ┤19       22├ CS0
	Vcc ┤20       21├ R/!W
		└───────────┘



The PIA is designed for glueless connection to the Motorola 6800 style bus, and provides 20 I/O lines,
which are organised into two 8-bit bidirectional ports (or 16 general-purpose I/O lines) and
4 control lines (for handshaking and interrupt generation).

The directions for all 16 general lines (PA0-7, PB0-7) can be programmed independently.
The control lines (CA1,CA2,CB1 and CB2) can be programmed to generate interrupts, automatically generate handshaking signals for devices on the I/O ports, or output a plain high or low signal.

In 1976 Motorola switched the MC6800 family to a depletion-mode technology to improve the manufacturing yield and to operate at a faster speed. The Peripheral Interface Adapter had a slight change in the electrical characteristics of the I/O pins so the MC6820 became the MC6821.
The MC6820 was used in the Apple I to interface the ASCII keyboard and the display.
It was also deployed in the 6800-powered first generation of Bally electronic pinball machines (1977-1985), such as Flash Gordon and Kiss.

The MCS6520 was used in Atari 400/Atari 800 and Commodore PET family of computers (for example, to provide four joystick ports to the machine).
The Tandy Color Computer used two MC6821s to provide I/O access to the video, audio and peripherals.

Reference: https://en.wikipedia.org/wiki/Peripheral_Interface_Adapter


IRQ
---
Each Interrupt Request line has two internal interrupt flag bits that can cause the Interrupt Request line to go low.
Each flag bit is associated with a particular peripheral interrupt line.
Also, four interrupt enable bits are provided in the PIA which may be used to inhibit a particular interrupt from a peripheral device.

The Chip has uses RS0 and RS1 to address 4 different addresses where you can read and write information and are mapped to

00 - Peripheral register A (or DDR register A if Control Register A.DDR is set to zero (bit 2=0) )
01 - Control Register A
10 - Peripheral register B (or DDR register B if Control Register B.DDR is set to zero (bit 2=0) )
11 - Control Register B

The output lines IRQA and IRQB is used to generate an interrupt to the CPU from port A and port B. The method of interrupt depends on how the control registers are set up.

There are also 4 special control pins on the chip.
* Interrupt input CA1/CB1  - Input only line that sets the interrupt flags of the control register. The active transition for these signals are programmed by the two control registers
* Peripheral Control CA2/CB2 - Can be programmed to act as an interrup input or as a peripheral control output. The function of this signal line is programmed with the Control Register

The CA1/CB1 pin:
---------------
These are input only. On given condition these inputs generate an interrupt. Bits 0 and 1 in the respective control register (CA1/CB1 control)

Bit1  Bit0
0     0      IRQ Disabled, only the register flag is set on falling edge of the input
1     0      The falling edge of the CA1/CB1 causes an interrupt and sets the flag
1     1      The rising edge of the CA1/CB1 causes an interrupt and sets the flag

(Bit 1 enables or disables the interrupts, and bit 0 controls on which edge the input causes an interrupt)
The CA1/CB1 interrupt flags are on bit 7 of the contol register

The CA2/CB2 pin:
---------------



In this chip emulation, port edge transitions update IRQ flags and raise the OnInterrupt event
that the host forwards to the CPU (SetINT(IrqType.IRQ) / SetINT(IrqType.FIRQ) on MC6809 Dragon).
 */

namespace RetroCore.Chips.Motorola.PIA.MC6821
{
    /// <summary>
    /// Named delegate raised when the MC6821 PIA's combined (open-drain)
    /// IRQ line changes state. The machine wires this to the CPU — e.g. on
    /// the Dragon 32 PIA0 drives IRQ and PIA1 drives FIRQ:
    /// <code>
    /// pia0.OnInterrupt += active => { if (active) cpu.SetINT(IrqType.IRQ); };
    /// pia1.OnInterrupt += active => { if (active) cpu.SetINT(IrqType.FIRQ); };
    /// </code>
    /// </summary>
    /// <param name="active">True when the open-drain IRQ output is asserted (active LOW on real hardware); false when released.</param>
    public delegate void PiaInterruptHandler(bool active);

    /// <summary>
    /// Implementation of the Motorola MC6821 PIA
    /// Used in the Dragon32/Dragon64
    /// </summary>

    ///  See also https://www.6809.org.uk/xroar/features.shtml

    [Chip(1_000_000,
        Name = "MC6821 PIA",
        Description = "Peripheral Interface Adapter — two 8-bit bidirectional ports with handshaking",
        Manufacturer = "Motorola",
        PartNumber = "MC6821",
        Year = 1976)]
    [ChipRegisterMap(typeof(MC6821Register))]
    [ChipIndirectRegisterMap(typeof(MC6821InternalRegister), RegionName = "Behind the port addresses")]
    public class MC6821PIA : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {

        /// <summary>Raised when the selected CA2/CB2 output line changes state (port configured as output-strobe).</summary>
        /// <param name="pt">Which half of the PIA (A or B) toggled its CA2/CB2 line.</param>
        /// <param name="value">New logical state of the control line (<c>true</c> = high, <c>false</c> = low).</param>
        public delegate void ControlLine2Update(PortType pt, bool value);

        /// <summary>Raised after the CPU has written a new value to a PIA peripheral data register.</summary>
        /// <param name="pt">Which half of the PIA (A or B) received the write.</param>
        /// <param name="value">Effective output byte after DDR masking.</param>
        public delegate void PortWrite(PortType pt, byte value);

        /// <summary>Raised when the CPU is about to read a PIA peripheral data register — let the subscriber drive <paramref name="value"/> to reflect the external pin state.</summary>
        /// <param name="pt">Which half of the PIA (A or B) is being read.</param>
        /// <param name="value">Current internal data bits; subscribers overwrite with the external pin state.</param>
        public delegate void PortRead(PortType pt, ref byte value);

        /// <summary>Fired after every write into a PIA peripheral data register (either port).</summary>
        public event PortWrite? OnPortWrite;

        /// <summary>Fired before every read of a PIA peripheral data register — peripherals hook this to inject their current pin state.</summary>
        public event PortRead? OnPortRead;

        /// <summary>Fired when the CA2 or CB2 line is driven by the control register (output mode).</summary>
        public event ControlLine2Update? OnControlLine2Update;

        internal Port portA = new Port(PortType.PORT_A);
        internal Port portB = new Port(PortType.PORT_B);

        /// <summary>
        /// Event-driven interrupt output (recommended for new code)
        /// Represents the physical IRQ pin (active LOW, open-drain)
        /// Hardware: Single IRQ output shared by both ports (IRQA OR IRQB)
        /// </summary>
        public event PiaInterruptHandler? OnInterrupt;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;
        private bool _currentIrqState;


        /// <summary>
        /// Construct a PIA mapped at four consecutive memory addresses starting at <paramref name="startAddress"/>
        /// (data-A, control-A, data-B, control-B — per the RS0/RS1 decode).
        /// </summary>
        /// <param name="startAddress">Base address of the PIA register block (e.g. 0xFF00 for Dragon PIA0, 0xFF20 for Dragon PIA1).</param>
        /// <param name="length">Number of bytes claimed by the chip — the MC6821 has four registers, so pass 4. Larger values are honoured to accommodate mirroring on some buses; register selection always uses the low 2 bits of the offset.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public MC6821PIA(uint startAddress, uint length, string name = "MC6821PIA")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            // Subscribe to port interrupt state changes
            portA.OnPortInterruptChanged += UpdateIrqOutput;
            portB.OnPortInterruptChanged += UpdateIrqOutput;

            // Hook up events from PortA and PortB and generate new and fewer events with Port information as part of the event
            portA.OnPortRead += PortA_OnPortRead;
            portB.OnPortRead += PortB_OnPortRead;
            portA.OnPortWrite += PortA_OnPortWrite;
            portB.OnPortWrite += PortB_OnPortWrite;
            portA.OnControlLine2Update += PortA_OnControlLine2Update;
            portB.OnControlLine2Update += PortB_OnControlLine2Update;

            // Reset chip
            Reset();
        }

        /// <summary>
        /// Hardware-accurate IRQ aggregation
        /// MC6821 has single open-drain IRQ output (active LOW)
        /// IRQ asserted when either Port A or Port B has enabled interrupt
        /// </summary>
        private void UpdateIrqOutput()
        {
            bool portAIrq = portA.HasActiveInterrupt();
            bool portBIrq = portB.HasActiveInterrupt();

            // Open-drain OR logic (active LOW)
            bool newIrqState = portAIrq || portBIrq;

            // Only emit event on state change (edge-triggered)
            if (newIrqState != _currentIrqState)
            {
                _currentIrqState = newIrqState;
                OnInterrupt?.Invoke(newIrqState);
            }
        }


        /// <summary>
        /// Reset PIA
        /// </summary>
        public override void Reset()
        {
            portA.Reset();
            portB.Reset();

            // RESET clears every register, flags and enables included, so the IRQ outputs are released. Recompute
            // the output now: if it was asserted before the reset, the stored state would otherwise stay "asserted"
            // and the next interrupt would raise no change, so the CPU would never see it.
            UpdateIrqOutput();
        }


        // ── IMemoryDevice ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>Reads the current Data Direction Register for the requested port (bit = 1 means the corresponding pin is an output).</summary>
        /// <param name="pt">Which PIA port to query — <see cref="PortType.PORT_A"/> or <see cref="PortType.PORT_B"/>.</param>
        /// <returns>The 8-bit DDR value where set bits indicate output pins.</returns>
        public byte GetDataDirection(PortType pt) => pt == PortType.PORT_A ? portA.registerDDR : portB.registerDDR;


        #region Read and write to PIA control register, DDR and Data port

        // The chip has two register-select pins, RS0 and RS1, so only the low two bits of the offset pick a register.
        // When a bus gives the PIA a larger window (the CoCo's SAM decodes $FF00-$FF1F to PIA0), every fourth byte is
        // the same register: Color BASIC sets PIA0 up through $FF1C-$FF1F (bas.asm, LDX #PIA1 / CLR -3,X ...).
        private Registers SelectRegister(uint address) => (Registers)((address - _startAddress) & 0x03);

        /// <summary>Reads a PIA register (data port, control register, or DDR depending on the address offset and CRA/CRB bit 2).</summary>
        /// <param name="address">Absolute bus address — register selection is the low two bits of <c><paramref name="address"/> - <see cref="StartAddress"/></c>.</param>
        /// <returns>The byte read from the selected register, or 0 when the offset does not decode to a known register.</returns>
        public byte ReadByte(uint address)
        {
            Registers r = SelectRegister(address);

            switch (r)
            {
                case Registers.PeripheralRegisterA:
                    return portA.ReadData();
                case Registers.ControlRegisterA:
                    return portA.ReadControl();
                case Registers.PeripheralRegisterB:
                    return portB.ReadData();
                case Registers.ControlRegisterB:
                    return portB.ReadControl();
            }

            return 0x00;
        }

        /// <summary>
        /// True while <see cref="OnPortRead"/> is raised for a look and not for a read by the processor. What is connected
        /// must give its level then without a change: a keyboard that counts reads must not count this one.
        /// </summary>
        public bool IsPeeking { get; private set; }

        // The value of a port register for a look. The flags stay as they are.
        private byte PeekPort(Port port)
        {
            IsPeeking = true;
            byte value = port.ReadData(peek: true);
            IsPeeking = false;
            return value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The direction and output registers, whichever of the two the control register has chosen.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            switch ((MC6821InternalRegister)registerIndex)
            {
                case MC6821InternalRegister.DirectionA: return portA.registerDDR;
                case MC6821InternalRegister.OutputA: return portA.registerData;
                case MC6821InternalRegister.DirectionB: return portB.registerDDR;
                case MC6821InternalRegister.OutputB: return portB.registerData;
                default: return 0;
            }
        }

        /// <summary>
        /// Debug-safe read — returns the same value <see cref="ReadByte"/>
        /// would produce, but skips the IRQ-flag clear that happens on a
        /// real control-register read. Used by the Cli <c>chip.read</c> /
        /// <c>chip.dump</c> commands so a debug peek at PIA Control A/B
        /// doesn't accidentally clear pending interrupt flags.
        /// </summary>
        /// <param name="address">Absolute bus address.</param>
        /// <returns>Register value without side effects.</returns>
        public byte PeekByte(uint address)
        {
            Registers r = SelectRegister(address);
            switch (r)
            {
                case Registers.PeripheralRegisterA: return PeekPort(portA);  // peek: don't clear IRQ flags (see Port.ReadData)
                case Registers.ControlRegisterA: return portA.ReadControl(peek: true);
                case Registers.PeripheralRegisterB: return PeekPort(portB);
                case Registers.ControlRegisterB: return portB.ReadControl(peek: true);
            }
            return 0x00;
        }


        /// <summary>Writes a PIA register (data port, control register, or DDR depending on the address offset and CRA/CRB bit 2).</summary>
        /// <param name="address">Absolute bus address — register selection is the low two bits of <c><paramref name="address"/> - <see cref="StartAddress"/></c>.</param>
        /// <param name="value">Byte value to write to the selected register.</param>
        public void WriteByte(uint address, byte value)
        {
            Registers r = SelectRegister(address);

            switch (r)
            {
                case Registers.PeripheralRegisterA:
                    portA.WriteData(value);
                    break;
                case Registers.ControlRegisterA:
                    portA.WriteControl(value);
                    break;
                case Registers.PeripheralRegisterB:
                    portB.WriteData(value);
                    break;
                case Registers.ControlRegisterB:
                    portB.WriteControl(value);
                    break;
            }


        }
        #endregion Read and write to PIA control register, DDR and Data port

        #region Set control Line Signals
        /// <summary>
        /// Set control line signals
        /// This is HW pins on the chips that we need to set in sw in this emulation
        /// </summary>
        /// <param name="cp"></param>
        /// <param name="edge"></param>
        public void SetControlLine(ControlPin cp, SignalEdge edge)
        {
            switch (cp)
            {
                case ControlPin.CA1:
                    portA.SetControlLine1(edge);
                    break;
                case ControlPin.CA2:
                    portA.SetControlLine2(edge);
                    break;
                case ControlPin.CB1:
                    portB.SetControlLine1(edge);
                    break;
                case ControlPin.CB2:
                    portB.SetControlLine2(edge);
                    break;
            }
        }

        #endregion Set control Line Signals


        #region Catch events from the Port class and reclassify them and generate PIA events

        #region ControlLine2
        private void PortB_OnControlLine2Update(bool value)
        {
            if (OnControlLine2Update != null)
            {
                OnControlLine2Update(PortType.PORT_B, value);
            }
        }

        private void PortA_OnControlLine2Update(bool value)
        {
            if (OnControlLine2Update != null)
            {
                OnControlLine2Update(PortType.PORT_A, value);
            }
        }
        #endregion ControlLine2

        #region Port Write
        private void PortB_OnPortWrite(byte value)
        {
            if (OnPortWrite != null)
            {
                OnPortWrite(PortType.PORT_B, value);
            }
        }

        private void PortA_OnPortWrite(byte value)
        {
            if (OnPortWrite != null)
            {
                OnPortWrite(PortType.PORT_A, value);
            }

        }
        #endregion Port Write

        #region Port Read
        private void PortB_OnPortRead(ref byte value)
        {
            if (OnPortRead != null)
            {
                OnPortRead(PortType.PORT_B, ref value);
            }
        }

        private void PortA_OnPortRead(ref byte value)
        {
            if (OnPortRead != null)
            {
                OnPortRead(PortType.PORT_A, ref value);
            }

        }
        #endregion Port Read

        #endregion Catch events from the Port class and reclassify them and generate PIA events

    }
}
