//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Chips.Ncr.SCSI.NCR5380;

namespace RetroCore.Chips.Apple.SCSI
{
    /// <summary>
    /// On-board Macintosh SCSI controller card: the NCR5380 host adapter together with the
    /// <see cref="SCSIBus"/> it drives, presented as a single scheduler-driven "controller card".
    /// </summary>
    /// <remarks>
    /// <para>
    /// Mac II-family logic boards (Mac IIci, SE/30, ...) carry an NCR5380 (53C80) as the SCSI host
    /// adapter. The chip itself is asynchronous silicon — on real hardware it has no clock input and
    /// it does not "own" or clock the bus; transfers run off the REQ/ACK handshake. So the chip must
    /// stay pure and must NOT reach out and tick the bus. This small card is the piece of board glue
    /// the device scheduler ticks: on each tick it advances the host chip's internal timer and then
    /// clocks the whole SCSI bus so every attached target's timer also advances.
    /// </para>
    /// <para>
    /// Tick ordering matches <c>Sun3SIBoard.Tick()</c> — initiator (NCR5380) first, then the bus —
    /// so a selected target's bus-settle timer fires AFTER the initiator has driven SEL + the target
    /// ID onto the bus. Without the bus clock a selected target never asserts BSY, the initiator's
    /// SELECT handshake times out, and no command or data ever flows (the symptom that left the Mac
    /// IIci ROM boot scan reading zero blocks).
    /// </para>
    /// <para>
    /// The card is scheduling-only: SCSI register access and the pseudo-DMA window remain on the
    /// <see cref="NCR5380SCSI"/> chip (an <c>IMemoryDevice</c>) exactly as the machine wires them.
    /// Targets are still created/mounted against the shared <see cref="SCSIBus"/> by the machine.
    /// </para>
    /// </remarks>
    // NOTE on Cli chip-browser decoration (retrocore-chip-cli-decoration skill):
    //   - [Chip] identity is present so the card shows up in chip.list with a real name + vendor.
    //   - NO [ChipRegisterMap]: this card has NO bus-accessible registers of its own. The SCSI
    //     registers live on the wrapped NCR5380 host adapter (decorate / inspect THAT chip — it has
    //     its own [Chip] + [ChipRegisterMap] with the 8 53C80 registers). chip.ports on this card
    //     correctly reports "no register map". The card is pure board glue (scheduler tick + the
    //     synchronous pseudo-DMA pump), so there is nothing register-mapped to decode here.
    [Chip(0,
        Name = "Mac SCSI Controller",
        Description = "On-board Macintosh SCSI controller: NCR5380 (53C80) host adapter + the SCSI bus it drives, presented as one scheduler-ticked card",
        Manufacturer = "Apple",
        PartNumber = "N/A",
        Year = 1987)]
    public sealed class MacScsiController : ChipBase, IWakeableDevice, IChipHost
    {
        /// <summary>
        /// Upper bound on pump steps spent waiting for one pseudo-DMA byte's DRQ.
        /// </summary>
        /// <remarks>
        /// Caps the synchronous CPU-halt emulation so a stuck bus can never hang a host memory
        /// access; far more than the handful of chip+bus steps a healthy per-byte REQ/ACK handshake
        /// needs.
        /// </remarks>
        private const int PseudoDmaStallGuard = 8192;

        /// <summary>The shared SCSI bus this card drives (host adapter + target devices).</summary>
        private readonly SCSIBus _bus;

        /// <summary>The NCR5380 host-adapter chip on this card (the SCSI initiator).</summary>
        private readonly NCR5380SCSI _ncr;

        // The scheduler's wake, also handed to the 5380 so its register accesses wake the card.
        private DeviceWake? _wake;

        /// <summary>
        /// Create a Macintosh SCSI controller card around an existing NCR5380 host adapter and the
        /// SCSI bus it is attached to.
        /// </summary>
        /// <param name="ncr">
        /// The NCR5380 host-adapter chip (already constructed and attached to <paramref name="bus"/>).
        /// </param>
        /// <param name="bus">
        /// The shared SCSI bus carrying the host adapter and any target devices.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ncr"/> or <paramref name="bus"/> is null.
        /// </exception>
        public MacScsiController(NCR5380SCSI ncr, SCSIBus bus)
        {
            _ncr = ncr ?? throw new ArgumentNullException(nameof(ncr));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            Name = "Mac SCSI Controller";
        }

        /// <summary>The NCR5380 host adapter chip on this card.</summary>
        /// <value>
        /// The SCSI initiator silicon; register access / pseudo-DMA are driven through it.
        /// </value>
        public NCR5380SCSI Ncr => _ncr;

        /// <summary>
        /// The NCR5380, which holds the registers of this card.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => new object[] { _ncr };

        /// <summary>The SCSI bus this card drives.</summary>
        /// <value>
        /// The shared bus the host adapter and all target devices are attached to.
        /// </value>
        public SCSIBus Bus => _bus;

        /// <inheritdoc/>
        public override string ChipType => "Mac SCSI Controller";

