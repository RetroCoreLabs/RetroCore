//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/mame/apple/maciici.cpp
//   license:BSD-3-Clause, copyright-holders:R. Belmont
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.MacIIci
{
    /// <summary>
    /// Fired the first time any read targets the ROM region.
    /// </summary>
    internal delegate void FirstRomAccessHandler();

    /// <summary>
    /// Read-only ROM device that fires <see cref="OnFirstRead"/> exactly once
    /// the first time any byte is read from the ROM region. The Mac IIci
    /// machine subscribes to this to disable the boot overlay at the same
    /// instant the legacy <c>MacIIciMemory.DisableOverlay</c> would —
    /// inside the hot-path read of any address ≥ 0x40000000, not when the
    /// CPU PC happens to enter ROM space.
    /// </summary>
    /// <remarks>
    /// Catches the corner case the PC-check approximation misses: when an
    /// MC68030 exception fires, the CPU reads the vector table at VBR+vec*4
    /// (typically inside ROM) BEFORE PC is reloaded. Per legacy
    /// <c>MacIIciMemory.ReadMemory</c> the overlay disables on that vector
    /// read; a PC-only check would not see it.
    /// </remarks>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // The ROM at $4000 0000: Guide to the Macintosh Family Hardware, second edition, figure 3-8 (page 142).
    // How the overlay ends is not told for the IIci in that book. For the Macintosh II, which it calls the same "in most
    // respects" (page 141), it says the software ends it "by setting low the Overlay signal from VIA1" (page 135). That the
    // first read of the ROM ends it here rests on the code.
    [Chip(0,
        Name = "ROM (ends the start-up overlay)",
        Description = "The ROM at its own address, $40000000; here the first read from it switches off the overlay that shows the ROM at the bottom of memory after a reset.")]
    internal sealed class RomBootOverlayTrigger : IMemoryDevice
    {
        readonly byte[] _bytes;
        readonly uint _start;
        readonly uint _end;
        readonly string _name;
        ushort _memoryType;
        bool _fired;

        /// <summary>
        /// Fires once on the first <see cref="ReadByte"/> after construction
        /// (or after <see cref="Rearm"/>).
        /// </summary>
        public event FirstRomAccessHandler? OnFirstRead;

        /// <summary>
        /// Construct a ROM trigger device. If <paramref name="mirrorWindowEnd"/>
        /// is supplied (≥ <paramref name="startAddress"/> + bytes.Length), the
        /// device claims the wider window and mirrors the ROM image via modulo
        /// across it — matches the Mac IIci convention where the 512 KB ROM is
        /// mirrored across the full 16 MB region <c>0x40000000-0x4FFFFFFF</c>
        /// (see MAME <c>maciici.cpp</c>).
        /// </summary>
        public RomBootOverlayTrigger(byte[] bytes, uint startAddress, string name = "ROM", uint mirrorWindowEnd = 0u)
        {
            _bytes = bytes;
            _start = startAddress;
            uint literalEnd = startAddress + (uint)bytes.Length - 1u;
            _end = mirrorWindowEnd > literalEnd ? mirrorWindowEnd : literalEnd;
            _name = name;
        }

        /// <summary>Re-arm so <see cref="OnFirstRead"/> fires again on the next read. Used by <c>Reset()</c>.</summary>
        public void Rearm() => _fired = false;

        public string Name => _name;
        public string ChipType => "Rom+OverlayTrigger";
        public bool IsEnabled { get; set; } = true;
        public void Reset() { /* ROM byte array is immutable; nothing to reset */ }

        public uint StartAddress => _start;
        public uint EndAddress => _end;
        public uint Size => (uint)_bytes.Length;
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        public byte ReadByte(uint address)
        {
            if (!_fired)
            {
                _fired = true;
                OnFirstRead?.Invoke();
            }
            return PeekByte(address);
        }

        /// <summary>
        /// Reads a byte for a debugger. A look is not the processor's first read of the ROM, so the
        /// ROM stays at address 0 and the trigger stays armed.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The ROM byte.
        /// </returns>
        public byte PeekByte(uint address)
        {
            uint offset = address - _start;
            // ROM is 512 KB but the 0x40000000-0x4FFFFFFF window is 256 MB —
            // mask off the upper bits to mirror the ROM image across the window.
            offset %= (uint)_bytes.Length;
            return _bytes[offset];
        }

        public void WriteByte(uint address, byte value)
        {
            // ROM is read-only — silently ignore writes (matches legacy).
        }
    }
}
