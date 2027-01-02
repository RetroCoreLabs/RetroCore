//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun3.Mmu
{
    /// <summary>
    /// Register map of the Sun-3 IDPROM for the Cli chip browser -- one row
    /// per byte of the identity block.
    /// </summary>
    /// <remarks>
    /// The chip answers at (address AND 0x1F), so offsets 0 to 31 from the
    /// window start are the 32 IDPROM bytes. Bytes 16 to 31 are reserved and
    /// have no row. The layout is the one on <see cref="Sun3IdpromChip"/>.
    /// </remarks>
    public enum Sun3IdpromRegisterMap
    {
        /// <summary>
        /// Byte 0 -- format.
        /// </summary>
        [System.ComponentModel.Description("Format (always 0x01)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Format = 0,

        /// <summary>
        /// Byte 1 -- machine type.
        /// </summary>
        [System.ComponentModel.Description("Machine type (0x17 = Sun-3/60, 0x12 = Sun-3/50); the PROM reads it for the banner and the boot device")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MachineType = 1,

        /// <summary>
        /// Byte 2 -- Ethernet address byte 0.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 0 (Sun OUI 08)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress0 = 2,

        /// <summary>
        /// Byte 3 -- Ethernet address byte 1.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 1 (Sun OUI 00)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress1 = 3,

        /// <summary>
        /// Byte 4 -- Ethernet address byte 2.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 2 (Sun OUI 20)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress2 = 4,

        /// <summary>
        /// Byte 5 -- Ethernet address byte 3.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 3 (host id)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress3 = 5,

        /// <summary>
        /// Byte 6 -- Ethernet address byte 4.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 4 (host id)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress4 = 6,

        /// <summary>
        /// Byte 7 -- Ethernet address byte 5.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 5 (host id)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress5 = 7,

        /// <summary>
        /// Byte 8 -- date of manufacture, byte 0.
        /// </summary>
        [System.ComponentModel.Description("Date of manufacture, byte 0 (most significant)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Date0 = 8,

        /// <summary>
        /// Byte 9 -- date of manufacture, byte 1.
        /// </summary>
        [System.ComponentModel.Description("Date of manufacture, byte 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Date1 = 9,

        /// <summary>
        /// Byte 10 -- date of manufacture, byte 2.
        /// </summary>
        [System.ComponentModel.Description("Date of manufacture, byte 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Date2 = 10,

        /// <summary>
        /// Byte 11 -- date of manufacture, byte 3.
        /// </summary>
        [System.ComponentModel.Description("Date of manufacture, byte 3 (least significant)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Date3 = 11,

        /// <summary>
        /// Byte 12 -- serial number, byte 0.
        /// </summary>
        [System.ComponentModel.Description("Serial number, byte 0 (most significant of 24 bits)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Serial0 = 12,

        /// <summary>
        /// Byte 13 -- serial number, byte 1.
        /// </summary>
        [System.ComponentModel.Description("Serial number, byte 1")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Serial1 = 13,

        /// <summary>
        /// Byte 14 -- serial number, byte 2.
        /// </summary>
        [System.ComponentModel.Description("Serial number, byte 2 (least significant)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Serial2 = 14,

        /// <summary>
        /// Byte 15 -- checksum.
        /// </summary>
        [System.ComponentModel.Description("Checksum: XOR of bytes 0 to 14")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Checksum = 15,
    }

    /// <summary>
    /// Sun-3 IDPROM chip -- FC=3 control space, register type <c>0x0</c>
    /// (upper nibble of the 32-bit FC=3 address). Returns the 32-byte
    /// IDPROM identity block when read; writes are silently ignored
    /// (read-only on real silicon).
    /// </summary>
    /// <remarks>
    /// <para>Sun-3 Architecture Manual (Revision 2.0), page 11, section 4.7:
    /// the IDPROM is indexed by (address AND 0x1F) -- a flat 32-byte
    /// window that the PROM reads byte by byte ((address right-shifted by 2) AND 0x1F
    /// in some PROM call sites, but the FC=3 dispatch itself is the simpler
    /// byte-mask form below).</para>
    ///
    /// <para>Layout (same page):</para>
    /// <list type="bullet">
    ///   <item><description>Byte 0 -- Format (always 0x01).</description></item>
    ///   <item><description>Byte 1 -- Machine type (per-variant; see <c>Sun3MachineConfig.IdpromMachineType</c>).</description></item>
    ///   <item><description>Bytes 2..7 -- Ethernet MAC address. Sun OUI = 08:00:20; suffix is the per-host hostid.</description></item>
    ///   <item><description>Bytes 8..11 -- Date of manufacture (32-bit, BCD or binary).</description></item>
    ///   <item><description>Bytes 12..14 -- Serial number (24-bit, combined with machine type for HOSTID).</description></item>
    ///   <item><description>Byte 15 -- Checksum (XOR of bytes 0..14).</description></item>
    ///   <item><description>Bytes 16..31 -- Reserved (zero).</description></item>
    /// </list>
    ///
    /// <para>PROM usage of machine type:</para>
    /// <list type="bullet">
    ///   <item><description><c>init_display_system</c> -- reads byte 1; type 0x10/0x11 = HEADLESS, skip display.</description></item>
    ///   <item><description><c>print_banner</c> -- reads byte 1 for model-name suffix.</description></item>
    ///   <item><description><c>set_default_boot_device</c> -- reads byte 1 to select boot device.</description></item>
    /// </list>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 IDPROM",
        Description = "Sun-3 ID PROM (FC=3 type 0x0) -- 32-byte identity block: machine type, Ethernet address, serial, checksum",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 ID PROM")]
    [ChipRegisterMap(typeof(Sun3IdpromRegisterMap))]
    public sealed class Sun3IdpromChip : ChipBase, IMemoryDevice
    {
        private const uint Type0WindowBase = 0x0000_0000u;
        private const uint Type0WindowEnd = 0x0FFF_FFFFu;
        private const int IdpromLength = 32;

        private readonly byte[] _idprom;
        private ushort _memoryType;

        /// <summary>
        /// Construct an IDPROM chip from a pre-baked 32-byte blob.
        /// </summary>
        /// <param name="blob">Exactly 32 bytes of IDPROM data. The chip stores its own private copy.</param>
        public Sun3IdpromChip(byte[] blob)
        {
            if (blob == null) throw new ArgumentNullException(nameof(blob));
            if (blob.Length != IdpromLength) throw new ArgumentException($"IDPROM must be exactly {IdpromLength} bytes; got {blob.Length}.", nameof(blob));
            _idprom = new byte[IdpromLength];
            Buffer.BlockCopy(blob, 0, _idprom, 0, IdpromLength);
            Name = "Sun-3 IDPROM";
        }

        /// <summary>
        /// Build a Sun-3 IDPROM for the supplied <paramref name="machineType"/>
        /// using the canonical Sun layout: format 0x01, Sun OUI 08:00:20, a
        /// stable hostid suffix, and the byte-15 XOR checksum.
        /// </summary>
        /// <param name="machineType">IDPROM byte 1 -- 0x17 for Sun-3/60, 0x12 for Sun-3/50, etc.</param>
        /// <param name="hostIdSuffix">Three-byte host-id suffix used for the MAC tail and serial. Defaults to <c>0x01 0x02 0x03</c> matching the legacy emulator's stable seed.</param>
        /// <returns>A new <see cref="Sun3IdpromChip"/> with a freshly composed 32-byte blob.</returns>
        public static Sun3IdpromChip ForSun3(byte machineType, byte[]? hostIdSuffix = null)
        {
            byte[] suffix = hostIdSuffix ?? new byte[] { 0x01, 0x02, 0x03 };
            if (suffix.Length != 3) throw new ArgumentException("hostIdSuffix must be exactly 3 bytes.", nameof(hostIdSuffix));

            byte[] blob = new byte[IdpromLength];
            blob[0] = 0x01;
            blob[1] = machineType;
            // Sun OUI 08:00:20
            blob[2] = 0x08;
            blob[3] = 0x00;
            blob[4] = 0x20;
            blob[5] = suffix[0];
            blob[6] = suffix[1];
            blob[7] = suffix[2];
            // Bytes 8..14 stay zero (date + serial). Byte 15 = XOR(bytes 0..14)
            // is the checksum: the XOR of all 16 bytes is 0 (Sun-3 Architecture Manual, page 11).
            byte sum = 0;
            for (int i = 0; i < 15; i++) sum ^= blob[i];
            blob[15] = sum;
            return new Sun3IdpromChip(blob);
        }

        /// <inheritdoc/>
        public override void Reset() { /* IDPROM is silicon -- nothing to clear. */ }

        /// <inheritdoc/>
        public uint StartAddress => Type0WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => Type0WindowEnd;

        /// <inheritdoc/>
        public uint Size => Type0WindowEnd - Type0WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0x0;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _idprom[address & 0x1F];

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Read-only (Sun-3 Architecture Manual, page 11): a write is ignored.
        }

        /// <summary>Direct read access to a single IDPROM byte (test/diagnostic helper).</summary>
        public byte this[int index] => _idprom[index];

        /// <summary>Length of the IDPROM image -- always 32 bytes.</summary>
        public int Length => IdpromLength;
    }
}
