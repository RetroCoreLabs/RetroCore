//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Implementation of the logic in this chip is influenced from multiple GitHub
// repos with this functionality implemented. Also looked carefully how this
// chip was implemented in XRoar.
//   Reference: https://www.6809.org.uk/xroar/
//

using System;

namespace RetroCore.Chips.Motorola.PIA.MC6821
{
    /// <summary>
    /// Internal port-interrupt-state-change notification.
    /// Fired by <see cref="Port"/> whenever an IRQ flag transitions in a way
    /// that could affect the combined open-drain IRQ output — the parent
    /// <see cref="MC6821PIA"/> subscribes and recomputes the aggregated line.
    /// </summary>
    internal delegate void PortInterruptChangedHandler();

    /// <summary>
    /// One half (A or B) of an MC6821 PIA. Owns the Data Direction Register,
    /// peripheral data register, control register, interrupt flags, and the
    /// two control-line pins (CA1/CA2 or CB1/CB2). Exposed internally and
    /// orchestrated by <see cref="MC6821PIA"/>; external callers drive the
    /// chip through the PIA's public API rather than touching Port directly.
    /// </summary>
    internal class Port
    {
        internal byte registerPeripheral = 0;
        internal byte registerDDR = 0;
        internal byte registerData = 0;

        // Hardware-accurate interrupt flags
        internal bool irqFlag1_CA1_CB1 = false;  // IRQ1 flag: CA1/CB1 interrupt (CRA/CRB bit 7)
        internal bool irqFlag2_CA2_CB2 = false;  // IRQ2 flag: CA2/CB2 interrupt (CRA/CRB bit 6)

        // Pin state
        internal byte out_source;  // Ignored for A side
        internal byte out_sink;
        // External state
        internal byte in_source;  // Ignored for A side
        internal byte in_sink;



        private readonly PortType portType;


        internal delegate void ControlLine2Update(bool value);
        internal delegate void PortWrite(byte value);
        internal delegate void PortRead(ref byte value);

        internal event PortWrite? OnPortWrite;
        internal event PortRead? OnPortRead;
        internal event ControlLine2Update? OnControlLine2Update;

        /// <summary>
        /// Internal event: Notify MC6821 that this port's interrupt state changed
        /// </summary>
        internal event PortInterruptChangedHandler? OnPortInterruptChanged;

        /// <summary>
        /// Check if this port has any active interrupt
        /// Hardware: IRQ asserted if flag is set AND interrupt is enabled
        /// </summary>
        internal bool HasActiveInterrupt()
        {
            bool irq1Active = irqFlag1_CA1_CB1 && InterruptEnabledControl1;
            bool irq2Active = irqFlag2_CA2_CB2 && InterruptEnabledControl2;
            return irq1Active || irq2Active;
        }

        /// <summary>
        /// Notify MC6821 that interrupt state changed
        /// </summary>
        private void UpdateInterruptState()
        {
            OnPortInterruptChanged?.Invoke();
        }


        internal Port(PortType pt)
        {
            portType = pt;
            Reset();


        }


        internal void Reset()
        {
            registerPeripheral = 0;
            registerDDR = 0;
            registerData = 0;
            irqFlag1_CA1_CB1 = false;
            irqFlag2_CA2_CB2 = false;

            // Default, no connection. No Source, No sink
            in_source = 0x00;
            in_sink = 0xff;

            // Update calculated values and tell potential listeners about the change
            WriteControl(0);
            WriteData(0);

        }

        #region Transactions


        internal void SetControlLine()
        {
            irqFlag1_CA1_CB1 = true;
            if (InterruptEnabledControl1)
                UpdateInterruptState();
        }


        internal void SetTransaction()
        {
            if (ActiveTransitionControl1)
            {
                irqFlag1_CA1_CB1 = true;
                if (InterruptEnabledControl1)
                {
                    UpdateInterruptState();
                }
            }
        }

        internal void ResetTransaction()
        {
            if (!ActiveTransitionControl1)
            {
                irqFlag1_CA1_CB1 = true;
                if (InterruptEnabledControl1)
                {
                    UpdateInterruptState();
                }

            }
        }
        #endregion Transactions


