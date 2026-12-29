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
    /// The SPARCstation 5's own sound: the APC controller with its CS4231 codec, on the board.
    /// </summary>
    /// <remarks>
    /// The SS5 PROM names it SUNW,CS4231 at its SBus slot 4, offset 0xC000000, and SunOS prints
    /// "SBus slot 4 0xc000000 pri 9 (sbus level 5)". The PROM's slot 4 is slave select 110, slot 3
    /// of <see cref="Sun4mSbus"/>. See <see cref="SunApcAudio"/> for what is not built.
    /// </remarks>
    internal sealed class Sun4mApcAudioCard : ISbusCard
    {
        private readonly SunApcAudio _audio;
        private Sun4mSbusSlot? _slot;

        private const uint RegistersOffset = 0x0C00_0000u;

        /// <summary>
        /// Builds the controller and its codec for a slot.
        /// </summary>
        /// <param name="slotBase">
        /// The first address of the slot.
        /// </param>
        /// <param name="name">
        /// The card's name, which is also the chip's place in the chip list.
        /// </param>
        public Sun4mApcAudioCard(uint slotBase, string name)
        {
            Name = name;
            _audio = new SunApcAudio(slotBase + RegistersOffset, new Cs4231Codec("CS4231 (on board)", ReadTime));
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <summary>
        /// The controller.
        /// </summary>
        public SunApcAudio Audio => _audio;

        /// <inheritdoc/>
        public void Install(Sun4mSbusSlot slot, SpaceMemoryBuilder space0)
        {
            _slot = slot;
            space0.Chip(_audio, Name);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing runs by itself: the codec reads the time when it is asked.
        /// </remarks>
        public void Schedule(MachineBase machine)
        {
        }

        /// <inheritdoc/>
        public void Reset() => _audio.Reset();

        // The codec is built before the machine has a clock; its time starts at 0 then.
        private long ReadTime() => _slot?.ReadEmulatedNanoseconds() ?? 0;
    }
}
