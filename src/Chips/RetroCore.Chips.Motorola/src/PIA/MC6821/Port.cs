//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Motorola, MC6821 Peripheral Interface Adapter (PIA) data sheet: Internal Controls, Table 1,
//   Figure 17 (the two port circuits) and Figure 18 (control word format)
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.Motorola.PIA.MC6821
{
    /// <summary>
    /// Raised when a side of the PIA may have changed its interrupt request.
    /// </summary>
    internal delegate void PortInterruptChangedHandler();

    /// <summary>
    /// One side of the MC6821: eight data pins, the control pins C1 and C2, and the interrupt request.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The two sides differ in three things. A side A pin has a pull-up and a read gives the level on the pin,
    /// also when it is an output. A side B pin has a three-state driver and a read of an output gives the output
    /// register. C2 as a strobe answers a read of the data on side A and a write of the data on side B.
    /// </para>
    /// <para>
    /// The data sheet lets an unconnected input of side B "float high or low". It reads 0 here, which is our choice.
    /// </para>
    /// <para>
    /// There is no E clock here. The steps the data sheet ties to an edge of E are done within the access.
    /// </para>
    /// </remarks>
    internal sealed class Port
    {
        // The control register, Figure 18.
        private const int C1InterruptEnable = 0x01;
        private const int C1RisingEdge = 0x02;
        private const int DataSelected = 0x04;
        private const int C2InterruptEnable = 0x08;
        private const int C2RisingEdge = 0x10;
        private const int C2Output = 0x20;
        private const int Writable = 0x3F;
        private const int Flag2 = 0x40;
        private const int Flag1 = 0x80;

        // The same bits when C2 is an output: bit 4 = the program sets the level, which is then bit 3.
        // With bit 4 clear C2 is a strobe, and bit 3 makes it end by itself.
        private const int C2Direct = 0x10;
        private const int C2Level = 0x08;
        private const int C2ShortStrobe = 0x08;

        private readonly bool _sideA;
        private byte _control;
        private bool _c2High;

        /// <summary>
        /// Raised when the output pins are written, or when their direction changes.
        /// </summary>
        /// <param name="value">
        /// The output register, with 0 for each input.
        /// </param>
        internal delegate void PortWrite(byte value);

        /// <summary>
        /// Raised when the data is read, so what is connected can give its levels.
        /// </summary>
        /// <param name="value">
        /// In: the levels the PIA makes by itself. Out: the levels with the connected device.
        /// </param>
        internal delegate void PortRead(ref byte value);

        /// <summary>
        /// Raised when C2 becomes an output, and when it changes its level as an output.
        /// </summary>
        /// <param name="value">
        /// True for high.
        /// </param>
        internal delegate void ControlLine2Update(bool value);

        /// <summary>
        /// The output pins were written.
        /// </summary>
        internal event PortWrite? OnPortWrite;

        /// <summary>
        /// The data is about to be read.
        /// </summary>
        internal event PortRead? OnPortRead;

        /// <summary>
        /// C2 has a new level as an output.
        /// </summary>
        internal event ControlLine2Update? OnControlLine2Update;

        /// <summary>
        /// The interrupt request may have changed.
        /// </summary>
        internal event PortInterruptChangedHandler? OnPortInterruptChanged;

        /// <summary>
        /// Makes one side of the PIA, in the state after a reset.
        /// </summary>
        /// <param name="pt">
        /// Which side it is.
        /// </param>
        internal Port(PortType pt)
        {
            _sideA = pt == PortType.PORT_A;
        }

        /// <summary>
        /// Gets the data direction register: 1 = output.
        /// </summary>
        internal byte registerDDR { get; private set; }

        /// <summary>
        /// Gets the output register: the data last written, for inputs too.
        /// </summary>
        internal byte registerData { get; private set; }

        /// <summary>
        /// Gets what the output register puts on the pins: 0 for each input.
        /// </summary>
        internal byte registerPeripheral => (byte)(registerData & registerDDR);

        /// <summary>
        /// Gets a value indicating whether an active edge of C1 was seen since the data was last read (control bit 7).
        /// </summary>
        internal bool irqFlag1_CA1_CB1 => (_control & Flag1) != 0;

        /// <summary>
        /// Gets a value indicating whether an active edge of C2 was seen since the data was last read (control bit 6).
        /// </summary>
        internal bool irqFlag2_CA2_CB2 => (_control & Flag2) != 0;

        /// <summary>
        /// Tells whether this side asks for an interrupt: a flag is set and its enable bit too.
        /// </summary>
        /// <returns>
        /// True while the request is there.
        /// </returns>
        /// <remarks>
        /// An edge that came while the interrupt was off asks when the program sets the enable bit (Figure 18, note 1).
        /// The enable bit of C2 is bit 3 only while C2 is an input; its flag is 0 as an output.
        /// </remarks>
        internal bool HasActiveInterrupt()
        {
            // Bit 7 lands on bit 0 and bit 6 on bit 3, the enable bit of each.
            int asked = (_control >> 7) | ((_control & Flag2) >> 3);
            return (asked & _control & (C1InterruptEnable | C2InterruptEnable)) != 0;
        }

        /// <summary>
        /// The RESET pin: all registers 0, so every pin and C2 are inputs and the interrupts are off.
        /// </summary>
        internal void Reset()
        {
            _control = 0;
            _c2High = false;
            registerDDR = 0;
            registerData = 0;
            OnPortWrite?.Invoke(0);
        }

        /// <summary>
        /// An edge on CA1 or CB1.
        /// </summary>
        /// <param name="edge">
        /// Its direction.
        /// </param>
        internal void SetControlLine1(SignalEdge edge)
        {
            if ((edge == SignalEdge.LOW_HIGH) != ((_control & C1RisingEdge) != 0)) return;

            _control |= Flag1;

            // The strobe with C1 restore: the active edge of C1 ends it.
            if (!_c2High && (_control & (C2Output | C2Direct | C2ShortStrobe)) == C2Output) DriveC2(true);
            OnPortInterruptChanged?.Invoke();
        }

        /// <summary>
        /// An edge on CA2 or CB2. As an output the pin takes none.
        /// </summary>
        /// <param name="edge">
        /// Its direction.
        /// </param>
        internal void SetControlLine2(SignalEdge edge)
        {
            if ((_control & C2Output) != 0) return;
            if ((edge == SignalEdge.LOW_HIGH) != ((_control & C2RisingEdge) != 0)) return;

            _control |= Flag2;
            OnPortInterruptChanged?.Invoke();
        }

        /// <summary>
        /// A write to the data address: the output register, or the direction register while control bit 2 is 0.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        internal void WriteData(byte value)
        {
            if ((_control & DataSelected) == 0)
            {
                registerDDR = value;
                OnPortWrite?.Invoke(registerPeripheral);
                return;
            }

            registerData = value;
            OnPortWrite?.Invoke(registerPeripheral);

            // Side B strobes after a write. "CRB-b7 must first be cleared by a read of data" (Figure 18): while the
            // flag of the last answer stands, there is no new strobe.
            if (!_sideA && (_control & (C2Output | C2Direct)) == C2Output
                && (_control & (C2ShortStrobe | Flag1)) != Flag1)
            {
                Strobe();
            }
        }

        /// <summary>
        /// A read of the data address: the data, or the direction register while control bit 2 is 0.
        /// </summary>
        /// <param name="peek">
        /// True for a look: the flags and C2 stay as they are.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        internal byte ReadData(bool peek = false)
        {
            if ((_control & DataSelected) == 0) return registerDDR;

            byte value = _sideA ? ReadPins() : ReadLatchAndPins();
            if (peek) return value;

            // Only a read of the data clears the flags.
            if ((_control & (Flag1 | Flag2)) != 0)
            {
                _control &= Writable;
                OnPortInterruptChanged?.Invoke();
            }

            // Side A strobes after a read.
            if (_sideA && (_control & (C2Output | C2Direct)) == C2Output) Strobe();
            return value;
        }

        /// <summary>
        /// A read of the control register. It changes nothing.
        /// </summary>
        /// <param name="peek">
        /// True for a look, which is the same.
        /// </param>
        /// <returns>
        /// The six bits the program wrote, and the two flags.
        /// </returns>
        internal byte ReadControl(bool peek = false) => _control;

        /// <summary>
        /// A write to the control register. The two flags cannot be written.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <remarks>
        /// The data sheet does not give the level of C2 when a program makes it a strobe. It is high here, ready for
        /// the first strobe. A strobe with C1 restore that is out stays out when the same mode is written again.
        /// </remarks>
        internal void WriteControl(byte value)
        {
            int old = _control;
            _control = (byte)((old & (Flag1 | Flag2)) | (value & Writable));

            if ((value & C2Output) != 0)
            {
                // "Not affected by CA2 (CB2) transitions": flag 2 is 0 while C2 is an output.
                _control &= unchecked((byte)~Flag2);

                const int mode = C2Output | C2Direct | C2ShortStrobe;
                bool high = (value & C2Direct) != 0
                    ? (value & C2Level) != 0
                    : _c2High || (value & mode) != C2Output || (old & mode) != C2Output;
                if (high != _c2High || (old & C2Output) == 0) DriveC2(high);
            }

            OnPortInterruptChanged?.Invoke();
        }

        // Side A, Figure 17: the pin is read, in both directions. An output 0 holds it low. An output 1 and an input
        // have the pull-up, which a connected device can pull down.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ReadPins()
        {
            byte own = (byte)(registerData | ~registerDDR);
            byte pins = own;
            OnPortRead?.Invoke(ref pins);
            return (byte)(pins & own);
        }

        // Side B, Figure 17: an output is read from the register, "ahead of the actual pin"; an input from the pin.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ReadLatchAndPins()
        {
            byte own = registerPeripheral;
            byte pins = own;
            OnPortRead?.Invoke(ref pins);
            return (byte)(own | (pins & ~registerDDR));
        }

        // C2 goes low. With E restore it is high again after the first E pulse without an access to the PIA, so before
        // the program can do anything more; else the next active edge of C1 ends it.
        private void Strobe()
        {
            if (_c2High) DriveC2(false);
            if ((_control & C2ShortStrobe) != 0) DriveC2(true);
        }

        private void DriveC2(bool high)
        {
            _c2High = high;
            OnControlLine2Update?.Invoke(high);
        }
    }
}