        #region Control Lines and IRQ

        /*
		Interrupt Request (IRQA and IRQB)



		Servicing an interrupt by the M PU may be accomplished
		by a software routine that, on a prioritized basis, sequentially
		reads and tests the two control registers in each PIA for interrupt
		flag bits that are set.

		The interrupt flags are cleared (zeroed) as a result of an
		M PU Read Peripheral Data Operation of the corresponding
		data register. After being cleared, the interrupt flag bit cannot
		be enabled to be set until the PIA is deselected during an
		E pulse. TheE pulse is used to condition the interrupt control
		lines ( CA 1, CA2, CB 1, CB2). When these lines are used as
		interrupt inputs, at least one E pulse must occur from the inactive
		edge to the active edge of the interrupt input signal to
		condition the edge sense network.

		If the interrupt flag has
		been enabled and the edge sense circuit has been properly
		conditioned, the interrupt flag will be set on the next active
		transition of the interrupt input pin.
		*/




        /// <summary>
        /// Call this every time there is a signal change on the ControlLine1 pin
        /// Hardware: CA1/CB1 are input-only, edge-sensitive interrupt sources
        /// </summary>
        /// <param name="edge">Do we have a low-to-high signal or a high-to-low signal</param>
        internal void SetControlLine1(SignalEdge edge)
        {
            switch (edge)
            {
                case SignalEdge.LOW_HIGH:
                    if (ActiveTransitionControl1)
                    {
                        irqFlag1_CA1_CB1 = true;
                        if (InterruptEnabledControl1)
                        {
                            UpdateInterruptState();
                        }
                    }
                    break;
                case SignalEdge.HIGH_LOW:
                    if (!ActiveTransitionControl1)
                    {
                        irqFlag1_CA1_CB1 = true;
                        if (InterruptEnabledControl1)
                        {
                            UpdateInterruptState();
                        }
                    }

                    break;
                default:
                    break;
            }

        }

        /// <summary>
        /// The ControlLine 2 pin is a little bit more flexible then the ControlLine 1 pin and can also be an output pin
        /// Hardware: CA2/CB2 can be configured as input (interrupt) or output (control)
        /// </summary>
        /// <param name="edge"></param>
        internal void SetControlLine2(SignalEdge edge)
        {
            // ignore input values if ControlLine2 is output
            if (Control2IsOutput) return;

            // check if the change on the active edge
            switch (edge)
            {
                case SignalEdge.LOW_HIGH:
                    if (ActiveTransitionControl2)
                    {
                        irqFlag2_CA2_CB2 = true;
                        if (InterruptEnabledControl2)
                        {
                            UpdateInterruptState();
                        }
                    }
                    break;
                case SignalEdge.HIGH_LOW:
                    if (!ActiveTransitionControl2)
                    {
                        irqFlag2_CA2_CB2 = true;
                        if (InterruptEnabledControl2)
                        {
                            UpdateInterruptState();
                        }
                    }

                    break;
            }

        }


        #endregion IRQ


        internal void WriteData(byte value)
        {
            if (DDRSelected)
            {
                registerDDR = value;
                value = (byte)(value & registerData);
            }
            else
            {
                registerData = value;
                value = (byte)(value & registerDDR);
            }

            if (portType == PortType.PORT_A)
            {
                // Port A
                out_sink = (byte)~(~registerData & registerDDR);
            }
            else
            {
                // Port B
                out_source = (byte)(registerData & registerDDR);
                out_sink = (byte)(registerData | ~registerDDR);
            }

            if (OnPortWrite is not null)
                OnPortWrite(value);
        }


