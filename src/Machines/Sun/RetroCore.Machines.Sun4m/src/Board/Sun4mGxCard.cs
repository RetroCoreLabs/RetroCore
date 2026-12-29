//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// The GX (a cgsix) on the LX's board, in an SBus slot.
    /// </summary>
    /// <remarks>
    /// The registers and the video memory are <see cref="SunSbusFramebuffer"/>, shared with the cards
    /// (<see cref="SunSbusScreenSlots"/>). Its driver is in the boot PROM. The THC raster counters run from
    /// the machine's emulated time; without it a wait for vertical sync never ends. One tick per
    /// frame sets the new-frame latch the host publishes on.
    /// </remarks>
    public sealed class Sun4mGxCard : ISbusCard
    {
        private readonly SunSbusFramebuffer _card;
        private readonly SunCgSix _gx;
        private readonly string _name;

        /// <summary>
        /// The vertical sync rate, the 66 Hz SunCgSix declares for 1152x900.
        /// </summary>
        public const double RefreshHz = 66.0;

        // The GX drives SBIRQ5* (Single Chip GX/TGX Theory of Operations, Sun, July 1993).
        private const int InterruptLevel = 5;

        /// <summary>
        /// Builds the GX.
        /// </summary>
        /// <param name="slotBase">
        /// The first physical address of the slot it goes in.
        /// </param>
        /// <param name="vramBytes">
        /// The video memory fitted.
        /// </param>
        /// <param name="name">
        /// The card's name, which is also the chip's place in the chip list.
        /// </param>
        public Sun4mGxCard(uint slotBase, uint vramBytes, string name)
        {
            _card = SunSbusFramebuffer.CreateCgSix(slotBase, "cgsix (on board)", promSize: 0, vramBytes);
            _gx = (SunCgSix)_card.Chip;
            _name = name;
        }

        /// <inheritdoc/>
        public string Name => _name;

        /// <summary>
        /// The cgsix.
        /// </summary>
        public SunCgSix Gx => _gx;

        /// <inheritdoc/>
        public void Install(Sun4mSbusSlot slot, SpaceMemoryBuilder space0)
        {
            _gx.TimeSource = slot.ReadEmulatedNanoseconds;
            _gx.OnIRQ += asserted => slot.SetLevel(InterruptLevel, asserted);
            space0
                .Chip(_gx, _name)
                .Device(_card.VideoMemory, $"{_name} video memory");
        }

        /// <inheritdoc/>
        public void Schedule(MachineBase machine)
        {
            machine.RegisterDeviceByFrequency(_gx, RefreshHz, $"{_name} (66 Hz vertical sync)");
        }

        /// <inheritdoc/>
        public void Reset() => _card.Reset();
    }
}
