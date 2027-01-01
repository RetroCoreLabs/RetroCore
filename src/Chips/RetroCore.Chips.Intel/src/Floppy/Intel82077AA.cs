//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Intel.Floppy
{
    /// <summary>
    /// 82077AA-compatible floppy disk controller: the eight-byte register set (DOR, MSR / DSR,
    /// FIFO, DIR / CCR) in front of the shared 8272A-compatible core.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// Built from the NCR82077 Floppy Disk Controller Core chapter of the SBus I/O Chipset
    /// Data Manual (NCR89C105, Rev. 1.0, March 1993), which is part three of the SPARCclassic
    /// Engine OEM Technical Manual (801-3137-10). That core is "compatible with 82077AA-1".
    /// Page numbers "8-n" are from that chapter; "6-n" are from the 89C105 chapter.
    /// <para><b>Registers (page 8-32, A2..A0)</b></para>
    /// Offsets from the base:
    ///  - +2 DOR, read and write.
    ///  - +4 MSR on a read, DSR on a write.
    ///  - +5 FIFO.
    ///  - +7 DIR on a read, CCR on a write.
    /// <para><b>DOR (page 8-37)</b></para>
    /// Bits 1-0 select a drive, bit 2 low holds the controller in reset until it is written as
    /// 1, bit 3 is DMAGATE, bits 7-4 are the four motor enables. All bits are 0 after a
    /// hardware reset (page 6-33), so the controller starts held in reset. DMAGATE gates the
    /// INT pin ("a high setting is used to system enable INT", page 8-37); the 89C105 says
    /// it "must be set to 1 after system reset to allow floppy interrupts to be seen"
    /// (page 6-33).
    /// <para><b>Not modelled yet (throws)</b></para>
    /// Not modelled yet, so these fail loudly:
    ///  - SRA, SRB (+0, +1) and the reserved test register (+6): which interface mode the
    ///    IDENT and CONFIG pins pick (page 8-8) decides whether SRA and SRB exist, and the
    ///    host chip's manual does not say which mode it straps.
    ///  - TDR (+3): the 89C105 address map (Table 6-15) does not list it.
    ///  - the DIR read (+7): its layout depends on the same interface mode (pages 8-41 to 8-43).
    ///  - any register access while DOR bit 2 holds the controller in reset: the manual does
    ///    not say what the registers do then.
    ///  - LOCK: the result byte layout is in a figure the text copy of the manual lost.
    ///  - PERPENDICULAR MODE: the manual gives the byte layout but not what the OW bit does.
    ///  - RELATIVE SEEK.
    /// Everything the shared core does not model (data commands, power-down) also throws.
    /// <para><b>Clock</b></para>
    /// 24 MHz: the 89C105 drives the core from its fpy_clk24 pin, "24 MHz clock for floppy"
    /// (the floppy crystal pins 48 to 50 in the pin list of the 89C105 chapter, and Figure 6-45
    /// "Floppy Controller Clock Inputs", page 6-74). The chip keeps time from the scheduler's
    /// emulated nanoseconds, so this rate sets how often it looks, not how fast it counts.
    /// </remarks>
    [Chip(24_000_000,
        Name = "Intel 82077AA",
        Description = "Floppy disk controller, 82077AA-compatible (NCR82077 core): DOR, MSR/DSR, FIFO, DIR/CCR",
        Manufacturer = "Intel",
        PartNumber = "82077AA",
        Year = 1990)]
    [ChipRegisterMap(typeof(Intel82077AARegister))]
    [ChipIndirectRegisterMap(typeof(Intel82077AAInternalRegister), RegionName = "Internal registers")]
    public sealed class Intel82077AA : FloppyControllerCore, IIndirectRegisterFile
    {
        // ── Register offsets (page 8-32) ──────────────────────────────────

        /// <summary>
        /// Offset of the digital output register.
        /// </summary>
        public const uint RegisterDor = 2;

        /// <summary>
        /// Offset of the main status register (read) and data rate select register (write).
        /// </summary>
        public const uint RegisterMsrDsr = 4;

        /// <summary>
        /// Offset of the FIFO.
        /// </summary>
        public const uint RegisterFifo = 5;

        /// <summary>
        /// Offset of the digital input register (read) and configuration control register (write).
        /// </summary>
        public const uint RegisterDirCcr = 7;

        // ── DOR bits (page 8-37) ──────────────────────────────────────────

        /// <summary>
        /// DOR bit 2: 0 holds the controller in reset.
        /// </summary>
        public const byte DOR_NOT_RESET = 0x04;

        /// <summary>
        /// DOR bit 3: DMAGATE, lets INT out of the chip.
        /// </summary>
        public const byte DOR_DMAGATE = 0x08;

        // ── Commands only the 82077 has (pages 8-26 to 8-29) ──────────────

        private const byte CmdVersion = 0x10;
        private const byte CmdPerpendicular = 0x12;
        private const byte CmdLock = 0x14;

        /// <summary>
        /// The VERSION result: "the FDC is an 82077 enhanced FDC" (page 8-27).
        /// </summary>
        private const byte VersionResult = 0x90;

        private byte _dor;

        /// <summary>
        /// A CPU access to one of the registers, for tracing.
        /// </summary>
        /// <param name="offset">
        /// The register offset from the base, 0 to 7.
        /// </param>
        /// <param name="value">
        /// The byte read or written.
        /// </param>
        /// <param name="isWrite">
        /// <c>true</c> for a write.
        /// </param>
        public delegate void RegisterAccessHandler(uint offset, byte value, bool isWrite);

        /// <summary>
        /// Raised on every CPU read and write of a register (debugger peeks are not reported).
        /// A write is reported before the controller acts on it, a read after the byte is known.
        /// </summary>
        public event RegisterAccessHandler? OnRegisterAccess;

        /// <summary>
        /// Build the controller at a base address.
        /// </summary>
        /// <param name="baseAddress">
        /// The address of register 0 (SRA); the chip decodes eight byte addresses from there.
        /// </param>
        public Intel82077AA(uint baseAddress)
            : base(baseAddress, 8, "Intel 82077AA")
        {
            Name = "Intel 82077AA FDC";
            Reset();
        }

        /// <summary>
        /// The digital output register as last written.
        /// </summary>
        public byte DigitalOutput => _dor;

        /// <summary>
        /// True while DOR bit 2 holds the controller in reset.
        /// </summary>
        public bool HeldInReset => (_dor & DOR_NOT_RESET) == 0;

        /// <summary>
        /// The RESET pin: the core is reset and the DOR cleared, which holds the controller in
        /// reset until software writes DOR bit 2 (page 6-33). A hardware reset also clears
        /// LOCK (page 8-10).
        /// </summary>
        public override void Reset()
        {
            _dor = 0;
            HardwareResetCore();
        }

        /// <summary>
        /// A CPU read.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public override byte ReadByte(uint address)
        {
            byte value = Read(address, consume: true);
            OnRegisterAccess?.Invoke(address - StartAddress, value, false);
            return value;
        }

        /// <summary>
        /// A debugger read: the same byte, nothing consumed.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        public override byte PeekByte(uint address) => Read(address, consume: false);

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => PeekInternalRegister(registerIndex);

        /// <summary>
        /// A CPU write.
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
            uint offset = address - StartAddress;
            OnRegisterAccess?.Invoke(offset, value, true);
            if (offset == RegisterDor)
            {
                WriteDigitalOutput(value);
                return;
            }
            RequireRunning(offset, isRead: false);
            if (offset == RegisterMsrDsr)
            {
                WriteDataRateSelect(value);
                return;
            }
            if (offset == RegisterFifo)
            {
                WriteFifo(value);
                return;
            }
            if (offset == RegisterDirCcr)
            {
                // CCR (page 8-44): bits 1-0 select the data rate; the rest have no function.
                SetDataRate(value & 3);
                return;
            }
            throw UnmodelledRegister(offset, isRead: false);
        }

        /// <summary>
        /// Time runs only while DOR bit 2 is 1.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the controller is out of reset.
        /// </returns>
        protected override bool IsRunning() => !HeldInReset;

        /// <summary>
        /// INT leaves the chip only while DOR DMAGATE is 1 (page 8-37).
        /// </summary>
        /// <returns>
        /// <c>true</c> when DMAGATE is set.
        /// </returns>
        protected override bool InterruptOutputEnabled() => (_dor & DOR_DMAGATE) != 0;

        /// <summary>
        /// Lengths of the 82077-only commands.
        /// </summary>
        /// <param name="first">
        /// The command byte.
        /// </param>
        /// <returns>
        /// The length in bytes, or 0 for an invalid command.
        /// </returns>
        protected override int VariantCommandLength(byte first)
        {
            if (first == CmdVersion) return 1;
            if ((first & 0x7F) == CmdLock)
            {
                throw new NotSupportedException(
                    $"Intel 82077AA: LOCK (0x{first:X2}) is not modelled. Its result byte layout is in a figure on page 8-29 that the text copy of the manual does not have.");
            }
            if (first == CmdPerpendicular)
            {
                throw new NotSupportedException(
                    "Intel 82077AA: PERPENDICULAR MODE (0x12) is not modelled. Page 8-29 gives the byte layout but not what the OW bit does to D3-D0.");
            }
            if ((first & 0xBF) == 0x8F)
            {
                throw new NotSupportedException(
                    $"Intel 82077AA: RELATIVE SEEK (0x{first:X2}) is not modelled yet.");
            }
            return 0;
        }

        /// <summary>
        /// Runs an 82077-only command.
        /// </summary>
        /// <param name="command">
        /// The command and parameter bytes.
        /// </param>
        protected override void ExecuteVariantCommand(ReadOnlySpan<byte> command)
        {
            if (command[0] == CmdVersion)
            {
                // Page 8-27: no execution phase, no interrupt, one result byte.
                SetResult1(VersionResult);
                return;
            }
            throw new InvalidOperationException($"Intel 82077AA: command 0x{command[0]:X2} was accepted but has no execution step.");
        }

        /// <summary>
        /// DUMPREG byte 7 is LOCK, 0, D3-D0, GAP, WGATE (page 8-28). LOCK and PERPENDICULAR
        /// MODE are not modelled, so they never leave their reset state of 0.
        /// </summary>
        /// <returns>
        /// 0.
        /// </returns>
        protected override byte DumpregByte7() => 0;

        /// <summary>
        /// A software reset (DOR or DSR) returns CONFIGURE to its defaults. LOCK would keep
        /// EFIFO and FIFOTHR (page 8-10), but LOCK is never set in this model.
        /// </summary>
        protected override void SoftwareResetConfigure()
        {
            ConfigureByte1 = 0;
            ConfigureByte2 = 0x20;   // EIS 0, EFIFO 1 (FIFO disabled), POLL 0 (enabled), FIFOTHR 0
            Pretrk = 0;
        }

        /// <summary>
        /// The read side of every register.
        /// </summary>
        /// <param name="address">
        /// Byte address.
        /// </param>
        /// <param name="consume">
        /// <c>false</c> for a debugger peek.
        /// </param>
        /// <returns>
        /// The byte read.
        /// </returns>
        private byte Read(uint address, bool consume)
        {
            uint offset = address - StartAddress;
            if (offset == RegisterDor) return _dor;
            RequireRunning(offset, isRead: true);
            if (offset == RegisterMsrDsr) return MainStatus();
            if (offset == RegisterFifo) return ReadFifo(consume);
            throw UnmodelledRegister(offset, isRead: true);
        }

        /// <summary>
        /// DOR write (page 8-37): bit 2 low enters reset and holds it; writing it as 1 lets
        /// the controller run again. DMAGATE is applied to the INT pin at once.
        /// </summary>
        /// <param name="value">
        /// The byte written.
        /// </param>
        private void WriteDigitalOutput(byte value)
        {
            bool wasHeld = HeldInReset;
            _dor = value;
            if (HeldInReset)
            {
                if (!wasHeld) SoftwareReset();
            }
            else if (wasHeld)
            {
                // The reset ends: the core starts from its reset state, polling first.
                SoftwareReset();
            }
            RefreshInterruptOutput();
        }

        /// <summary>
        /// Throws for a register access while DOR bit 2 holds the controller in reset.
        /// </summary>
        /// <param name="offset">
        /// The register offset.
        /// </param>
        /// <param name="isRead">
        /// <c>true</c> for a read.
        /// </param>
        private void RequireRunning(uint offset, bool isRead)
        {
            if (!HeldInReset) return;
            throw new NotSupportedException(
                $"Intel 82077AA: {(isRead ? "read of" : "write to")} register +{offset} while DOR bit 2 holds the controller in reset. Page 8-37 does not say what the registers do then.");
        }

        /// <summary>
        /// The error for a register this model does not have.
        /// </summary>
        /// <param name="offset">
        /// The register offset.
        /// </param>
        /// <param name="isRead">
        /// <c>true</c> for a read.
        /// </param>
        /// <returns>
        /// The exception to throw.
        /// </returns>
        private static NotSupportedException UnmodelledRegister(uint offset, bool isRead)
        {
            string what = offset switch
            {
                0 => "SRA",
                1 => "SRB",
                3 => "TDR",
                6 => "the reserved test register",
                7 => "DIR",
                _ => "register +" + offset,
            };
            return new NotSupportedException(
                $"Intel 82077AA: {(isRead ? "read of" : "write to")} {what} is not modelled. Its layout or presence depends on the IDENT / CONFIG strapping (page 8-8), which the host chip's manual does not give.");
        }
    }
}
