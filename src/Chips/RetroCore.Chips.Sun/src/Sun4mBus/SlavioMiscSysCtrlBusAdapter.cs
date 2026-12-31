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
    /// Bus-side adapter for the 4-byte SLAVIO SYSCTRL register (0x70000000).
    /// Uses the buffered <see cref="MmioRegisterAdapter"/> pattern so that
    /// the clear-on-read SYS_RESETSTAT bit only fires its side-effect once
    /// per 32-bit access — not four times.
    /// </summary>
    [Chip(0,
        Name = "SLAVIO SysCtrl",
        Description = "SLAVIO system control register — software reset, reset-status (clear-on-read), watchdog. 4 bytes at PA 0x70000000.",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SLAVIO",
        Year = 1992)]
    [ChipRegisterMap(typeof(SlavioSystemControlRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SlavioMiscSysCtrlBusAdapter : MmioRegisterAdapter
    {
        private readonly SlavioMisc _misc;

        /// <summary>Construct the adapter at <paramref name="baseAddress"/> (canonical 0x70000000).</summary>
        public SlavioMiscSysCtrlBusAdapter(SlavioMisc misc, uint baseAddress)
            : base(baseAddress, windowSize: 4)
        {
            _misc = misc;
            Name = "SLAVIO SYSCTRL";
        }

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset) => _misc.ReadSysCtrl();

        /// <inheritdoc/>
        /// <remarks>
        /// Leaves the reset-status bit set, where a real read clears it.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset) => _misc.ReadSysCtrl(peek: true);

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value) => _misc.WriteSysCtrl(value);
    }
}
