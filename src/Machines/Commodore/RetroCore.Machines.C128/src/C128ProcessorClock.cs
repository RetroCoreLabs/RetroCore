//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.C128
{
    /// <summary>
    /// The clock the 8502 of the C128 reports its bus accesses to. At 1 MHz each access is one clock of the
    /// chips, and the VIC can hold the processor. At 2 MHz the processor has two accesses in one clock of the
    /// chips, so the scheduler gets a clock for every second one.
    /// </summary>
    /// <remarks>
    /// <para>It stands between the 8502 and the scheduler, as the clock logic of the board does: the processor
    /// reports each access here, this class gives the scheduler the clocks of the chips, and it drives the RDY
    /// pin of the 8502, which is wired to the VIC's BA output and is not looked at while the processor runs at
    /// 2 MHz.</para>
    /// <para>Read off two programs of the public C128 test collection, both written on real machines.
    /// "2mhztest" comes with photos of a real C128D that show which bytes of the instructions around a change of
    /// speed were on the bus in which half of a cycle: a store in $D030 comes after the chips had their clock,
    /// so the clock after the store still has the old speed. "timing-change0" stays level with the beam with 121
    /// clocks a line (2 x 63 less 5) and counts 8 clocks for an INC of $D020 against 6 for one of RAM: the chips
    /// in $D000-$DFFF are reached in the second half only, and the VIC needs the first half to refresh the
    /// memory, five times in each raster line.</para>
    /// </remarks>
    internal sealed class C128ProcessorClock : ICpuAccessClock
    {
        private readonly DeviceScheduler _scheduler;
        private readonly Vic2Base _vic;
        private readonly CpuMOS6502 _cpu;
        private readonly IoChipsAt _ioChipsAt;

        // Whether the 8502 has two bus accesses in the current clock of the chips. Follows Fast one clock later.
        private bool _twoAccesses;

        // With two: whether the next one is the second.
        private bool _secondHalf;

        /// <summary>
        /// Connects the 8502 to the scheduler of the machine.
        /// </summary>
        /// <param name="scheduler">
        /// The machine's scheduler, set to the clock of the chips.
        /// </param>
        /// <param name="vic">
        /// The VIC-IIe: its BA output holds the processor, and it takes the first half of some clocks.
        /// </param>
        /// <param name="cpu">
        /// The 8502, for its RDY pin.
        /// </param>
        /// <param name="ioChipsAt">
        /// Tells whether an address reaches the chips in $D000-$DFFF as the memory is banked now.
        /// </param>
        public C128ProcessorClock(DeviceScheduler scheduler, Vic2Base vic, CpuMOS6502 cpu, IoChipsAt ioChipsAt)
        {
            _scheduler = scheduler;
            _vic = vic;
            _cpu = cpu;
            _ioChipsAt = ioChipsAt;
        }

        /// <summary>
        /// Tells whether an address reaches the chips in $D000-$DFFF.
        /// </summary>
        /// <param name="address">
        /// The address, in $D000-$DFFF.
        /// </param>
        /// <returns>
        /// True when the chips are banked in there.
        /// </returns>
        public delegate bool IoChipsAt(ushort address);

        /// <summary>
        /// Gets or sets a value indicating whether the 8502 runs at 2 MHz (bit 0 of $D030). The accesses follow
        /// from the next clock of the chips on.
        /// </summary>
        public bool Fast { get; set; }

        /// <summary>
        /// Gets a value indicating whether the 8502 has two bus accesses in the current clock of the chips.
        /// </summary>
        public bool TwoAccesses => _twoAccesses;

        /// <summary>
        /// Goes back to one access in each clock at once: after a reset, and while the Z80 runs.
        /// </summary>
        public void UseOneAccess()
        {
            _secondHalf = false;
            UseTwoAccesses(false);
        }

        /// <inheritdoc/>
        public int BeforeAccess(int clocks, uint address, bool isWrite)
        {
            _cpu.SetReady(ClockForOneAccess(address));
            return 0;
        }

        /// <inheritdoc/>
        public void AfterInstruction(int clocks)
        {
        }

        // Gives the chips their clock when this access begins one, and tells the level of the RDY pin.
        private bool ClockForOneAccess(uint address)
        {
            if (_twoAccesses)
            {
                if (!_secondHalf && !WaitsForSecondHalf(address))
                {
                    _secondHalf = true;
                    return true;
                }

                // The chips see both halves here, before the access of the second one: the byte of the first
                // half is CpuMOS6502.LastBusByte, that of the second CpuMOS6502.PeekDataBus().
                _secondHalf = false;
                _scheduler.ProcessTicks(1);
                UseTwoAccesses(Fast);
                return true;
            }

            _scheduler.ProcessTicks(1);
            UseTwoAccesses(Fast);
            return !_vic.BaActive;
        }

        // The number of bus accesses of the 8502 in the next clock of the chips.
        private void UseTwoAccesses(bool two)
        {
            _twoAccesses = two;
            _vic.CpuHasWholeBus = two;
        }

        // Whether an access that could be done in the first half of the cycle is done in the second.
        private bool WaitsForSecondHalf(uint address)
        {
            return (address >= 0xD000 && address <= 0xDFFF && _ioChipsAt((ushort)address)) || _vic.RefreshIsNext;
        }
    }
}
