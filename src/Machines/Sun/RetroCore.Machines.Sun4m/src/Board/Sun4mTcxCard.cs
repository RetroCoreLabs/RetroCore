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
    /// The TCX on the SPARCstation 4's board, in the PROM's SBus slot 2.
    /// </summary>
    /// <remarks>
    /// Its driver is in the boot PROM, so it has no PROM of its own. The PROM gives it SBus level 5
    /// ("interrupts" 5, ss4.bin 0x15954).
    /// </remarks>
    internal sealed class Sun4mTcxCard : ISbusCard
    {
        private readonly SunTcx _tcx;

        private const int InterruptLevel = 5;

        /// <summary>
        /// Builds the TCX for a slot.
        /// </summary>
        /// <param name="slotBase">
        /// The first address of the slot.
        /// </param>
        /// <param name="name">
        /// The card's name, which is also the chip's place in the chip list.
        /// </param>
        public Sun4mTcxCard(uint slotBase, string name)
        {
            Name = name;
            _tcx = new SunTcx(slotBase);
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>
        /// The chip.
        /// </summary>
        public SunTcx Tcx => _tcx;

        /// <inheritdoc/>
        public void Install(Sun4mSbusSlot slot, SpaceMemoryBuilder space0)
        {
            _tcx.TimeSource = slot.ReadEmulatedNanoseconds;
            _tcx.OnInterrupt += asserted => slot.SetLevel(InterruptLevel, asserted);
            space0
                .Chip(_tcx, Name)
                .Device(_tcx.VideoMemory, $"{Name} video memory")
                .Device(_tcx.StippleSpace, $"{Name} stipple space")
                .Device(_tcx.BlitSpace, $"{Name} blit space");
        }

        /// <inheritdoc/>
        public void Schedule(MachineBase machine)
            => machine.RegisterDeviceByFrequency(_tcx, SunTcx.RefreshHz, $"{Name} (66 Hz vertical sync)");

        /// <inheritdoc/>
        public void Reset() => _tcx.Reset();
    }
}