        /// <summary>
        /// Advance the controller one scheduler tick: step the NCR5380 host adapter, then clock the
        /// whole SCSI bus so every target device's internal timer advances too.
        /// </summary>
        /// <remarks>
        /// Initiator-before-bus ordering is deliberate (see the type remarks): the target's
        /// bus-settle timer must fire only after the initiator has presented SEL + the target ID, so
        /// the target can assert BSY and complete SELECTION.
        /// </remarks>
        /// <remarks>
        /// The 5380 is itself a device on the bus, added first because it is built before any
        /// target, so one bus clock steps it and then every target, in that order. The card used to
        /// step the 5380 directly as well, which counted its timer twice per clock.
        /// </remarks>
        public override void Tick()
        {
            if (!IsEnabled) return;
            _bus.Clock();
        }

        /// <summary>
        /// Runs the SCSI bus for the scheduler tick's whole clock count.
        /// </summary>
        /// <remarks>
        /// Every device on the bus (the 5380 and the targets) works from one countdown timer, so a
        /// clock before the next timer runs out only counts down, and the card sleeps through such
        /// clocks (<see cref="ClocksUntilWork"/>). A 5380 register access or pseudo-DMA byte, a
        /// reset, or a disk mounted or removed wakes it first (<see cref="Wake"/>).
        /// </remarks>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many card clocks have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (!IsEnabled) return;
            _bus.Run(tick.Clocks);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _ncr.HostWake = wake;
        }

        /// <summary>
        /// The clocks before the next one on which a device on the bus steps.
        /// </summary>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no timer runs.
        /// A disabled card answers 0: it may be enabled again with nothing to wake it.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;
            long idle = _bus.ClocksUntilWork();
            return idle == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : idle;
        }

        /// <summary>
        /// Brings the sleeping card up to this moment before outside work: the machine calls it when
        /// a disk is mounted on or removed from the bus.
        /// </summary>
        public void Wake() => _wake?.Invoke();

        /// <summary>
        /// Synchronous pseudo-DMA byte READ for the Mac's DRQ window (the IIci has no real DMA
        /// controller — it maps the window straight onto the 5380).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The 5380 latches only ONE input byte at a time. In every Macintosh after the Plus the general
        /// logic does not acknowledge the transfer to the CPU until the SCSI controller is ready with the
        /// byte, so the CPU waits (Guide to the Macintosh Family Hardware, 2nd edition, page 79). Reading <see cref="NCR5380SCSI.DmaRead"/>
        /// per host access without first waiting for DRQ races ahead of the per-byte REQ/ACK latch and
        /// returns zero — which made the IIci boot Driver-Descriptor read come back all zeros and the
        /// disk be rejected.
        /// </para>
        /// <para>
        /// Our memory model is synchronous, so this is the CPU-halt equivalent: pump BOTH the chip's
        /// timer AND the SCSI bus (so every target's timer advances) until the chip latches a fresh
        /// byte and asserts DRQ, then consume it with <see cref="NCR5380SCSI.DmaRead"/> (which clears
        /// DRQ and re-arms the chip for the next byte). The chip alone cannot advance a target — the
        /// bus must be clocked too — which is exactly why this lives on the card and not in the pure
        /// chip.
        /// </para>
        /// </remarks>
        /// <returns>The next byte of the DATA-IN transfer.</returns>
        public byte PseudoDmaReadByte()
        {
            int guard = 0;
            Wake();
            while (!_ncr.DrqAsserted && _ncr.IsDmaModeActive && guard++ < PseudoDmaStallGuard)
            {
                _bus.Clock();  // the 5380 first (latches a byte when REQ is seen), then every target
            }

            return _ncr.DmaRead(); // consume latched byte, clear DRQ, re-arm chip timer for next byte
        }

        /// <summary>
        /// Synchronous pseudo-DMA byte WRITE — the write-direction counterpart of
        /// <see cref="PseudoDmaReadByte"/>.
        /// </summary>
        /// <remarks>
        /// Pumps the chip + bus until the chip signals it can accept a byte (DRQ), then presents the
        /// byte with <see cref="NCR5380SCSI.DmaWrite"/>, which re-arms the chip to push it to the target.
        /// </remarks>
        /// <param name="value">The byte to send to the selected target.</param>
        public void PseudoDmaWriteByte(byte value)
        {
            int guard = 0;
            Wake();
            while (!_ncr.DrqAsserted && _ncr.IsDmaModeActive && guard++ < PseudoDmaStallGuard)
            {
                _bus.Clock();  // the 5380 first (raises DRQ when ready), then every target
            }

            _ncr.DmaWrite(value); // present the byte, clear DRQ, re-arm chip timer to push to the target
        }

        /// <summary>
        /// Reset the controller to its power-on state by resetting the underlying NCR5380 host
        /// adapter. Idempotent; the bus itself holds no card-owned state.
        /// </summary>
        public override void Reset()
        {
            Wake();
            _ncr.Reset();
        }
    }
}
