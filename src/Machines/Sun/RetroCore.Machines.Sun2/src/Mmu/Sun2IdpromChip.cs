//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun2.Mmu
{
    /// <summary>
    /// Register map of the Sun-2 ID PROM for the Cli chip browser -- one row
    /// per byte of the identity block.
    /// </summary>
    /// <remarks>
    /// The chip's window starts at FC=3 address 0. Byte N of the ID PROM is
    /// read at FC=3 address (N shifted left by 11) OR 0x08: selector 4 with
    /// A3 set, and the byte index in address bits 11 to 15 (see
    /// <see cref="Sun2IdpromChip"/>). That is BaseOffset 0x08 and Stride
    /// 0x800. Bytes 16 to 31 are reserved (0xFF) and have no row.
    /// </remarks>
    public enum Sun2IdpromRegisterMap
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
        [System.ComponentModel.Description("Machine type (0x01 = Multibus Sun-2/120, 0x02 = VMEbus Sun-2/50); POST compares it at 0xEF01D4")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        MachineType = 1,

        /// <summary>
        /// Byte 2 -- ethernet address byte 0.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 0 (Sun OUI 08)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress0 = 2,

        /// <summary>
        /// Byte 3 -- ethernet address byte 1.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 1 (Sun OUI 00)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress1 = 3,

        /// <summary>
        /// Byte 4 -- ethernet address byte 2.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 2 (Sun OUI 20)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress2 = 4,

        /// <summary>
        /// Byte 5 -- ethernet address byte 3.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 3 (host id)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress3 = 5,

        /// <summary>
        /// Byte 6 -- ethernet address byte 4.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 4 (host id)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress4 = 6,

        /// <summary>
        /// Byte 7 -- ethernet address byte 5.
        /// </summary>
        [System.ComponentModel.Description("Ethernet address byte 5 (host id)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        EthernetAddress5 = 7,

        /// <summary>
        /// Byte 8 -- date of manufacture, byte 0.
        /// </summary>
        [System.ComponentModel.Description("Date of manufacture, byte 0")]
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
        [System.ComponentModel.Description("Date of manufacture, byte 3")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Date3 = 11,

        /// <summary>
        /// Byte 12 -- serial number, byte 0.
        /// </summary>
        [System.ComponentModel.Description("Serial number, byte 0")]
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
        [System.ComponentModel.Description("Serial number, byte 2")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Serial2 = 14,

        /// <summary>
        /// Byte 15 -- checksum.
        /// </summary>
        [System.ComponentModel.Description("Checksum: XOR of bytes 0 to 14 (so the XOR of bytes 0 to 15 is 0)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Checksum = 15,
    }

    /// <summary>
    /// Sun-2 FC=3 ID PROM — a 32-byte identity chip holding the machine type, Ethernet
    /// address, manufacturing date, serial number and a checksum.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this must exist for the machine to boot.</b> Very early in POST the
    /// boot PROM reads the machine-type byte and compares it against the variant it was
    /// built for. Traced on this port: at <c>0xEF01D4</c> it does
    /// <c>LEA $0008,A7 / ADDA.W #$800,A7 / MOVES.B (A7),D3 / EORI.B #1,D3 / BEQ</c> —
    /// an FC=3 read of address <c>$0808</c>, which is IDPROM index 1, expecting
    /// <c>0x01</c> for Multibus. Without this chip the read returns whatever flat memory
    /// holds, the compare fails, and the PROM branches to its LED-blink error loop at
    /// <c>0xEF0C42</c> and never leaves it. That is a machine that looks hung.</para>
    /// <para><b>Addressing</b>, from the legacy emulator (<c>SunDevices.cs:55-69</c>):
    /// selector <c>((address &gt;&gt; 1) &amp; 7) == 4</c> picks the IDPROM; the byte index is
    /// <c>(address &gt;&gt; 11) &amp; 0x1F</c>; and only EVEN byte addresses return data —
    /// legacy calls that the "high byte" and leaves odd addresses undriven.</para>
    /// <para>Contents mirror <c>SunDevices.cs:183-191</c>, with byte 1 patched to the
    /// machine type as <c>SetIdProm</c> does (<c>SunDevices.cs:198-201</c>).</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-2 IDPROM",
        Description = "Sun-2 ID PROM (FC=3 selector 4) -- 32-byte identity block: machine type, Ethernet address, date, serial, checksum",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-2 ID PROM")]
    [ChipRegisterMap(typeof(Sun2IdpromRegisterMap), BaseOffset = 0x08, Stride = 0x800)]
    public sealed class Sun2IdpromChip : ChipBase, IMemoryDevice
    {
        /// <summary>Machine-type byte for a Multibus Sun-2 (the /120).</summary>
        public const byte MachineTypeMultibus = 0x01;

        /// <summary>Machine-type byte for a VMEbus Sun-2 (the /50).</summary>
        public const byte MachineTypeVme = 0x02;

        /// <summary>Selector value that picks the IDPROM inside control space.</summary>
        private const uint Selector = 4;

        /// <summary>Bytes in the ID PROM.</summary>
        private const int Length = 32;

        private readonly byte[] _bytes = new byte[Length];
        private ushort _memoryType;

        /// <summary>Build an ID PROM describing the given machine type.</summary>
        /// <param name="machineType">
        /// <see cref="MachineTypeMultibus"/> or <see cref="MachineTypeVme"/>. This is the byte
        /// the boot PROM checks; getting it wrong stalls POST.
        /// </param>
        public Sun2IdpromChip(byte machineType)
        {
            Name = "Sun-2 IDPROM";

            // Legacy content, SunDevices.cs:183-191. The date and serial are the legacy's own
            // fixed values rather than "today": a machine identity that changes every run would
            // make boot traces irreproducible, which is exactly what this port needs them for.
            _bytes[0] = 0x01;               // format
            _bytes[1] = machineType;        // 1 = Multibus, 2 = VMEbus
            _bytes[2] = 0x08; _bytes[3] = 0x00; _bytes[4] = 0x20;   // Ethernet address, 6 bytes
            _bytes[5] = 0xDE; _bytes[6] = 0xAD; _bytes[7] = 0x01;
            _bytes[8] = 0x1E; _bytes[9] = 0xF7; _bytes[10] = 0x77; _bytes[11] = 0x77;  // date
            _bytes[12] = 0x00; _bytes[13] = 0x00; _bytes[14] = 0x01;                   // serial

            // Checksum: "the longitudinal XOR of the first 16 bytes of the PROM including the
            // checksum yields 0" (Sun-2 ID PROM description, quoted in legacy SunDevices.cs).
            // It used to be the fixed byte 0xF7, which the legacy only ever overwrote: its
            // SetIdProm recomputes it after patching the type and date. Kept fixed, it matched
            // neither machine type, the PROM printed "ID PROM INVALID" at boot, and its disk
            // and tape drivers - which read the machine type from the ID PROM to choose between
            // the Multibus and the VMEbus SCSI board address - fell back to the VMEbus address
            // 0x200000 on a Multibus machine and died with a bus timeout.
            byte checksum = 0;
            for (int i = 0; i < 15; i++) checksum ^= _bytes[i];
            _bytes[15] = checksum;

            for (int i = 16; i < Length; i++) _bytes[i] = 0xFF;                         // reserved
        }

        /// <summary>The machine-type byte the boot PROM compares against.</summary>
        public byte MachineType_Id => _bytes[1];

        /// <summary>Read one ID PROM byte by index. Test accessor.</summary>
        /// <param name="index">0..31.</param>
        /// <returns>The byte.</returns>
        public byte ByteAt(int index) => (uint)index < Length ? _bytes[index] : (byte)0xFF;

        /// <inheritdoc/>
        public override void Reset() { /* identity chip — nothing to reset */ }

        // The IDPROM is selected by bit pattern, not by a contiguous window, so the
        // Start/End/Size trio describes the whole control-space page it can appear in.
        /// <inheritdoc/>
        public uint StartAddress => 0x0000;
        /// <inheritdoc/>
        public uint EndAddress => 0xFFFF;
        /// <inheritdoc/>
        public uint Size => 0x10000;
        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        /// <remarks>
        /// Matches the legacy selector rule: A3 set, selector 4, and an EVEN byte address.
        /// Odd addresses are deliberately NOT claimed so they fall through rather than
        /// returning a byte the hardware never drove.
        /// </remarks>
        public bool IsMappedAddress(uint address)
        {
            if ((address & 0x08) == 0) return false;
            if (((address >> 1) & 0x7) != Selector) return false;
            return (address & 0x01) == 0;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint index = (address >> 11) & 0x1F;
            return _bytes[index];
        }

        /// <inheritdoc/>
        /// <remarks>The ID PROM is read-only on real hardware; writes are swallowed.</remarks>
        public void WriteByte(uint address, byte value) { }
    }
}
