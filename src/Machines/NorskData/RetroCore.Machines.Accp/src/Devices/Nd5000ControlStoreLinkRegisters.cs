//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-05.020.1 EN, ND-5000 Hardware Description, Table 8 "Access Module modus register (MREG)", PDF page 112
//   ND-05.020.1 EN, "ACCP Control Decoder (ACON)" and Table 9, PDF page 113
//   ND-05.020.1 EN, "Access Module Input/Output Buffers (AIB/AOB)" and APR/ASR, PDF pages 108 and 109
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>
    /// Registers between the ACCP and the ND-5000 CPU.
    /// </summary>
    public enum Nd5000LinkRegister
    {
        /// <summary>
        /// ACON at 0x220000.
        /// </summary>
        [Description("ACON at 0x220000 (write only): last command word given to the control decoder")]
        [ChipRegisterBits(typeof(AccpControlDecoderBits), Access = RegisterAccess.ReadOnly)]
        ControlDecoder = 0,

        /// <summary>
        /// MREG at 0x330000.
        /// </summary>
        [Description("MREG at 0x330000 (write only): static control signals to the ND-5000")]
        [ChipRegisterBits(typeof(AccpModeRegisterBits), Access = RegisterAccess.ReadOnly)]
        ModeRegister = 1,

        /// <summary>
        /// AIB/AOB at 0x440000.
        /// </summary>
        [Description("AIB/AOB at 0x440000: data bus bits 0 to 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DataLow = 2,

        /// <summary>
        /// APR/ASR at 0x550000.
        /// </summary>
        [Description("APR/ASR at 0x550000: data bus bits 16 to 31, or the next microword part during a read-back")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DataHigh = 3,

        /// <summary>
        /// Control store address now latched.
        /// </summary>
        [Description("Control store address now latched (MAR)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ControlStoreAddress = 4,

        /// <summary>
        /// Microinstruction register.
        /// </summary>
        [Description("Microinstruction register (MIR), first 16 bits shifted, bits 112 to 127")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MicroInstruction0 = 5,

        /// <summary>
        /// Microinstruction register.
        /// </summary>
        [Description("Microinstruction register (MIR), bits 96 to 111")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MicroInstruction1 = 6,

        /// <summary>
        /// Microinstruction register.
        /// </summary>
        [Description("Microinstruction register (MIR), bits 80 to 95")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MicroInstruction2 = 7,

        /// <summary>
        /// Microinstruction register.
        /// </summary>
        [Description("Microinstruction register (MIR), bits 64 to 79")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MicroInstruction3 = 8,

        /// <summary>
        /// Microinstruction register.
        /// </summary>
        [Description("Microinstruction register (MIR), bits 48 to 63")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MicroInstruction4 = 9,

        /// <summary>
        /// Microinstruction register.
        /// </summary>
        [Description("Microinstruction register (MIR), bits 32 to 47")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MicroInstruction5 = 10,

        /// <summary>
        /// Microinstruction register.
        /// </summary>
        [Description("Microinstruction register (MIR), bits 16 to 31")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MicroInstruction6 = 11,

        /// <summary>
        /// Microinstruction register.
        /// </summary>
        [Description("Microinstruction register (MIR), bits 0 to 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MicroInstruction7 = 12,
    }

    /// <summary>
    /// ACCP control decoder word (ACON).
    /// </summary>
    [Flags]
    public enum AccpControlDecoderBits : ushort
    {
        /// <summary>
        /// Command code.
        /// </summary>
        [Description("Command code: 02 reset ALIVE, 05 reset AIBF, 06 write control store, 0A write address, 0C data write, 0D data read, 0F clock ASR, 10 clock MISR, 11 clock APR, 15 clock MAR, 17 and 18 clock MIR")]
        Command = 0x001F,

        /// <summary>
        /// ASDI.
        /// </summary>
        [Description("ASDI: force the serial data input of the shift registers to 1")]
        SerialOne = 1 << 12,

        /// <summary>
        /// MODE.
        /// </summary>
        [Description("MODE: force MODE of the shift registers (MIR/MISR, APR/ASR) to 1")]
        ShiftMode = 1 << 13,

        /// <summary>
        /// EAOB.
        /// </summary>
        [Description("EAOB: put AOB on data bus bits 0 to 15")]
        EnableOutputBuffer = 1 << 14,

        /// <summary>
        /// AEDRL.
        /// </summary>
        [Description("AEDRL: put the MPC bus on the data bus")]
        EnableMicroprogramBus = 1 << 15,
    }

    /// <summary>
    /// Access module mode register (MREG), Table 8. A name ending in N is asserted when the bit is 0.
    /// </summary>
    [Flags]
    public enum AccpModeRegisterBits : ushort
    {
        /// <summary>
        /// FAST.
        /// </summary>
        [Description("FAST: CPU clock speed fast (63 ns)")]
        FastClock = 1 << 0,

        /// <summary>
        /// SLOW.
        /// </summary>
        [Description("SLOW: CPU clock speed slow (156 ns) (0 = slow)")]
        SlowClockN = 1 << 1,

        /// <summary>
        /// AMODE.
        /// </summary>
        [Description("AMODE: stop the CPU and keep the buses for the ACCP (0 = ACCP mode)")]
        AccpModeN = 1 << 2,

        /// <summary>
        /// MRUN.
        /// </summary>
        [Description("MRUN: start the microprogram")]
        MicroprogramRun = 1 << 3,

        /// <summary>
        /// ORESEN.
        /// </summary>
        [Description("ORESEN: octobus reset enable")]
        OctobusResetEnable = 1 << 4,

        /// <summary>
        /// MLOCK.
        /// </summary>
        [Description("MLOCK: memory lock for ACCP semaphore cycles on the MFbus (0 = locked)")]
        MemoryLockN = 1 << 5,

        /// <summary>
        /// MR: master reset of all states in the CPU (0 = reset).
        /// </summary>
        [Description("MR: master reset of all states in the CPU (0 = reset)")]
        MasterResetN = 1 << 6,

        /// <summary>
        /// MASKOBT.
        /// </summary>
        [Description("MASKOBT: mask the octobus transmit interrupt (0 = masked)")]
        MaskOctobusTransmitN = 1 << 7,

        /// <summary>
        /// BUSTEST.
        /// </summary>
        [Description("BUSTEST: route data from DB through XB and IB and back to DB, only in ACCP mode")]
        BusTest = 1 << 8,

        /// <summary>
        /// AECC.
        /// </summary>
        [Description("AECC: ACCP enables the control cache")]
        EnableControlCache = 1 << 9,

        /// <summary>
        /// AECS.
        /// </summary>
        [Description("AECS: ACCP enables the control store")]
        EnableControlStore = 1 << 10,

        /// <summary>
        /// OMESS.
        /// </summary>
        [Description("OMESS: AOB holds an octobus message")]
        OctobusMessage = 1 << 11,

        /// <summary>
        /// ATRAP.
        /// </summary>
        [Description("ATRAP: ACCP trap signal to the ND-5000")]
        AccpTrap = 1 << 12,

        /// <summary>
        /// FATAL.
        /// </summary>
        [Description("FATAL: ACCP fatal trap signal to the ND-5000")]
        FatalTrap = 1 << 13,

        /// <summary>
        /// AOBF.
        /// </summary>
        [Description("AOBF: AOB holds valid data")]
        OutputBufferValid = 1 << 14,

        /// <summary>
        /// OBACT.
        /// </summary>
        [Description("OBACT: octobus activity lamp, set by the ACCP")]
        OctobusActivity = 1 << 15,
    }
}
