//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Chips and Technologies, CS4031 CHIPSet data sheet, revision 1.0, May 1993: configuration register summary p.27, 84031 registers p.31 to 37, 84035 registers p.42 to 45
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// Index 01h.
    /// </summary>
    [Flags]
    public enum Cs4031DmaWaitBits : byte
    {
        /// <summary>
        /// DMA clock.
        /// </summary>
        [Description("DMA clock: 1 = the bus clock, 0 = half of it")]
        FullClock = 1 << 0,

        /// <summary>
        /// 1 = MEMR# starts together with IOR#, 0 = one DMA clock later.
        /// </summary>
        [Description("1 = MEMR# starts together with IOR#, 0 = one DMA clock later")]
        EarlyMemr = 1 << 1,

        /// <summary>
        /// 8-bit DMA wait states less one.
        /// </summary>
        [Description("8-bit DMA wait states less one")]
        Wait8 = 3 << 2,

        /// <summary>
        /// 16-bit DMA wait states less one.
        /// </summary>
        [Description("16-bit DMA wait states less one")]
        Wait16 = 3 << 4,
    }

    /// <summary>
    /// Index 05h. Each field counts half bus clocks.
    /// </summary>
    [Flags]
    public enum Cs4031CommandDelayBits : byte
    {
        /// <summary>
        /// I/O command delay in half bus clocks.
        /// </summary>
        [Description("I/O command delay in half bus clocks")]
        IoDelay = 3 << 0,

        /// <summary>
        /// 8-bit memory command delay in half bus clocks.
        /// </summary>
        [Description("8-bit memory command delay in half bus clocks")]
        Memory8Delay = 3 << 2,

        /// <summary>
        /// 16-bit memory command delay in half bus clocks.
        /// </summary>
        [Description("16-bit memory command delay in half bus clocks")]
        Memory16Delay = 3 << 4,
    }

    /// <summary>
    /// Index 06h.
    /// </summary>
    [Flags]
    public enum Cs4031IsaWaitBits : byte
    {
        /// <summary>
        /// 8-bit cycles.
        /// </summary>
        [Description("8-bit cycles: 0 = 5 wait states, 1 = 4, 2 = 3, 3 = 2")]
        Wait8 = 3 << 2,

        /// <summary>
        /// 16-bit cycles.
        /// </summary>
        [Description("16-bit cycles: 0 = 3 wait states, 1 = 2, 2 = 1, 3 = 0")]
        Wait16 = 3 << 4,

        /// <summary>
        /// 1 = the address is held one clock longer after the command.
        /// </summary>
        [Description("1 = the address is held one clock longer after the command")]
        AddressHold = 1 << 7,
    }

    /// <summary>
    /// Index 07h.
    /// </summary>
    [Flags]
    public enum Cs4031IsaClockBits : byte
    {
        /// <summary>
        /// Bus clock from CLK2.
        /// </summary>
        [Description("Bus clock from CLK2: 0 = by 20, 1 = by 16, 2 = by 12, 8 = by 10, 9 = by 8, 10 = by 6, 11 = by 5, 12 = by 4, 13 = by 3")]
        Divider = 15 << 0,
    }

    /// <summary>
    /// Index 08h.
    /// </summary>
    [Flags]
    public enum Cs4031PerformanceBits : byte
    {
        /// <summary>
        /// Bus clocks the CPU is held after each refresh, 0 = none.
        /// </summary>
        [Description("Bus clocks the CPU is held after each refresh, 0 = none")]
        HoldTime = 127 << 0,

        /// <summary>
        /// 1 = empty the 486 cache at each hold.
        /// </summary>
        [Description("1 = empty the 486 cache at each hold")]
        FlushCache = 1 << 7,
    }

    /// <summary>
    /// Index 09h.
    /// </summary>
    [Flags]
    public enum Cs4031MiscellaneousBits : byte
    {
        /// <summary>
        /// 1 = the performance control of index 08h is on.
        /// </summary>
        [Description("1 = the performance control of index 08h is on")]
        Deturbo = 1 << 0,

        /// <summary>
        /// 1 = LGNT# is taken away when the DMA controller wants the bus.
        /// </summary>
        [Description("1 = LGNT# is taken away when the DMA controller wants the bus")]
        PreemptiveLocalBus = 1 << 1,

        /// <summary>
        /// 1 = timer 1 may ask for memory refresh.
        /// </summary>
        [Description("1 = timer 1 may ask for memory refresh")]
        RefreshEnable = 1 << 2,

        /// <summary>
        /// 1 = the chipset drives A20M# and LOUT, 0 = the pins are test inputs.
        /// </summary>
        [Description("1 = the chipset drives A20M# and LOUT, 0 = the pins are test inputs")]
        DriveA20 = 1 << 4,

        /// <summary>
        /// 1 = the emulated 8042 takes part in A20M#, 0 = port 92h alone.
        /// </summary>
        [Description("1 = the emulated 8042 takes part in A20M#, 0 = port 92h alone")]
        KeyboardA20 = 1 << 5,

        /// <summary>
        /// 1 = IRQ 1 comes over the control link, 0 = on its pin.
        /// </summary>
        [Description("1 = IRQ 1 comes over the control link, 0 = on its pin")]
        KeyboardIrqOverLink = 1 << 6,

        /// <summary>
        /// 1 = the math error logic is outside the chipset, 0 = inside.
        /// </summary>
        [Description("1 = the math error logic is outside the chipset, 0 = inside")]
        ExternalMathError = 1 << 7,
    }

    /// <summary>
    /// Index 0Ah.
    /// </summary>
    [Flags]
    public enum Cs4031DmaClockBits : byte
    {
        /// <summary>
        /// DMA clock from SCLK.
        /// </summary>
        [Description("DMA clock from SCLK: 0 = by 10, 1 = by 8, 2 = by 6, 8 = by 5, 9 = by 4, 10 = by 3, 11 = by 2.5, 12 = by 2, 13 = by 1.5")]
        Divider = 15 << 0,

        /// <summary>
        /// 1 = the clock chip inside is off, ports 70h and 71h go to one outside.
        /// </summary>
        [Description("1 = the clock chip inside is off, ports 70h and 71h go to one outside")]
        RtcDisable = 1 << 7,
    }

    /// <summary>
    /// Index 10h.
    /// </summary>
    [Flags]
    public enum Cs4031DramTimingBits : byte
    {
        /// <summary>
        /// Page hit read.
        /// </summary>
        [Description("Page hit read: 1 = 4-3-3-3, 0 = 3-2-2-2")]
        SlowRead = 1 << 0,

        /// <summary>
        /// RAS to CAS on a read.
        /// </summary>
        [Description("RAS to CAS on a read: 1 = 2 T states, 0 = 1")]
        ReadRasToCas = 1 << 2,

        /// <summary>
        /// RAS to CAS on a write.
        /// </summary>
        [Description("RAS to CAS on a write: 1 = 2 T states, 0 = 1")]
        WriteRasToCas = 1 << 3,

        /// <summary>
        /// 1 = one wait state on a page hit write.
        /// </summary>
        [Description("1 = one wait state on a page hit write")]
        WriteWait = 1 << 4,

        /// <summary>
        /// RAS precharge.
        /// </summary>
        [Description("RAS precharge: 1 = 3 T states, 0 = 2")]
        RasPrecharge = 1 << 5,
    }

    /// <summary>
    /// Index 11h.
    /// </summary>
    [Flags]
    public enum Cs4031DramSetupBits : byte
    {
        /// <summary>
        /// Bank 0 is interleaved.
        /// </summary>
        [Description("Bank 0 is interleaved")]
        Bank0Interleave = 1 << 0,

        /// <summary>
        /// Bank 1 is interleaved.
        /// </summary>
        [Description("Bank 1 is interleaved")]
        Bank1Interleave = 1 << 1,

        /// <summary>
        /// Bank 2 is interleaved.
        /// </summary>
        [Description("Bank 2 is interleaved")]
        Bank2Interleave = 1 << 2,

        /// <summary>
        /// Bank 3 is interleaved.
        /// </summary>
        [Description("Bank 3 is interleaved")]
        Bank3Interleave = 1 << 3,

        /// <summary>
        /// 1 = memory parity is checked, if port 61h bit 2 allows it.
        /// </summary>
        [Description("1 = memory parity is checked, if port 61h bit 2 allows it")]
        ParityEnable = 1 << 7,
    }

    /// <summary>
    /// Index 12h. Types: 0 = off, 1 = 256K deep chips, 2 = 1M deep, 3 = 4M deep.
    /// </summary>
    [Flags]
    public enum Cs4031DramConfig01Bits : byte
    {
        /// <summary>
        /// DRAM type of block 0.
        /// </summary>
        [Description("DRAM type of block 0")]
        Block0Type = 7 << 0,

        /// <summary>
        /// DRAM type of block 1.
        /// </summary>
        [Description("DRAM type of block 1")]
        Block1Type = 7 << 4,
    }

    /// <summary>
    /// Index 13h. Types: 0 = off, 1 = 256K deep chips, 2 = 1M deep, 3 = 4M deep.
    /// </summary>
    [Flags]
    public enum Cs4031DramConfig23Bits : byte
    {
        /// <summary>
        /// DRAM type of block 2.
        /// </summary>
        [Description("DRAM type of block 2")]
        Block2Type = 7 << 0,

        /// <summary>
        /// DRAM type of block 3.
        /// </summary>
        [Description("DRAM type of block 3")]
        Block3Type = 7 << 4,
    }

    /// <summary>
    /// Index 14h to 17h.
    /// </summary>
    [Flags]
    public enum Cs4031BlockStartBits : byte
    {
        /// <summary>
        /// Address bits A26-A20 of the start, so the start in megabytes.
        /// </summary>
        [Description("Address bits A26-A20 of the start, so the start in megabytes")]
        StartMegabyte = 127 << 0,
    }

    /// <summary>
    /// Index 18h.
    /// </summary>
    [Flags]
    public enum Cs4031VideoShadowBits : byte
    {
        /// <summary>
        /// 1 = A0000-AFFFF goes to DRAM, 0 = to the ISA bus.
        /// </summary>
        [Description("1 = A0000-AFFFF goes to DRAM, 0 = to the ISA bus")]
        ShadowA0000 = 1 << 0,

        /// <summary>
        /// 1 = B0000-BFFFF goes to DRAM, 0 = to the ISA bus.
        /// </summary>
        [Description("1 = B0000-BFFFF goes to DRAM, 0 = to the ISA bus")]
        ShadowB0000 = 1 << 1,

        /// <summary>
        /// 1 = a local bus device that does not answer is ended after about 60 clocks.
        /// </summary>
        [Description("1 = a local bus device that does not answer is ended after about 60 clocks")]
        LocalBusTimeout = 1 << 4,

        /// <summary>
        /// LDEV# is sampled at the end of 1 = the second T2, 0 = the first T2.
        /// </summary>
        [Description("LDEV# is sampled at the end of 1 = the second T2, 0 = the first T2")]
        LateLocalSample = 1 << 5,

        /// <summary>
        /// 1 = EADS# is driven for a local bus master.
        /// </summary>
        [Description("1 = EADS# is driven for a local bus master")]
        DriveEads = 1 << 6,

        /// <summary>
        /// 1 = write protected DRAM is kept in the 486 cache.
        /// </summary>
        [Description("1 = write protected DRAM is kept in the 486 cache")]
        CacheWriteProtected = 1 << 7,
    }

    /// <summary>
    /// Index 19h and 1Ah: 1 = the range goes to DRAM, 0 = to the ISA bus.
    /// </summary>
    [Flags]
    public enum Cs4031ShadowBits : byte
    {
        /// <summary>
        /// C0000-C3FFF.
        /// </summary>
        [Description("C0000-C3FFF")]
        RangeC0000 = 1 << 0,

        /// <summary>
        /// C4000-C7FFF.
        /// </summary>
        [Description("C4000-C7FFF")]
        RangeC4000 = 1 << 1,

        /// <summary>
        /// C8000-CBFFF.
        /// </summary>
        [Description("C8000-CBFFF")]
        RangeC8000 = 1 << 2,

        /// <summary>
        /// CC000-CFFFF.
        /// </summary>
        [Description("CC000-CFFFF")]
        RangeCC000 = 1 << 3,

        /// <summary>
        /// D0000-DFFFF.
        /// </summary>
        [Description("D0000-DFFFF")]
        RangeD0000 = 1 << 4,

        /// <summary>
        /// E0000-EFFFF.
        /// </summary>
        [Description("E0000-EFFFF")]
        RangeE0000 = 1 << 5,

        /// <summary>
        /// F0000-FFFFF.
        /// </summary>
        [Description("F0000-FFFFF")]
        RangeF0000 = 1 << 6,
    }

    /// <summary>
    /// Index 1Bh: 1 = an ISA access to the range selects the BIOS ROM.
    /// </summary>
    [Flags]
    public enum Cs4031RomSelectBits : byte
    {
        /// <summary>
        /// C0000-C3FFF.
        /// </summary>
        [Description("C0000-C3FFF")]
        RangeC0000 = 1 << 0,

        /// <summary>
        /// C4000-C7FFF.
        /// </summary>
        [Description("C4000-C7FFF")]
        RangeC4000 = 1 << 1,

        /// <summary>
        /// C8000-CBFFF.
        /// </summary>
        [Description("C8000-CBFFF")]
        RangeC8000 = 1 << 2,

        /// <summary>
        /// CC000-CFFFF.
        /// </summary>
        [Description("CC000-CFFFF")]
        RangeCC000 = 1 << 3,

        /// <summary>
        /// D0000-DFFFF.
        /// </summary>
        [Description("D0000-DFFFF")]
        RangeD0000 = 1 << 4,

        /// <summary>
        /// E0000-EFFFF.
        /// </summary>
        [Description("E0000-EFFFF")]
        RangeE0000 = 1 << 5,

        /// <summary>
        /// F0000-FFFFF.
        /// </summary>
        [Description("F0000-FFFFF")]
        RangeF0000 = 1 << 6,

        /// <summary>
        /// 1 = writes select the ROM too.
        /// </summary>
        [Description("1 = writes select the ROM too")]
        OnWrites = 1 << 7,
    }

    /// <summary>
    /// Index 1Ch.
    /// </summary>
    [Flags]
    public enum Cs4031SoftResetBits : byte
    {
        /// <summary>
        /// LIN pin.
        /// </summary>
        [Description("LIN pin: 1 = link input, 0 = test function")]
        LinInput = 1 << 1,

        /// <summary>
        /// 1 = the 8042 reset commands reset the CPU through the chipset.
        /// </summary>
        [Description("1 = the 8042 reset commands reset the CPU through the chipset")]
        KeyboardReset = 1 << 4,

        /// <summary>
        /// 1 = the chipset follows the 8042 A20 commands.
        /// </summary>
        [Description("1 = the chipset follows the 8042 A20 commands")]
        KeyboardA20 = 1 << 5,

        /// <summary>
        /// 1 = those commands are kept from the 8042 itself.
        /// </summary>
        [Description("1 = those commands are kept from the 8042 itself")]
        BlockKeyboardWrites = 1 << 7,
    }
}
