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
    /// The GX (a cgsix) in a Sun-4m SBus slot: on the LX's board, or the TurboGX+ card.
    /// </summary>
    /// <remarks>
    /// The registers, the video memory and the card's own FCode PROM are
    /// <see cref="SunSbusFramebuffer"/>, shared with the Sun-4c. The THC raster counters run from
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
        /// <param name="promSize">
        /// The size of the card's own FCode PROM, or 0 for a GX whose driver is in the boot PROM.
        /// </param>
        public Sun4mGxCard(uint slotBase, uint vramBytes, string name, int promSize = 0)
        {
            _card = SunSbusFramebuffer.CreateCgSix(slotBase, promSize == 0 ? "cgsix (on board)" : "cgsix", promSize, vramBytes);
            _gx = (SunCgSix)_card.Chip;
            _name = name;
        }

        /// <inheritdoc/>
        public string Name => _name;

        /// <summary>
        /// The cgsix.
        /// </summary>
        public SunCgSix Gx => _gx;

        /// <summary>
        /// True when the card takes an FCode PROM and has none yet.
        /// </summary>
        public bool NeedsProm => _card.NeedsProm;

        /// <inheritdoc/>
        public void Install(Sun4mSbusSlot slot, SpaceMemoryBuilder space0)
        {
            _gx.TimeSource = slot.ReadEmulatedNanoseconds;
            _gx.OnIRQ += asserted => slot.SetLevel(InterruptLevel, asserted);
            space0
                .Chip(_gx, _name)
                .Device(_card.VideoMemory, $"{_name} video memory");
        }

        /// <summary>
        /// Fits the card's own FCode PROM, on a bus that is built already: the host names its
        /// media folder only after it has built the machine.
        /// </summary>
        /// <param name="image">
        /// The PROM contents.
        /// </param>
        /// <param name="source">
        /// Where the image came from, for an error message.
        /// </param>
        /// <param name="space0">
        /// The CPU's view of the physical space the slot is in.
        /// </param>
        public void FitProm(byte[] image, string source, MemoryMapper space0)
        {
            _card.FitProm(image, source);
            space0.InstallDevice(_card.Prom!, $"{_name} FCode PROM");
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
