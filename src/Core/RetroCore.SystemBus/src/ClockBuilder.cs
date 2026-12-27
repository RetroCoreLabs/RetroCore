//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// The clocks of the board: which parts run on a clock, how fast, and in what order.
    /// </summary>
    /// <remarks>
    /// <code>
    /// .Clocks(985_248)
    ///     .Chip(vic, "VIC-II")
    ///     .Chip(mouse, "1351 mouse", 985_248 / 512.0)
    ///     .Last(serialBus, "serial bus")
    /// </code>
    /// The machine starts these clocks with one call, <c>MachineBase.ConnectBoard()</c>. Parts due in the
    /// same clock are called in the order written here.
    /// </remarks>
    public sealed class ClockBuilder
    {
        private readonly MachineBuilder _machineBuilder;

        internal ClockBuilder(MachineBuilder machineBuilder)
        {
            _machineBuilder = machineBuilder;
        }

        /// <summary>A part that gets every clock of the board.</summary>
        /// <param name="device">The part.</param>
        /// <param name="name">Its name on the board.</param>
        /// <returns>This builder.</returns>
        public ClockBuilder Chip(ISchedulableDevice device, string name)
            => Add(device, name, _machineBuilder.Wiring.ClockHz, last: false);

        /// <summary>A part with a slower clock of its own.</summary>
        /// <param name="device">The part.</param>
        /// <param name="name">Its name on the board.</param>
        /// <param name="frequencyHz">Its clocks per emulated second; not above the clock of the board.</param>
        /// <returns>This builder.</returns>
        public ClockBuilder Chip(ISchedulableDevice device, string name, double frequencyHz)
            => Add(device, name, frequencyHz, last: false);

        /// <summary>
        /// The part that gets every clock of the board after all others, so it sees what they did in the
        /// same clock. Nothing can be added after it.
        /// </summary>
        /// <param name="device">The part.</param>
        /// <param name="name">Its name on the board.</param>
        /// <returns>This builder.</returns>
        public ClockBuilder Last(ISchedulableDevice device, string name)
            => Add(device, name, _machineBuilder.Wiring.ClockHz, last: true);

        /// <summary>
        /// A part on the board that needs no clock, such as a keyboard matrix. It is listed with the
        /// other parts for the debugger and the tools.
        /// </summary>
        /// <param name="chip">The part.</param>
        /// <returns>This builder.</returns>
        public ClockBuilder Unclocked(IChip chip)
        {
            _machineBuilder.TrackLifecycleDeviceOnce(chip);
            return this;
        }

        /// <summary>Goes on to the interrupt lines.</summary>
        /// <returns>The interrupt builder.</returns>
        public InterruptBuilder Interrupts() => _machineBuilder.Interrupts();

        /// <summary>Goes back to the memory map.</summary>
        /// <returns>The memory builder.</returns>
        public MemoryBuilder Memory() => _machineBuilder.Memory();

        /// <summary>Builds the bus.</summary>
        /// <returns>The system bus.</returns>
        public SystemBus Build() => _machineBuilder.Build();

        private ClockBuilder Add(ISchedulableDevice device, string name, double frequencyHz, bool last)
        {
            _machineBuilder.Wiring.AddClocked(device, name, frequencyHz, last);

            // A chip with a clock is a chip on the board, so the debugger and the tools list it.
            if (device is IChip chip)
            {
                _machineBuilder.TrackLifecycleDeviceOnce(chip);
            }
            return this;
        }
    }
}
