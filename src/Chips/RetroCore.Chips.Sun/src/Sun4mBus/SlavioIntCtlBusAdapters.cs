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
    /// Bus-side adapter for the per-CPU SLAVIO interrupt-controller register
    /// block. Canonical Sun-4m address is <c>0x71E00000 + cpuNum * 0x1000</c>.
    /// Single-CPU bring-up installs one of these at <c>0x71E00000</c>.
    /// </summary>
    [Chip(0,
        Name = "SLAVIO IntCtl (per-CPU)",
        Description = "SLAVIO interrupt controller — per-CPU pending / clear / mask registers at 0x71E00000 + cpu*0x1000",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SLAVIO",
        Year = 1992)]
    [ChipRegisterMap(typeof(SlavioProcessorInterruptRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SlavioIntCtlCpuBusAdapter : MmioRegisterAdapter
    {
        private readonly SlavioIntCtl _intCtl;

        /// <summary>Construct an adapter for the per-CPU block at <paramref name="baseAddress"/>.</summary>
        public SlavioIntCtlCpuBusAdapter(SlavioIntCtl intCtl, uint baseAddress)
            : base(baseAddress, windowSize: 0x10u)
        {
            _intCtl = intCtl;
            Name = "SLAVIO INTCTL CPU regs";
        }

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset)
            => _intCtl.ReadCpuRegister(wordOffset);

        /// <inheritdoc/>
        /// <remarks>
        /// Reading the pending register changes nothing, so a peek is the same read.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset)
            => _intCtl.ReadCpuRegister(wordOffset);

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value)
            => _intCtl.WriteCpuRegister(wordOffset, value);
    }

    /// <summary>
    /// Bus-side adapter for the SLAVIO interrupt-controller master register
    /// block. Canonical Sun-4m address: <c>0x71E10000</c>, 20 bytes wide.
    /// </summary>
    [Chip(0,
        Name = "SLAVIO IntCtl (master)",
        Description = "SLAVIO interrupt controller — system-wide pending / clear / mask / target registers at 0x71E10000",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SLAVIO",
        Year = 1992)]
    [ChipRegisterMap(typeof(SlavioSystemInterruptRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class SlavioIntCtlMasterBusAdapter : MmioRegisterAdapter
    {
        private readonly SlavioIntCtl _intCtl;

        /// <summary>Construct an adapter for the master block at <paramref name="baseAddress"/>.</summary>
        public SlavioIntCtlMasterBusAdapter(SlavioIntCtl intCtl, uint baseAddress)
            : base(baseAddress, windowSize: 0x14u)
        {
            _intCtl = intCtl;
            Name = "SLAVIO INTCTL master regs";
        }

        /// <inheritdoc/>
        protected override uint ReadRegister(uint wordOffset)
            => _intCtl.ReadMasterRegister(wordOffset);

        /// <inheritdoc/>
        /// <remarks>
        /// Reading the master registers changes nothing, so a peek is the same read.
        /// </remarks>
        protected override uint PeekRegister(uint wordOffset)
            => _intCtl.ReadMasterRegister(wordOffset);

        /// <inheritdoc/>
        protected override void WriteRegister(uint wordOffset, uint value)
            => _intCtl.WriteMasterRegister(wordOffset, value);
    }
}
