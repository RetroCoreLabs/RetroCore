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
    /// The GX (a cgsix) as an SBus device: on the LX it is on the board, in slot 3.
    /// </summary>
    /// <remarks>
    /// The cgsix register window starts at the RAMDAC, slot + 0x200000, and the frame buffer is at
    /// slot + 0x800000. The THC raster counters run from the machine's emulated time; without it
    /// a wait for vertical sync never ends. One tick per frame sets the new-frame latch the host
    /// publishes on.
    /// </remarks>
    public sealed class Sun4mGxCard : ISbusCard
    {
        private readonly SunCgSix _gx;
        private readonly string _name;

        /// <summary>
        /// The cgsix register window's offset in the slot (it starts at the RAMDAC).
        /// </summary>
        public const uint RamdacOffset = 0x0020_0000u;

        /// <summary>
        /// The frame buffer's offset in the slot.
        /// </summary>
        public const uint VramOffset = 0x0080_0000u;

        /// <summary>
        /// The vertical sync rate, the 66 Hz SunCgSix declares for 1152x900.
        /// </summary>
        public const double RefreshHz = 66.0;

        /// <summary>
        /// Builds the GX.
        /// </summary>
        /// <param name="vramBytes">
        /// The video memory fitted.
        /// </param>
        /// <param name="name">
        /// The card's name, which is also the chip's place in the chip list.
        /// </param>
        public Sun4mGxCard(uint vramBytes, string name)
        {
            // cpuType 0: the FHC configuration register reports a SPARC host.
            _gx = new SunCgSix(cpuType: 0, name: "cgsix (on board)", vramBytes: vramBytes);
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
            _gx.SetRegisterBaseAddress(slot.Base + RamdacOffset);
            _gx.SetVramBaseAddress(slot.Base + VramOffset);
            _gx.TimeSource = slot.ReadEmulatedNanoseconds;
            space0
                .Chip(_gx, _name)
                .Device(_gx.Vram, $"{_name} video memory");
        }

        /// <inheritdoc/>
        public void Schedule(MachineBase machine)
        {
            machine.RegisterDeviceByFrequency(_gx, RefreshHz, $"{_name} (66 Hz vertical sync)");
        }

        /// <inheritdoc/>
        public void Reset() => _gx.Reset();
    }
}
