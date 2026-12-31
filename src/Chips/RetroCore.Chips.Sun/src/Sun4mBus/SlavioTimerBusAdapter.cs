//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// Bus-side adapter for one SLAVIO timer channel. Sun-4m installs two:
    /// channel 0 (system counter) at <c>0x71D10000</c> and channel 1 (CPU0
    /// counter) at <c>0x71D00000</c>.
    /// </summary>
    /// <remarks>
    /// The processor window is 16 bytes (limit, counter, non-resetting limit, start/stop).
    /// The system window is 20 bytes: the same four words, the fourth reserved, plus the
    /// timer configuration register at <c>+0x10</c> (NCR89C105 Table 6-25).
    /// </remarks>
    [Chip(SlavioTimer.CountRateHz,
        Name = "SLAVIO Timer",
        Description = "SLAVIO 32-bit counter/timer — LIMIT, COUNTER, COUNTER_NORST, STATUS. One channel per CPU plus one system channel. Drives IPL 10 (system) and IPL 14 (per-CPU profiling).",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SLAVIO",
        Year = 1992)]
    [ChipRegisterMap(typeof(SlavioProcessorCounterRegister), RegionName = ProcessorRegion, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(SlavioSystemCounterRegister), RegionName = SystemRegion, RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SlavioTimerBusAdapter : MmioRegisterAdapter, IRegisterRegionFilter
    {
        private const string ProcessorRegion = "Processor counter";
        private const string SystemRegion = "System counter";

        private readonly SlavioTimer _timer;
        private readonly int _channel;

        /// <summary>Construct the adapter for the given <paramref name="channel"/> (0 = system, 1 = CPU0).</summary>
        public SlavioTimerBusAdapter(SlavioTimer timer, int channel, uint baseAddress)
            : base(baseAddress, windowSize: channel == 0 ? 0x14u : 0x10u)
        {
            _timer = timer;
            _channel = channel;
            Name = channel == 0 ? "SLAVIO Timer (system)" : "SLAVIO Timer (CPU0)";
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Channel 0 is the counter shared by all processors, the others are the counter of one processor.
        /// </remarks>
        public bool HasRegisterRegion(string? regionName) => regionName == (_channel == 0 ? SystemRegion : ProcessorRegion);

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset)
            => _timer.ReadChannelRegister(_channel, wordOffset);

        /// <inheritdoc/>
        /// <remarks>
        /// A peek of the limit register leaves the interrupt and L set.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset)
            => _timer.ReadChannelRegister(_channel, wordOffset, peek: true);

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value)
            => _timer.WriteChannelRegister(_channel, wordOffset, value);
    }
}
