//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.PIA.MC6821
{
    /// <summary>
    /// Public MC6821 PIA register map at byte offsets 0..3 from the chip
    /// base address. RS1/RS0 (the low two address bits) select the
    /// register. Bit 2 of the corresponding control register switches
    /// the PeripheralRegister between data and DDR access.
    /// </summary>
    public enum MC6821Register
    {
        /// <summary>RS1=0, RS0=0 — Peripheral A (data or DDR, depending on CRA bit 2).</summary>
        [System.ComponentModel.Description("Port A, or its direction when bit 2 of control A is 0. Reading the port clears the flags in control A")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        PeripheralA = 0,
        /// <summary>RS1=0, RS0=1 — Control A.</summary>
        [System.ComponentModel.Description("Port A: interrupt flags, what CA1 and CA2 do, port or direction")]
        [ChipRegisterBits(typeof(MC6821ControlBits), Access = RegisterAccess.ReadWrite)]
        ControlA = 1,
        /// <summary>RS1=1, RS0=0 — Peripheral B (data or DDR).</summary>
        [System.ComponentModel.Description("Port B, or its direction when bit 2 of control B is 0. Reading the port clears the flags in control B")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        PeripheralB = 2,
        /// <summary>RS1=1, RS0=1 — Control B.</summary>
        [System.ComponentModel.Description("Port B: interrupt flags, what CB1 and CB2 do, port or direction")]
        [ChipRegisterBits(typeof(MC6821ControlBits), Access = RegisterAccess.ReadWrite)]
        ControlB = 3,
    }

    /// <summary>
    /// Per-bit decode for the MC6821 control register (CRA / CRB).
    /// Same layout for both halves of the chip.
    /// </summary>
    [Flags]
    public enum MC6821ControlBits : byte
    {
        /// <summary>Bit 0 — CA1 / CB1 IRQ enable (1 = enabled).</summary>
        [System.ComponentModel.Description("CA1/CB1 IRQ enable: 1=enabled, 0=disabled")]
        Cx1IrqEnable = 1 << 0,
        /// <summary>Bit 1 — CA1 / CB1 active transition (0 = high→low, 1 = low→high).</summary>
        [System.ComponentModel.Description("CA1/CB1 active edge: 0=high→low, 1=low→high")]
        Cx1ActiveEdge = 1 << 1,
        /// <summary>Bit 2 — Register select: 0 = DDR access, 1 = Peripheral data access.</summary>
        [System.ComponentModel.Description("Register select: 0=DDR access, 1=Peripheral data access")]
        PeripheralSelect = 1 << 2,
        /// <summary>Bit 3 — CA2 / CB2 IRQ enable (when CA2/CB2 is input).</summary>
        [System.ComponentModel.Description("CA2/CB2 IRQ enable (when CA2/CB2 is input)")]
        Cx2IrqEnable = 1 << 3,
        /// <summary>Bit 4 — CA2 / CB2 active edge (input mode) or output mode bit (when bit 5 = 1).</summary>
        [System.ComponentModel.Description("CA2/CB2 edge (input mode) / output mode bit (when bit 5 = 1)")]
        Cx2EdgeOrMode = 1 << 4,
        /// <summary>Bit 5 — CA2 / CB2 direction: 0 = input, 1 = output.</summary>
        [System.ComponentModel.Description("CA2/CB2 direction: 0=input, 1=output")]
        Cx2Direction = 1 << 5,
        /// <summary>Bit 6 — IRQ flag 2: set by CA2/CB2 active transition. Read-only; cleared by reading the peripheral register.</summary>
        [System.ComponentModel.Description("IRQ flag 2 (read-only): set by CA2/CB2 transition, cleared by reading peripheral")]
        Irq2Flag = 1 << 6,
        /// <summary>Bit 7 — IRQ flag 1: set by CA1/CB1 active transition. Read-only.</summary>
        [System.ComponentModel.Description("IRQ flag 1 (read-only): set by CA1/CB1 transition, cleared by reading peripheral")]
        Irq1Flag = 1 << 7,
    }

    /// <summary>
    /// Enum to choose port A or B as they dont behave compltely identical
    /// </summary>
    public enum PortType
    {
        /// <summary>PIA Port A — PA0..PA7 peripheral lines, CA1/CA2 control lines.</summary>
        PORT_A,
        /// <summary>PIA Port B — PB0..PB7 peripheral lines, CB1/CB2 control lines.</summary>
        PORT_B
    }

    /// <summary>
    /// Selects the data register or the control register of a PIA port.
    /// </summary>
    internal enum PortRegister
    {
        /// <summary>Peripheral data register (or DDR when bit 2 of the control register is 0).</summary>
        DATA,
        /// <summary>Control register (always accessible regardless of DDR select).</summary>
        CONTROL
    }

    /// <summary>
    /// PIA register offsets from the chip's base address — RS1/RS0 decode.
    /// </summary>
    internal enum Registers
    {
        /// <summary>
        /// PA7
        /// </summary>
        PeripheralRegisterA,
        /// <summary>
        /// CA1
        /// </summary>
        ControlRegisterA,
        /// <summary>
        /// PB7
        /// </summary>
        PeripheralRegisterB,
        /// <summary>
        /// CB1
        /// </summary>
        ControlRegisterB
    }


    /// <summary>
    /// What kind of signal change do we have for the Control Line
    /// </summary>
    public enum SignalEdge
    {
        /// <summary>Low-to-high transition — rising edge on the control line.</summary>
        LOW_HIGH,
        /// <summary>High-to-low transition — falling edge on the control line.</summary>
        HIGH_LOW
    }

    /// <summary>
    /// The 4 Peripheral Control Pins
    /// </summary>
    public enum ControlPin
    {
        /// <summary>
        /// Interrupt input CA1
        /// Input only line that sets the interrupt flags of the control register. The active transition
        /// for these signals are programmed by the two control registers
        /// </summary>
        CA1,
        /// <summary>
        /// Peripheral Control CA2
        /// Can be programmed to act as an interrup input or as a peripheral control output.
        /// </summary>
        CA2,

        /// <summary>
        /// Interrupt input CB1
        /// Input only line that sets the interrupt flags of the control register.
        /// The active transition for these signals are programmed by the two control registers
        /// </summary>
        CB1,
        /// <summary>
        /// Peripheral Control CA2
        /// Can be programmed to act as an interrup input or as a peripheral control output.
        /// </summary>
        CB2,
    }

    /// <summary>
    /// Bitfield layout of the PIA control register (CRA/CRB) — bit semantics.
    /// Legacy helper kept for reference/documentation; the runtime uses direct
    /// bit masks in <see cref="Port"/> so this enum is not consumed on the hot path.
    /// </summary>
    [Flags]
    internal enum ControlRegisterBits
    {
        /*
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
        /// CA1 (CB1) Interrupt Request Enable/Disable
        ///
        /// b0 = 0: Disables IRQA(B) MPU Interrupt by CA1 (CB1) active transition.*1
        /// b0 = 1: Enable IRQA(B) MPU Interrupt by CA1 (CB1) active transition.
        ///
        /// *1. IRQA(B) will occur on next (MPU generated) positive transition of b0
        /// if CA1 (CB1) active transition oсcurred while interrupt was disabled.
        /// </summary>
        CA1_b0 = 1 << 0,

        /// <summary>
        /// Determine Active CA1 (CB1) Transition for Setting
        ///
        /// Interrupt Flag IRQA(B)1 - (bit 7)
        /// b1 = 0: IRQA(B)1 set by high-to-low transition on CA1 (CB1)
        /// b1 = 1: IRQA(B)1 set by low-to-high transition on CA1 (CB1).
        /// </summary>
        CA1_b1 = 1 << 1,

        /// <summary>
        /// Determines Whether Data Direction Register Or Output
        ///
        /// Register is Addressed
        /// b2 = 0: Data Direction Register selected.
        /// b2 = 1: Output Register selected.
        /// </summary>
        DDR_b2 = 1 << 2,

        /// <summary>
        /// CA2 (CB2) Interrupt Request Enable/Disable
        ///
        /// b3 = 0: Disables IRQA(B) MPU Interrupt by CA2 (CB2) active transition.*
        /// b3 = 1: Enables IRQA(B) MPU Interrupt by CA2 (CB2) active transition.
        ///
        /// *IRQA(B) will occur on next (MPU generatted) positive transition of b3 if CA2 (CB2)
        /// active transition occurred while interrupt was disabled.
        /// </summary>
        CA2_b3 = 1 << 3,

        /// <summary>
        /// Determines Active CA2 (CB2) Transition for Setting Interrupt Flag IRQA(B)2 - (Bit b6)
        ///
        /// b4 = 0: IRQA(B)2 set by high-to-low transition on CA2 (CB2).
        /// b4 = 1: IRQA(B)2 set by low-to-high transition on CA2 (CB2).
        /// </summary>
        CA2_b4 = 1 << 4,

        /// <summary>
        /// Not used
        /// </summary>
        CA2_b5 = 1 << 5,


        /// <summary>
        /// IRQA(B)2 Interrupt Flag (bit 6)
        ///
        /// When CA2 (CB2) is an input, IRQA(B) goes high on active transition CA2 (CB2);
        /// Automatically cleared by MPU Read of Output Register A(B).
        /// May also be cleared by hardware Reset.
        ///
        /// CA2 (CB2) Established as Output (b5 = 1): IRQA(B)
        /// 2=0, not affected by CA2 (CB2) transitions.
        /// </summary>
        IRQ_b6 = 1 << 6,

        /// <summary>
        /// IRQA(B) 1 Interrupt Flag (bit 7)
        ///
        /// Goes high on active transition of CA1 (CB1); Automatically cleared by MPU Read of Output Register A(B).
        /// May also be cleared by hardware Reset.
        /// </summary>
        IRQ_b7 = 1 << 7




    }
}
