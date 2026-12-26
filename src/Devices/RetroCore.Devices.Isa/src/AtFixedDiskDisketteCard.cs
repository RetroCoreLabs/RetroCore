//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source for this card: IBM Personal Computer AT Technical Reference, 1502494, March 1984
// (bitsavers: pdf/ibm/pc/at/1502494_PC_AT_Technical_Reference_Mar84.pdf), the chapter
// "IBM Personal Computer AT Fixed Disk and Diskette Drive Adapter" (page numbers are the
// chapter's own):
//  - p.1, Description: the adapter "connects to the system board using one of the system
//    expansion slots" and controls the diskette drives and the fixed disk drives, two fixed
//    drives and one diskette drive or one fixed drive and two diskette drives.
//  - p.1-2, Task File: the eight task file registers at 1F0-1F7 (primary) or 170-177
//    (secondary).
//  - p.5, Drive/Head Register: "For access to heads 8 through 15, bit 3 of the fixed disk
//    register (address hex 3F6) must be set to 1."
//  - p.10-11, Diskette Function: DOR at 3F2, the digital input register, data register 3F5.
//  - Interfaces (p.27-28): the address table, primary and secondary for each function:
//    diskette 3F2/372 DOR (write), 3F4/374 main status (read), 3F5/375 data, 3F7/377 digital
//    input register (read) and diskette control register (write); fixed disk 1F0-1F7/170-177
//    and the fixed disk register at 3F6/376 (write). "DMA request is level 2 and interrupt
//    request is level 6" for the diskette function; "Interrupt request is level 14" for the
//    fixed disk function. "The I/O addresses, recognized by the adapter for either the fixed
//    disk or the diskette function, are independently selected by jumpers."
// The System Board chapter of the same book: the I/O address map (1F0-1F8 fixed disk, 3F0-3F7
// diskette controller) and the interrupt table (IRQ 14 fixed disk controller, IRQ 6 diskette
// controller).
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Intel.DMA;
using RetroCore.Chips.Nec.Floppy.UPD765;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The IBM PC AT Fixed Disk and Diskette Drive Adapter: one 16-bit card with the AT's hard
    /// disk interface (task file, fixed disk register, IRQ 14) and its floppy controller (a
    /// uPD765, IRQ 6, DMA channel 2).
    /// </summary>
    /// <remarks>
    /// <para><b>What it is here.</b> The card the IBM AT shipped with (Technical Reference, March
    /// 1984, the adapter's own chapter). Before 2026-11-17 the same ports were built into the
    /// PC/AT board of this emulator; the chips and the drives are still the machine's (its
    /// floppy controller and its first IDE channel, with the drives mounted on them), and the
    /// card puts their ports, interrupt lines, DMA channel and clocks on the bus through its slot.
    /// It is in the default card set (<c>PcAtDefaultCards</c> in the PC/AT package), so a machine has its
    /// drives A: and C: as before.</para>
    /// <para><b>The jumpers</b> (Interfaces, p.27-28): the fixed disk function answers at
    /// 1F0h-1F7h with its fixed disk register at 3F6h (primary) or at 170h-177h and 376h
    /// (secondary); the diskette function at 3F0h (primary) or 370h (secondary). The book says
    /// the two are "independently selected by jumpers" without naming the jumpers, so they are
    /// named here by function (<c>disk</c>, <c>diskette</c>). The interrupt lines and the DMA
    /// channel do not move: IRQ 14 for the fixed disk at either address, IRQ 6 and DMA 2 for the
    /// diskette.</para>
    /// <para><b>Not the IBM card's controller.</b> IBM's adapter carries its own disk controller
    /// for ST-506 drives; here the drives are IDE (ATA) drives, which carry the controller
    /// themselves and answer the same task file (Nuget/BUGS.md, row "PC/AT disk adapter cards").
    /// The fixed disk register at 3F6h is the ATA Device Control register on a write and
    /// Alternate Status on a read (<see cref="AtIdeControlPort"/>), as before.</para>
    /// <para><b>The diskette ports</b> are the ones the board gave the floppy controller before:
    /// base + 0 to 5 and base + 7. The book's table lists only base + 2, 4, 5 and 7 for the IBM
    /// card (BUGS row). Base + 6 belongs to the fixed disk function.</para>
    /// <para><b>RESET DRV</b> does not reset the floppy controller or the IDE drives, as before
    /// the controllers were cards; the book says the DOR is cleared by the I/O interface reset
    /// line (p.10). BUGS row.</para>
    /// <para>Only one such card can be fitted: the machine has one floppy controller and one
    /// first IDE channel for it.</para>
    /// </remarks>
    [IsaCard(Id = CardId, Name = "IBM AT Fixed Disk and Diskette Drive Adapter", Maker = "IBM",
        Model = "Personal Computer AT Fixed Disk and Diskette Drive Adapter", Year = 1984, Width = IsaSlotWidth.Bits16,
        WasOnBoard = true,
        Description = "16-bit hard disk and floppy controller: hard disks (IDE drives) at 1F0h-1F7h and 3F6h on IRQ 14, floppy drives at 3F0h on IRQ 6 and DMA 2.")]
    [IsaJumper(DiskJumper, "Fixed disk addresses", Choices = "1F0|170", Default = "1F0", Hex = true,
        Labels = "1F0=1F0h-1F7h and 3F6h (primary)|170=170h-177h and 376h (secondary)")]
    [IsaJumper(DisketteJumper, "Diskette addresses", Choices = "3F0|370", Default = "3F0", Hex = true,
        Labels = "3F0=3F0h-3F5h and 3F7h (primary)|370=370h-375h and 377h (secondary)")]
    public sealed class AtFixedDiskDisketteCard : IIsaCard
    {
        // ── Fields ──

        private readonly AtaBus _channel;
        private readonly UPD765FDC _fdc;
        private readonly double _fdcClockHz;
        private readonly FloppyDmaPeripheral _dma;
        private readonly AtaInterruptHandler _diskInterrupt;
        private readonly FdcInterruptHandler _disketteInterrupt;
        private readonly FdcDataRequestHandler _disketteRequest;

        // The slot while the card is fitted.
        private IIsaSlot? _slot;

        // ── Constants ──

        /// <summary>
        /// The card's id in card lists.
        /// </summary>
        public const string CardId = "atdisk";

        /// <summary>
        /// The name of the fixed disk address jumper.
        /// </summary>
        public const string DiskJumper = "disk";

        /// <summary>
        /// The name of the diskette address jumper.
        /// </summary>
        public const string DisketteJumper = "diskette";

        /// <summary>
        /// The fixed disk function's interrupt line, at either address (Interfaces, p.28).
        /// </summary>
        public const int DiskIrq = 14;

        /// <summary>
        /// The diskette function's interrupt line (Interfaces, p.28).
        /// </summary>
        public const int DisketteIrq = 6;

        /// <summary>
        /// The diskette function's DMA channel (Interfaces, p.28).
        /// </summary>
        public const int DisketteDma = 2;

        // ── Constructors ──

        /// <summary>
        /// Builds the card around the machine's first IDE channel and floppy controller.
        /// </summary>
        /// <param name="channel">
        /// The IDE channel the hard disks are on.
        /// </param>
        /// <param name="fdc">
        /// The floppy controller, built at ports 3F0h-3F7h; the card hands it its ports by offset
        /// from that base, so it answers at either jumper setting.
        /// </param>
        /// <param name="fdcClockHz">
        /// The rate the floppy controller is clocked at.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="channel"/> or <paramref name="fdc"/> is null.
        /// </exception>
        public AtFixedDiskDisketteCard(AtaBus channel, UPD765FDC fdc, double fdcClockHz)
        {
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
            _fdc = fdc ?? throw new ArgumentNullException(nameof(fdc));
            _fdcClockHz = fdcClockHz;
            _dma = new FloppyDmaPeripheral(fdc);
            _diskInterrupt = OnDiskInterrupt;
            _disketteInterrupt = OnDisketteInterrupt;
            _disketteRequest = OnDisketteRequest;
        }

        // ── Properties ──

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        // ── Public methods ──

        /// <summary>
        /// Gets the first task file port a setting of the fixed disk jumper selects.
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// 1F0h or 170h.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="settings"/> is null.
        /// </exception>
        public static uint DiskBase(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return (uint)settings.GetNumber(DiskJumper);
        }

        /// <summary>
        /// Gets the fixed disk register's port for a setting of the fixed disk jumper.
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// 3F6h for the primary addresses, 376h for the secondary.
        /// </returns>
        public static uint DiskRegisterPort(IsaJumperSettings settings) => DiskBase(settings) == 0x1F0 ? 0x3F6u : 0x376u;

        /// <summary>
        /// Gets the diskette function's base port for a setting of the diskette jumper.
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// 3F0h or 370h.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="settings"/> is null.
        /// </exception>
        public static uint DisketteBase(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return (uint)settings.GetNumber(DisketteJumper);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The task file (8 ports), the fixed disk register, IRQ 14; the diskette ports base + 0
        /// to 5 and base + 7, IRQ 6 and DMA 2.
        /// </remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            uint disk = DiskBase(settings);
            uint diskette = DisketteBase(settings);
            return new IsaResources()
                .AddPorts(disk, disk + 7)
                .AddPorts(DiskRegisterPort(settings), DiskRegisterPort(settings))
                .AddIrq(DiskIrq)
                .AddPorts(diskette, diskette + 5)
                .AddPorts(diskette + 7, diskette + 7)
                .AddIrq(DisketteIrq)
                .AddDma(DisketteDma);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts the task file, the fixed disk register and the diskette ports on the bus, the
        /// floppy controller on DMA channel 2, and the IDE channel and floppy controller on the
        /// machine's clock; then follows both chips' interrupt lines and the floppy controller's
        /// DMA request.
        /// </remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            uint disk = DiskBase(settings);
            uint diskRegister = DiskRegisterPort(settings);
            uint diskette = DisketteBase(settings);
            bool primaryDisk = disk == 0x1F0;
            _slot = slot;
            // The names the board gave these ports before they were on a card, for the primary
            // addresses; the address in the name otherwise.
            slot.MapIo(new AtIdeAdapter(_channel, disk, primaryDisk ? "AT IDE (primary)" : "AT IDE (adapter at 170h)"));
            // The fixed disk register, 3F6h (376h): a write is ATA Device Control (bit 1 nIEN,
            // interrupt enable active low; bit 2 SRST, software reset), a read is Alternate Status
            // (the Status bits without acknowledging the interrupt). It sits between the diskette
            // ports, which is why the diskette function is two decoders (AtDiskettePorts for base
            // + 0 to 5, AtDisketteControlPort for base + 7) and never answers base + 6. Without
            // this port the BIOS's boot-from-C soft-reset pulse (out 3F6h,04 then out 3F6h,00)
            // never reaches the drive, the ERROR register (1F1h) never posts 01h ("device 0
            // passed diagnostic") and the BIOS reports "DISK BOOT FAILURE". It is an
            // AtIdeControlPort so the chip browser shows it by name.
            slot.MapIo(new AtIdeControlPort(_channel, diskRegister,
                primaryDisk ? "AT IDE device control (0x3F6)" : "AT IDE adapter device control (0x376)"));
            slot.MapIo(new AtDiskettePorts(_fdc, diskette, diskette == 0x3F0 ? "NEC uPD765A FDC" : "NEC uPD765A FDC at 370h"));
            slot.MapIo(new AtDisketteControlPort(_fdc, diskette + 7, "Diskette control (0x" + (diskette + 7).ToString("X3") + ")"));
            slot.AttachDma(DisketteDma, _dma);
            // The channel lets a drive's busy time pass on its clock; without it a command written
            // to the drive is never carried out (AtaBus.ClockHz).
            slot.Clock(_channel, AtaBus.ClockHz, "IDE channel");
            slot.Clock(_fdc, _fdcClockHz, "uPD765 FDC");
            _channel.OnInterruptChange += _diskInterrupt;
            _fdc.OnIRQ += _disketteInterrupt;
            _fdc.OnDRQ += _disketteRequest;
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _channel.OnInterruptChange -= _diskInterrupt;
            _fdc.OnIRQ -= _disketteInterrupt;
            _fdc.OnDRQ -= _disketteRequest;
            _slot = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing, as before the controllers were cards (see the class remarks and the BUGS row).
        /// </remarks>
        public void Reset()
        {
        }

        // ── Private methods ──

        // ATA INTRQ of the channel: IRQ 14.
        private void OnDiskInterrupt(bool asserted) => _slot?.SetIrq(DiskIrq, asserted);

        // The floppy controller's interrupt: IRQ 6.
        private void OnDisketteInterrupt(bool asserted) => _slot?.SetIrq(DisketteIrq, asserted);

        // The floppy controller's DMA request: DREQ 2.
        private void OnDisketteRequest(bool requesting) => _slot?.SetDmaRequest(DisketteDma, requesting);

        // ── Nested types ──

        // The floppy controller as the device on DMA channel 2: its DACK data path and its
        // terminal-count input (uPD765 data sheet, the DMA mode).
        private sealed class FloppyDmaPeripheral : IDmaPeripheral
        {
            private readonly UPD765FDC _fdc;

            public FloppyDmaPeripheral(UPD765FDC fdc)
            {
                _fdc = fdc;
            }

            public byte DmaRead()
            {
                return _fdc.DmaRead();
            }

            public void DmaWrite(byte value)
            {
                _fdc.DmaWrite(value);
            }

            public void TerminalCount()
            {
                _fdc.TerminalCount();
            }
        }
    }
}
