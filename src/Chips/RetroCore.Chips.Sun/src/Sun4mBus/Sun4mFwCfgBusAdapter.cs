//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The keys, their numbers and default values come from QEMU:
//   https://gitlab.com/qemu-project/qemu/-/blob/master/hw/sparc/sun4m.c
//   Copyright (c) 2003-2005 Fabrice Bellard, MIT licence
//   https://gitlab.com/qemu-project/qemu/-/blob/master/hw/nvram/fw_cfg.c
//   Copyright (c) 2008 Gleb Natapov, MIT licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Sun4mBus
{
    /// <summary>
    /// <see cref="IMemoryDevice"/> adapter that exposes the <see cref="Sun4mFwCfg"/>
    /// virtual device on the bus at byte offsets 0x510 (selector, halfword,
    /// write-only) and 0x512 (data, byte, read-only).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The fw_cfg device sits at <b>physical address 0xD00000510</b> (36 bits).
    /// The high nibble 0xD encodes the bus-region selector — the
    /// <see cref="Srmmu"/> page-walk extracts it from PTE bits 35:32 and
    /// returns it via the <c>space</c> output of <see cref="Abstractions.Cpu.IAddressTranslator.Translate"/>.
    /// This adapter must therefore be installed via
    /// <c>MemoryBuilder.Space(0xD, "FW_CFG").Device(...)</c> so accesses
    /// at <c>(space=0xD, addr=0x510..0x513)</c> route here.
    /// </para>
    /// <para>
    /// Access pattern (OpenBIOS-sparc32):
    /// </para>
    /// <list type="bullet">
    ///   <item><description><b>entry.S</b> — uses explicit ASI 0x2D via <c>stha [%g5] CFG_ASI</c> / <c>lduba [%g5] CFG_ASI</c>. Handled by <c>Sun4mMachine</c>'s <c>AsiWrite</c> / <c>AsiRead</c> dispatcher, not this adapter.</description></item>
    ///   <item><description><b>arch_init</b> (C code) — uses MMU-mapped accesses through pointers returned by <c>ofmem_map_io(0xD00000510, 2)</c>. SRMMU walks PTE → PA 0xD0000_0510 → routes here.</description></item>
    /// </list>
    /// <para>
    /// Byte order: SPARC is big-endian, so a halfword store <c>*fw_cfg_cmd = 0x0001</c>
    /// hits this adapter as <c>WriteByte(0x510, 0x00) ; WriteByte(0x511, 0x01)</c>.
    /// We assemble the selector as (b0 left-shift 8) OR b1, matching what
    /// the fw_cfg interface defines for big-endian targets.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "fw_cfg",
        Description = "Firmware-configuration virtual device — selector (halfword, write-only) at 0x510, data (byte stream, read-only) at 0x512. OpenBIOS-sparc32 reads RAM size, machine ID, CPU count, kernel address, command line, and boot device from here.",
        Manufacturer = "virtual device",
        PartNumber = "fw_cfg",
        Year = 2008)]
    [ChipRegisterMap(typeof(Sun4mFwCfgRegister), ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Sun4mFwCfgBusAdapter : ChipBase, IMemoryDevice
    {
        private const uint SelectorAddrHi = 0x510;
        private const uint SelectorAddrLo = 0x511;
        private const uint DataAddr = 0x512;
        private const uint EndAddr = 0x513;

        private readonly Sun4mFwCfg _fwCfg;
        private readonly uint _baseAddress;

        // 2-byte big-endian selector reassembly buffer.
        private byte _selectorHigh;

        /// <summary>Construct an adapter wrapping <paramref name="fwCfg"/>. Default <paramref name="baseAddress"/> = 0 (the device occupies 0x510..0x513 in its space).</summary>
        public Sun4mFwCfgBusAdapter(Sun4mFwCfg fwCfg, uint baseAddress = 0)
        {
            _fwCfg = fwCfg;
            _baseAddress = baseAddress;
        }

        /// <inheritdoc/>
        public uint Size => EndAddr - SelectorAddrHi + 1;

        /// <inheritdoc/>
        public uint StartAddress => _baseAddress + SelectorAddrHi;

        /// <inheritdoc/>
        public uint EndAddress => _baseAddress + Sun4mFwCfgBusAdapter.EndAddr;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;

        /// <summary>Memory-type tag — unused.</summary>
        public ushort MemoryType { get; set; }

        /// <summary>Reset selector reassembly buffer (the chip itself has its own Reset).</summary>
        public override void Reset()
        {
            _selectorHigh = 0;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint off = address - _baseAddress;
            if (off == DataAddr) return _fwCfg.ReadDataByte();
            return 0; // selector port is write-only; reads return 0
        }

        /// <summary>
        /// Reads a byte for a debugger; the data port keeps its place in the field.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public override byte PeekByte(uint address) => address - _baseAddress == DataAddr ? _fwCfg.PeekDataByte() : (byte)0;

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint off = address - _baseAddress;
            if (off == SelectorAddrHi)
            {
                // First byte of the halfword (big-endian high byte). Buffer
                // until the low byte arrives.
                _selectorHigh = value;
            }
            else if (off == SelectorAddrLo)
            {
                // Second byte of the halfword. Assemble big-endian and
                // commit the selector. If a byte-only write hits 0x511
                // without a paired 0x510 first, we still respect it as a
                // low-byte selector change (selector high stays 0).
                ushort sel = (ushort)((_selectorHigh << 8) | value);
                _fwCfg.WriteSelector(sel);
                _selectorHigh = 0;
            }
            // Writes to 0x512 / 0x513 are ignored (data port is read-only).
        }
    }
}
