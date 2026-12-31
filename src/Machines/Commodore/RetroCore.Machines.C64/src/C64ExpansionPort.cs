//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base.Expansion;
using RetroCore.SystemBus;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Raised when a device was plugged into the expansion port or pulled out.
    /// </summary>
    internal delegate void C64ExpansionDeviceChanged();

    /// <summary>
    /// The expansion port as a RAM expansion or another device sees it: it can read and write the
    /// machine's memory by itself (DMA), pull IRQ, and is told of each write to $FF00.
    /// </summary>
    /// <remarks>
    /// A device cannot reach $0000 and $0001: the port of the 6510 is there, inside the processor. A
    /// read returns $FF and a write is dropped. What the RAM of a real machine holds at those two
    /// addresses is not modelled for DMA.
    /// </remarks>
    internal sealed class C64ExpansionPort : ICommodoreExpansionPort
    {
        private const ushort FirstRamAddress = 0x0002;

        private readonly SystemBus.SystemBus _bus;
        private readonly C64IoBlock _ioBlock;
        private readonly InterruptPin _irq;
        // The number of the port on the bus: whatever is plugged in there reads and writes under it.
        private readonly int _onBus;

        // True while a banked DMA write is on its way through the bus, so the listener for processor
        // writes to $FF00 does not take it for one.
        private bool _dmaBusWrite;

        internal C64ExpansionPort(SystemBus.SystemBus bus, C64IoBlock ioBlock, InterruptPin irq)
        {
            _bus = bus;
            _onBus = bus.AddChipOnBus("Expansion");
            _ioBlock = ioBlock;
            _irq = irq;
            FF00Watch = new MemoryWriteWatch(CommodoreExpansionIo.FF00Address, OnFF00Written);
        }

        /// <summary>Raised when a device was plugged in or pulled out.</summary>
        internal event C64ExpansionDeviceChanged? DeviceChanged;

        /// <summary>Gets the device in the port, or <see langword="null"/>.</summary>
        internal ICommodoreExpansionDevice? Device => _ioBlock.Expansion.Device;

        /// <summary>
        /// Gets the listener for writes to $FF00. It is on the bus only while a device is in the port,
        /// because it costs one extra call for each memory access (see <see cref="C64MemoryMap.ApplyIntercept"/>).
        /// </summary>
        internal MemoryWriteWatch FF00Watch { get; }

        /// <summary>Plugs a device in, or pulls the present one out.</summary>
        /// <param name="device">The device, or <see langword="null"/> for an empty port.</param>
        internal void Attach(ICommodoreExpansionDevice? device)
        {
            _ioBlock.Expansion.Attach(device, this);
            DeviceChanged?.Invoke();
        }

        /// <summary>Passes the RESET line on to the device, if there is one.</summary>
        internal void ResetDevice() => _ioBlock.Expansion.ResetDevice();

        /// <inheritdoc/>
        /// <remarks>
        /// RAM as the VIC sees it: the 64 KB of RAM under the ROMs, and for <c>$D000-$DFFF</c> the RAM
        /// under the I/O chips.
        /// </remarks>
        public byte ReadDmaRam(ushort address)
        {
            if (address < FirstRamAddress)
            {
                return 0xFF;
            }
            byte value = address >= 0xD000 && address <= 0xDFFF
                ? _ioBlock.UnderRam[address & 0x0FFF]
                : _bus.ReadVideoMemory(address);
            if (_bus.IsWatched) _bus.TellOfChipAccess(address, value, isWrite: false, _onBus, "ram");
            return value;
        }

        /// <inheritdoc/>
        public void WriteDmaRam(ushort address, byte value)
        {
            if (address < FirstRamAddress)
            {
                return;
            }
            if (address >= 0xD000 && address <= 0xDFFF)
            {
                _ioBlock.UnderRam[address & 0x0FFF] = value;
            }
            else
            {
                _bus.WriteVideoMemory(address, value);
            }
            if (_bus.IsWatched) _bus.TellOfChipAccess(address, value, isWrite: true, _onBus, "ram");
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The processor's own view of memory: I/O chips, character ROM, BASIC and KERNAL ROM as the 6510
        /// port and the cartridge lines have them banked.
        /// </remarks>
        public byte ReadDmaBanked(ushort address)
        {
            return address < FirstRamAddress ? (byte)0xFF : _bus.ReadMemoryForChip(address, _onBus);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A processor-style write: an I/O chip's register where the I/O chips are banked in, otherwise
        /// RAM, also under a ROM.
        /// </remarks>
        public void WriteDmaBanked(ushort address, byte value)
        {
            if (address < FirstRamAddress)
            {
                return;
            }
            _dmaBusWrite = true;
            try
            {
                _bus.WriteMemoryForChip(address, value, _onBus);
            }
            finally
            {
                _dmaBusWrite = false;
            }
        }

        /// <inheritdoc/>
        public void SetIrq(bool asserted) => _irq.Set(asserted);

        // A write to $FF00 on the bus. The device is told of writes by the processor only.
        private void OnFF00Written(byte value)
        {
            if (!_dmaBusWrite)
            {
                _ioBlock.Expansion.NotifyFF00Written(value);
            }
        }
    }
}
