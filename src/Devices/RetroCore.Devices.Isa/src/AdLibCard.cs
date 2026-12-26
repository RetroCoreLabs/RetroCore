//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Sources for this card:
//
//  - "The Ad Lib Music Synthesizer Card - Programming Guide", Tero Töttö (freely distributable),
//    copy read: https://www.shot.org/mirrors/dos/dosdays.co.uk/media/adlib/MSC_PROG.pdf
//    p.3: "The port address is currently hard-wired to 388h" (218h, 288h and 318h are named as
//    addresses that "may" come with jumpers "in the future"); the card decodes 388h (index
//    register write, status register read) and 389h (data register, write only).
//    p.4 and p.6: the status register (D7 IRQ, D6 timer 1, D5 timer 2); p.6: "Timer interrupts
//    are not wired", and the detection sequence (timer 1 at FFh, status 00h then C0h, the
//    results ANDed with E0h "because the unused bits are undefined").
//    p.8: F-Num = frequency x 2^(20 - Block) / 49716 Hz, which gives the chip's sample rate.
//  - "Programming the AdLib/Sound Blaster FM Music Chips", Jeffrey S. Lee, version 2.0, 1992:
//    the same ports, the same detection sequence and "timer interrupts are not wired".
//  - AdLib Inc.'s own user guide for the card (34 pages) was not found online, so whether a
//    later card revision has jumpers is not checked against Ad Lib's own words (Nuget/BUGS.md).
//  - The chip: Yamaha "YM3812 Application Manual", catalog LSI-2438124, cited in
//    RetroCore.Chips.Yamaha.
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.Isa;
using RetroCore.Chips.Yamaha;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The Ad Lib Music Synthesizer Card: one Yamaha YM3812 FM chip at ports 388h and 389h, with
    /// no jumpers, no interrupt and no DMA.
    /// </summary>
    /// <remarks>
    /// <para><b>The ports</b> (Töttö, p.3): 388h is the chip with its A0 pin low (a write selects
    /// the register, a read is the status byte); 389h is the chip with A0 high (a write is the data
    /// for the selected register). What a read of 389h gives is in neither guide; the card answers
    /// FFh, the value of a bus nothing drives (Nuget/BUGS.md, row "AdLib card").</para>
    /// <para><b>No jumpers.</b> Töttö p.3: the address "is currently hard-wired to 388h".</para>
    /// <para><b>No interrupt.</b> Töttö p.6 and Lee: "Timer interrupts are not wired". The chip's
    /// IRQ pin goes nowhere; programs find the card by polling the status byte.</para>
    /// <para><b>The clock.</b> The guide's F-number formula (Töttö p.8) makes the sample rate
    /// 49716 Hz, which is a master clock of 72 x 49716 = 3.5795 MHz: the PC's 14.31818 MHz bus
    /// oscillator divided by four. The card's own crystal or divider was not seen (BUGS row). The
    /// chip is clocked once per sample period (72 master clocks, YM3812 Application Manual p.17).</para>
    /// <para><b>Reset.</b> Which bus line drives the chip's IC (reset) pin is in neither guide; the
    /// bus RESET DRV line is taken to reach it, so a reset machine is silent (BUGS row).</para>
    /// </remarks>
    // Year 0: the year the card came out is not in either guide.
    [IsaCard(Id = CardId, Name = "AdLib Music Synthesizer Card", Maker = "Ad Lib",
        Model = "Music Synthesizer Card", Year = 0, Width = IsaSlotWidth.Bits8,
        Description = "8-bit FM music card: a Yamaha YM3812 at ports 388h-389h, hard-wired, no interrupt, no DMA.")]
    public sealed class AdLibCard : IIsaCard
    {
        // ── Fields ──

        private readonly YM3812 _chip;

        // The slot while the card is fitted.
        private IIsaSlot? _slot;

        // ── Constants ──

        /// <summary>
        /// The card's id in card lists.
        /// </summary>
        public const string CardId = "adlib";

        /// <summary>
        /// The first port: the chip with A0 low (Töttö p.3, hard-wired).
        /// </summary>
        public const uint BasePort = 0x388;

        /// <summary>
        /// The number of ports the card decodes: 388h and 389h (Töttö p.3).
        /// </summary>
        public const int PortCount = 2;

        /// <summary>
        /// The chip's master clock: the PC bus oscillator, 14.31818 MHz, divided by four, worked
        /// out from the guide's 49716 Hz sample rate (Töttö p.8) times 72 (YM3812 Application
        /// Manual p.17). ASSUMPTION about where it comes from on the card: no schematic was seen.
        /// </summary>
        public const int MasterClockHz = 3_579_545;

        // ── Constructors ──

        /// <summary>
        /// Builds the card with its chip in the cleared state.
        /// </summary>
        public AdLibCard()
        {
            _chip = new YM3812("AdLib YM3812", MasterClockHz);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the card's YM3812.
        /// </summary>
        public YM3812 Chip => _chip;

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        // ── Public methods ──

        /// <inheritdoc/>
        /// <remarks>
        /// Ports 388h-389h only: the card has no jumper, no interrupt and no DMA.
        /// </remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            return new IsaResources().AddPorts(BasePort, BasePort + PortCount - 1);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts the two ports on the bus, the chip's clock at one call per sample period
        /// (<see cref="MasterClockHz"/> / 72) and the chip in the mixer. The card goes in with the
        /// power off, so the chip starts cleared.
        /// </remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            _chip.Reset();
            _slot = slot;
            slot.MapIo(new AdLibCardPorts(_chip, BasePort, "AdLib at 388h"));
            slot.Clock(_chip, MasterClockHz / (double)YM3812.MasterClocksPerSample, "AdLib YM3812");
            slot.AddSound(_chip);
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The bus RESET DRV line is taken to reach the chip's IC pin (neither guide says; BUGS
        /// row "AdLib card"): every register and both timers clear (YM3812 Application Manual p.5).
        /// </remarks>
        public void Reset()
        {
            _chip.Reset();
        }
    }
}