        /// <summary>
        /// Read the peripheral data register. On real silicon this clears the active
        /// CA1/CB1 (and input CA2/CB2) interrupt flags; pass <paramref name="peek"/> =
        /// <c>true</c> for a debug-safe inspection (Cli chip browser) that returns the
        /// same byte WITHOUT dropping a pending IRQ.
        /// </summary>
        /// <param name="peek">True for a side-effect-free debug read; false (default) for the real, flag-clearing CPU read.</param>
        internal byte ReadData(bool peek = false)
        {
            byte retval = 0x00;
            byte data = registerData;
            if (DDRSelected)
            {
                return registerDDR;
            }


            // An input of port B has no pull-up inside the chip: it reads 0 until something outside drives it.
            if (portType == PortType.PORT_B)
                data = (byte)((out_source | in_source) & out_sink & in_sink);

            if (OnPortRead is not null)
                OnPortRead(ref data);

            if (portType == PortType.PORT_A)
            {
                retval = (byte)(out_sink & in_sink & data);
            }
            else // Port B: an output reads its register, whatever is on the pin.
            {
                retval = (byte)((registerData & registerDDR) | (data & ~registerDDR));
            }

            // MC6821 hardware behavior: reading the PERIPHERAL DATA register clears
            // the active CA1/CB1 (and input-mode CA2/CB2) interrupt flags. The
            // datasheet states IRQA1/IRQA2 (CRA bits 7/6) are "automatically cleared
            // by an MPU Read of Output Register A" (likewise B/ORB). This is how the
            // Dragon + OS-9 50 Hz field-sync clock IRQ is acknowledged: the clock ISR
            // reads PIA0 Port-B data ($FF02), which must drop the CB1 flag so the IRQ
            // line de-asserts — otherwise the tick re-fires forever and OS-9 never
            // makes progress past the kernel. (Reading the DDR — handled by the early
            // return above — has no such side effect; nor does reading the CONTROL
            // register, see ReadControl.) Skipped on a peek so debug inspection is harmless.
            if (!peek)
            {
                irqFlag1_CA1_CB1 = false;
                irqFlag2_CA2_CB2 = false;
                UpdateInterruptState();
            }

            return retval;
        }

        #region Control Register
        /*

		 BIT Description
		 --- --------------------
		 7   IRQ A1/B1  (Read only and and modified by external interrupts on CA1/CB1)
		 6   IRQ A2/B2  (Read only and and modified by external interrupts on CA2/CB2)
		 5   CA2/CB2 control (Controls if ControlLine2 is input or output. 0=Input, 1=Output)
		 4   CA2/CB2 Control (Active Transition sets Control register bit 6: 0=Low to high, 1=High to low)
		 3   CA2/CB2 Control (IRQ from ControlLine2. 0=Disabled, 1=Enabled)
		 2   DDR (0=DDR enabled, 1=Periperal Data register enabled)
		 1   CA1/CB1 Control (Active Transition sets Control register bit 7: 0=Low to high, 1=High to low)
		 0   CA1/CB1 Control (IRQ from ControlLine1, 0=Disabled, 1=Enabled)
		*/

        /// <summary>
        /// Read the control register. On the real MC6821 a control-register read has
        /// NO effect on the interrupt flags — the IRQ flags (CRA/CRB bits 7/6) are
        /// cleared ONLY by reading the peripheral DATA register (see <see cref="ReadData"/>).
        /// So this read is side-effect-free and the <paramref name="peek"/> flag is
        /// retained only for API symmetry with the other registers.
        /// </summary>
        /// <param name="peek">Unused — a control-register read never mutates flag state on real silicon.</param>
        internal byte ReadControl(bool peek = false)
        {
            byte retval = (byte)(registerPeripheral & 0x3f);

            if (irqFlag2_CA2_CB2)
                retval = (byte)(retval | 0x40);

            if (irqFlag1_CA1_CB1)
                retval = (byte)(retval | 0x80);

            // NOTE: do NOT clear the interrupt flags here. The MC6821 clears IRQA1/IRQA2
            // (and B) on a read of the PERIPHERAL DATA register, never on a control-register
            // read. Clearing here (the previous behavior) was backwards from the datasheet
            // and let the DragonDOS/BASIC poll of CRB bit 7 silently drop a pending field-sync
            // IRQ, while the real OS-9 clock ISR (which reads the data register) failed to.

            return retval;
        }

