//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The IRL(3:0) pins of the SuperSPARC (TMS390Z50): a new level reaches the pipeline three clocks after it is applied.
    /// </summary>
    /// <remarks>
    /// Viking User Documentation (Sun 800-4510-02, rev 2.00), the interrupt section in front of
    /// 7.5: "Interrupt requests are synchronized for three cycles after being applied to the
    /// IRL[3:0] pins", and a level that differs between the second and the third cycle is not
    /// presented. So a store that causes an interrupt is followed by a few more instructions
    /// before the trap, which the ECC test of the boot PROM (OBP 2.25, offset 0x8950) needs. Not
    /// modelled: the first, valid level staying up while a change goes through.
    /// Clocked at the processor's clock; asleep while no change is on its way.
    /// </remarks>
    public sealed class SuperSparcInterruptInput : IWakeableDevice
    {
        private const int SynchronizerClocks = 3;

        private DeviceWake? _wake;
        private int _applied;
        private int _presented;
        private int _remaining;

        /// <summary>
        /// Called when the level the pipeline sees changes.
        /// </summary>
        /// <param name="level">
        /// The interrupt level, 0 for none.
        /// </param>
        public delegate void LevelPresentedHandler(int level);

        /// <summary>
        /// Raised with the level the pipeline now sees.
        /// </summary>
        public event LevelPresentedHandler? LevelPresented;

        /// <summary>
        /// Applies a level to the pins.
        /// </summary>
        /// <param name="level">
        /// The interrupt level, 0 for none.
        /// </param>
        /// <param name="clocksIntoInstruction">
        /// Clocks the instruction that causes the change has already taken and the scheduler has
        /// not counted yet: the wait for its fetch from the boot PROM. 0 for a change from a device.
        /// </param>
        public void Apply(int level, int clocksIntoInstruction)
        {
            _wake?.Invoke();
            _applied = level;
            _remaining = SynchronizerClocks + clocksIntoInstruction;
        }

        /// <summary>
        /// A reset: no request is on the pins or on its way.
        /// </summary>
        public void Reset()
        {
            _wake?.Invoke();
            _applied = 0;
            _remaining = 0;
            Present();
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            if (_remaining == 0)
            {
                return;
            }
            if (tick.Clocks < _remaining)
            {
                _remaining -= (int)tick.Clocks;
                return;
            }
            _remaining = 0;
            Present();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            return _remaining == 0 ? IWakeableDevice.NoWorkUntilWoken : _remaining - 1;
        }

        private void Present()
        {
            if (_presented == _applied)
            {
                return;
            }
            _presented = _applied;
            LevelPresented?.Invoke(_presented);
        }
    }
}
