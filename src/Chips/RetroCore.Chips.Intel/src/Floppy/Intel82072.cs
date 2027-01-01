//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Intel.Floppy
{
    /// <summary>
    /// Register map of the Intel 82072 for the Cli chip browser: two byte ports.
    /// </summary>
    /// <remarks>
    /// Offset 0 is two registers on one address: a read is the main status register, a
    /// write is the data rate select register. The bit table is for the read side, the MSR.
    /// </remarks>
    public enum Intel82072Register
    {
        /// <summary>
        /// Offset 0 -- MSR on a read, DSR on a write.
        /// </summary>
        [System.ComponentModel.Description("Read: main status register (MSR). Write: data rate select register (DSR)")]
        [ChipRegisterBits(typeof(Intel82072MainStatusBits), Access = RegisterAccess.ReadWrite)]
        StatusDataRate = 0,

        /// <summary>
        /// Offset 1 -- the FIFO.
        /// </summary>
        [System.ComponentModel.Description("FIFO -- a read takes the next result byte, a write gives a command or parameter byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Fifo = 1,
    }

    /// <summary>
    /// Bits of the 82072 main status register, as named by the
    /// <see cref="FloppyControllerCore"/> <c>MSR_*</c> constants and the DRV x BUSY bits
    /// <c>MainStatus</c> sets.
    /// </summary>
    [Flags]
    public enum Intel82072MainStatusBits : byte
    {
        /// <summary>
        /// Bit 0 -- drive 0 busy.
        /// </summary>
        [System.ComponentModel.Description("DRV 0 BUSY: drive 0 is seeking or recalibrating")]
        Drive0Busy = 1 << 0,

        /// <summary>
        /// Bit 1 -- drive 1 busy.
        /// </summary>
        [System.ComponentModel.Description("DRV 1 BUSY: drive 1 is seeking or recalibrating")]
        Drive1Busy = 1 << 1,

        /// <summary>
        /// Bit 2 -- drive 2 busy.
        /// </summary>
        [System.ComponentModel.Description("DRV 2 BUSY: drive 2 is seeking or recalibrating")]
        Drive2Busy = 1 << 2,

        /// <summary>
        /// Bit 3 -- drive 3 busy.
        /// </summary>
        [System.ComponentModel.Description("DRV 3 BUSY: drive 3 is seeking or recalibrating")]
        Drive3Busy = 1 << 3,

        /// <summary>
        /// Bit 4 CB -- command in progress.
        /// </summary>
        [System.ComponentModel.Description("CB: a command is in progress")]
        CommandBusy = 1 << 4,

        /// <summary>
        /// Bit 5 NON-DMA -- non-DMA execution phase.
        /// </summary>
        [System.ComponentModel.Description("NON-DMA: execution phase of a non-DMA transfer")]
        NonDma = 1 << 5,

        /// <summary>
        /// Bit 6 DIO -- transfer direction.
        /// </summary>
        [System.ComponentModel.Description("DIO: 1 = the host reads the FIFO, 0 = the host writes it")]
        DataInput = 1 << 6,

        /// <summary>
        /// Bit 7 RQM -- request for master.
        /// </summary>
        [System.ComponentModel.Description("RQM: the host may transfer a byte through the FIFO")]
        RequestForMaster = 1 << 7,
    }

    /// <summary>
    /// Intel 82072 CHMOS floppy disk controller: two byte registers, the main status /
    /// data rate select register at +0 and the FIFO at +1.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// The 82072 data sheet (Intel order number 290122) is not available online. This model
    /// is built from:
    ///  - the 82077AA data sheet (Intel 290166-007, May 1994), the 82072's successor. Its
    ///    section numbers are cited as "77 n.n". It describes the 82072 directly in two
    ///    places: the DSR "is the same as used in the 82072 except that the internal/external
    ///    PLL select bit is removed" (77 2.1.5), and the 82072 register set is MSR, DSR and
    ///    FIFO (77 Table 7-1).
    ///  - the SPARCstation-1 Programmer's Model 4.2.1.8 (S4 Chip Set 960-1043-03, PDF p21):
    ///    the 82072 at 0xF7200000, MSR / DSR at +0, FIFO at +1.
    ///  - the commands a SPARCstation driver sends to an 82072, for the parts the 82077AA
    ///    sheet does not cover.
    /// <para><b>Where the 82072 may differ from the 82077AA (marked "82072?" in the code)</b></para>
    /// Places where this model has to assume the 82072 behaves like its successor:
    ///  - DSR bit 5 is PLL select on the 82072 (77 2.1.5). It is stored; it changes nothing.
    ///  - CONFIGURE parameter byte 1 is 0 on the 82077AA. On the 82072 drivers write a
    ///    motor-off timeout there and read it back as DUMPREG result byte 7; no data sheet
    ///    we have says so. This model stores the byte and returns it as DUMPREG byte 7, and
    ///    does nothing else with it.
    ///  - Drive polling after a reset, and its four "ready changed" interrupts (77 7.4,
    ///    8.2), are taken from the 82077AA's 8272A-compatible behaviour.
    ///  - VERSION, LOCK, PERPENDICULAR MODE, RELATIVE SEEK and MOTOR (0x0B, an 82072-only
    ///    command) are not known for the 82072: they throw.
    /// <para><b>Not modelled yet (throws)</b></para>
    /// Not modelled yet, so these fail loudly:
    ///  - every data command (READ / WRITE DATA, READ ID, FORMAT, VERIFY, SCAN, READ TRACK):
    ///    there is no data path to a drive yet.
    ///  - power-down (DSR bit 6).
    /// <para><b>Drives</b></para>
    /// The controller sees a drive only through its lines: TRK0, WP and the step pulses
    /// it sends. <see cref="FloppyControllerCore.DriveResolver"/> returns the drive a unit number reaches, or
    /// null when nothing answers; with no drive every input line reads inactive.
    /// <para><b>Time</b></para>
    /// Step pulses and the polling interrupt run on emulated time from
    /// <see cref="FloppyControllerCore.Clock"/>. A command byte is taken as soon as it is written; the data
    /// sheet gives no figure for the time RQM stays low after a write (77 4.1).
    /// </remarks>
    [Chip(0,
        Name = "Intel 82072",
        Description = "CHMOS floppy disk controller (8272A-compatible core, MSR/DSR + FIFO)",
        Manufacturer = "Intel",
        PartNumber = "82072",
        Year = 1987)]
    [ChipRegisterMap(typeof(Intel82072Register))]
    [ChipIndirectRegisterMap(typeof(Intel82072InternalRegister), RegionName = "Internal registers")]
    public sealed class Intel82072 : FloppyControllerCore, IIndirectRegisterFile
    {
        /// <summary>
        /// DSR bit 5: internal / external PLL select (82072 only, 77 2.1.5).
        /// </summary>
        public const byte DSR_PLL = 0x20;

        // Commands the 82072 is not known to have (see the remarks).
        private const byte CmdMotor = 0x0B;
        private const byte CmdVersion = 0x10;
        private const byte CmdPerpendicular = 0x12;
        private const byte CmdLock = 0x14;

        /// <summary>
        /// Build the controller at a base address.
        /// </summary>
        /// <param name="baseAddress">
        /// Address of the MSR / DSR register; the FIFO is at +1.
        /// </param>
        /// <param name="windowBytes">
        /// How many addresses the board's chip select covers. The chip has one address pin, A0, so in a
        /// longer window the two registers repeat.
        /// </param>
        public Intel82072(uint baseAddress, uint windowBytes = 2)
            : base(baseAddress, windowBytes, "Intel 82072")
        {
            Name = "Intel 82072 FDC";
            Reset();
        }

        /// <summary>
        /// The RESET pin: every register except the SPECIFY values is cleared, the data rate
        /// goes to 250 Kbps and precompensation to its default (77 2.2.1, 8.2), then polling
        /// starts.
        /// </summary>
        public override void Reset()
        {
            HardwareResetCore();
        }

        /// <summary>
        /// A CPU read: the MSR at +0, the next result byte at +1.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public override byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <summary>
        /// A debugger read: the same bytes, nothing consumed.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public override byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => PeekInternalRegister(registerIndex);

        /// <summary>
        /// One read path for <see cref="ReadByte"/> and <see cref="PeekByte"/>: the MSR at +0,
        /// the next result byte at +1. A peek does not take the result byte off the FIFO, and
        /// reads 0 where a CPU read of an empty FIFO throws.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <param name="peek">
        /// <c>true</c> for a debugger read that must change nothing.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        private byte ReadImpl(uint address, bool peek)
        {
            if (IsStatusAddress(address)) return MainStatus();
            return ReadFifo(consume: !peek);
        }

        // A0 = 0: MSR / DSR; A0 = 1: the FIFO.
        private bool IsStatusAddress(uint address) => ((address - StartAddress) & 1) == 0;

        /// <summary>
        /// A CPU write: the DSR at +0, a command or parameter byte at +1.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public override void WriteByte(uint address, byte value)
        {
            // Time up to the write first: the core sleeps between its timer events.
            CatchUp();
            if (IsStatusAddress(address))
            {
                WriteDataRateSelect(value);
                return;
            }
            WriteFifo(value);
        }

        /// <summary>
        /// The 82072 has no commands beyond the shared set that this model knows of; the
        /// 82077AA-only ones and MOTOR throw because what the 82072 does with them is not
        /// documented.
        /// </summary>
        /// <param name="first">
        /// The command byte.
        /// </param>
        /// <returns>
        /// 0: an invalid command.
        /// </returns>
        protected override int VariantCommandLength(byte first)
        {
            if (first == CmdVersion || first == CmdPerpendicular || (first & 0x7F) == CmdLock
                || first == CmdMotor || (first & 0xBF) == 0x8F)
            {
                throw new NotSupportedException(
                    $"Intel 82072: command 0x{first:X2} exists on the 82077AA (or is sent to the 82072 by drivers) but what the 82072 does with it is not documented anywhere we have.");
            }
            return 0;
        }

        /// <summary>
        /// Never reached: <see cref="VariantCommandLength"/> accepts no command.
        /// </summary>
        /// <param name="command">
        /// The command and parameter bytes.
        /// </param>
        protected override void ExecuteVariantCommand(ReadOnlySpan<byte> command)
        {
            throw new InvalidOperationException($"Intel 82072: command 0x{command[0]:X2} was accepted but has no execution step.");
        }

        /// <summary>
        /// DUMPREG byte 7 is the 82072's CONFIGURE byte 1, the motor-off timeout (82072?).
        /// </summary>
        /// <returns>
        /// CONFIGURE byte 1.
        /// </returns>
        protected override byte DumpregByte7() => ConfigureByte1;

        /// <summary>
        /// The 82072 has no LOCK (77 5.3.2): a software reset returns all of CONFIGURE to
        /// its defaults.
        /// </summary>
        protected override void SoftwareResetConfigure()
        {
            ConfigureByte1 = 0;
            ConfigureByte2 = 0x20;   // EIS 0, EFIFO 1 (FIFO disabled), POLL 0 (enabled), FIFOTHR 0
            Pretrk = 0;
        }
    }
}