        internal void WriteControl(byte value)
        {
            registerPeripheral = (byte)(value & 0x3f); // Bit 6 and 7 are read only

            // Trigger interrupt state update after control register write
            // (Enabling interrupts when flags already set should trigger IRQ)
            UpdateInterruptState();


            if (Control2IsOutput)
            {
                bool controlRegBit3 = false;
                // Bit 3 of the control register
                controlRegBit3 = (registerPeripheral & 0x08) != 0;


                // Bit 4 = 1, then Bit 3 sets or resets the Controlline2
                if ((registerPeripheral & 0x10) != 0)
                {
                    //Output bit 3 directly to the Channel2 line
                    if (OnControlLine2Update is not null)
                        OnControlLine2Update(controlRegBit3);

                }
                else // Bit 4 = 0, bit 3 controls read/write strobe. PortA and PortB behaves different
                {

                    // TODO: Implement logic as described below
                    switch (portType)
                    {
                        case PortType.PORT_A: // Read Strobe

                            if (controlRegBit3 == false)  // Read Strobe with CA1 restore
                            {
                                // ControlLine2 (CA2) goes LOW on the first high-to-low E transition following an MPU *read* of Output register A.
                                // Returned HIGH by next active CA1 transition as specified by bit 1
                            }
                            else // Read strobe with E restore
                            {
                                // ControlLine2 (CA2) goes LOW on the first high-to-low E transition following an MPU *read* of Output register A.
                                // Returned HIGH by next high-to-low E transition during a deselect
                            }
                            break;
                        case PortType.PORT_B: // Write Strobe
                            if (controlRegBit3 == false)  // Write Strobe with CB1 restore
                            {
                                // ControlLine2 (CB2) goes LOW on the first low-to-high E transition following an MPU *write* into Output register B.
                                // Returned HIGH by next active CB1 transition as specified by bit 1. CRB-b7 must first be cleared by a read of data.
                            }
                            else // Write strobe with E restore
                            {
                                // ControlLine2 (CB2) goes LOW on the first low-to-high E transition following an MPU *write* into Output register B.
                                // Returned HIGH by next low-to-high E transition following an E pulse which occured while the part was deselected
                            }
                            break;
                    }

                }

            }
        }


        #endregion Control Register

        #region Mapping the Control register to easy usable properties

        /// <summary>
        /// Bit 0 -  CA1/CB1 Control
        /// Is the IRQ enabled on Control1 ?
        /// Even if IRQ is disabled, an active transition will set the internal flag
        /// </summary>
        internal bool InterruptEnabledControl1
        {
            get
            {
                return (registerPeripheral & 0x01) != 0;
            }
        }

        /// <summary>
        /// Bit 1 -  CA1/CB1 Control
        /// True = The rising edge of the Control1 causes an interrupt and sets the flag
        /// False = The falling edge of the Control1 causes an interrupt and sets the flag
        /// </summary>
        internal bool ActiveTransitionControl1
        {
            get
            {
                return (registerPeripheral & 0x02) != 0;
            }
        }

        /// <summary>
        /// Bit 2 - DDR
        /// If bit 2 of the control register is 0, then adressing the Peripheral register will access the DDR register
        /// </summary>
        internal bool DDRSelected
        {
            get
            {
                return (registerPeripheral & 0x04) == 0;
            }
        }

        /// <summary>
        /// Bit 3 - CA2/CB2 Control
        /// Is the IRQ enabled on Control2 ?
        /// Even if IRQ is disabled, an active transition will set the internal flag
        /// </summary>
        internal bool InterruptEnabledControl2
        {
            get
            {
                return (registerPeripheral & 0x08) != 0;
            }
        }


        /// <summary>
        /// Bit 4 - CA2/CB2 Control
        /// True = The rising edge of the Control2 causes an interrupt and sets the flag
        /// False = The falling edge of the Control2 causes an interrupt and sets the flag
        /// </summary>
        internal bool ActiveTransitionControl2
        {
            get
            {
                return (registerPeripheral & 0x10) != 0;
            }
        }

        /// <summary>
        /// Bit 5 - CA2/CB2 Control
        /// Controls if ControlLine2 is input or output. 0=Input, 1=Output
        /// True = Output
        /// False = Input
        /// </summary>
        internal bool Control2IsOutput
        {
            get
            {
                return (registerPeripheral & 0x20) != 0;
            }
        }



        #endregion Mapping the Control register to easy usable properties
    }
}
