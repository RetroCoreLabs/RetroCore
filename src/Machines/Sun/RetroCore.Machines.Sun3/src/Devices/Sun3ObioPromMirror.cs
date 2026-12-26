//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// Sun-3 OBIO PROM alias at PA <c>0x100000</c>. Read-only mirror of the
    /// PROM image accessible through the OBIO bus, mirrored every
    /// <c>promSize</c> bytes inside the window.
    /// </summary>
    /// <remarks>
    /// <para>Verbatim port of <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>
    /// lines 2630-2641 (TME sun3-mmu.c line 612-619: "the virtual page frame
    /// is actually used to form the physical address"):</para>
    /// <code>
    /// if ((pa AND NOT(_promSize - 1)) == 0x100000 AND _rom != null)
    /// {
    ///     uint promOffset = _lastTranslatedVA AND ((_promSize - 1) AND NOT(uint)(0x2000 - 1)); // page-aligned VA
    ///     promOffset OR= _lastTranslatedVA AND 0x1FFF;                                         // + VA page offset
    ///     return _rom.ReadFast(promOffset AND (_promSize - 1));
    /// }
    /// </code>
    /// <para>The mirror indexes the PROM by the <strong>pre-translation VA</strong>,
    /// not the PA. This is load-bearing for the PROM's <c>mmu_init_segments</c>
    /// table walk at 0x0FEF5824 (LED 0x0D): the PROM installs PMEG 0xF7 page 0xE
    /// with PTE pgframe=0x80 (mapping VA 0x0FEFC000-0x0FEFDFFF to OBIO PA
    /// 0x100000-0x101FFF) then walks the table at VA 0x0FEFD350 expecting to
    /// read PROM byte 0xD350. PA-indexed mirror would return PROM byte 0x1350
    /// (random function code), causing FUNC_5874 to misread garbage as a
    /// translation table and bus-error inside its own page.</para>
    ///
    /// <para>Writes are silently discarded -- the alias is a read-only
    /// silicon mirror, matching the legacy <c>WriteObioRegister</c> which
    /// has no write handler for this range (writes fall through to the
    /// "unmapped OBIO -- bus float" 0xFF default).</para>
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // No [ChipRegisterMap] on purpose. This is a window onto the PROM image,
    // not a set of registers, and the byte at a given offset depends on the
    // MMU's last translated virtual address (see ReadByte), so the same
    // offset reads different PROM bytes at different times. A raw
    // `chip.read "Sun-3 OBIO PROM Mirror" <offset>` is side-effect free.
    [Chip(0,
        Name = "Sun-3 OBIO PROM Mirror",
        Description = "Sun-3 read-only PROM alias at OBIO 0x100000, indexed by the last translated virtual address",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 OBIO PROM alias")]
    public sealed class Sun3ObioPromMirror : ChipBase, IMemoryDevice
    {
        /// <summary>Base PA of the OBIO PROM alias window.</summary>
        public const uint MirrorBase = 0x0010_0000u;

        private readonly byte[] _promData;
        private readonly Sun3MMU _mmu;
        private readonly uint _promMask;
        private readonly uint _mirrorEnd;
        private ushort _memoryType;

        /// <summary>
        /// Construct the mirror over the PROM image. The window covers
        /// <c>MirrorBase..MirrorBase+promSize-1</c>; the chip indexes the
        /// PROM by the MMU's last-translated VA, mirroring legacy/TME behaviour.
        /// </summary>
        /// <param name="promData">PROM image bytes -- shared (not copied) with the rest of the machine so updates to the PROM array are reflected immediately.</param>
        /// <param name="promSize">PROM window size in bytes (must be a power of two).</param>
        /// <param name="mmu">Sun-3 MMU whose <see cref="Sun3MMU.LastTranslatedVA"/> is consulted on every read to compute the PROM offset.</param>
        public Sun3ObioPromMirror(byte[] promData, uint promSize, Sun3MMU mmu)
        {
            _promData = promData;
            _mmu = mmu;
            _promMask = promSize - 1;
            _mirrorEnd = MirrorBase + promSize - 1;
            Name = "Sun-3 OBIO PROM Mirror";
        }

        /// <summary>Hardware reset -- the mirror is purely combinational, nothing to reset.</summary>
        public override void Reset()
        {
            // No-op.
        }

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => MirrorBase;

        /// <inheritdoc/>
        public uint EndAddress => _mirrorEnd;

        /// <inheritdoc/>
        public uint Size => _promMask + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address)
            => address >= MirrorBase && address <= _mirrorEnd;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // Verbatim port of MachineSun3Memory.cs:2635-2640 -- index PROM by
            // the MMU's last-translated VA, not the PA. See <remarks>.
            //
            // Two-pass formula: combine the page-aligned bits of LastTranslatedVA
            // (the high-order VA bits that select which PROM page the access
            // landed on) with the per-byte page-offset bits of the bus PA. This
            // matters when SystemBus.ReadPhysical{16,32} translates ONCE (setting
            // LastTranslatedVA to the access start) and then dispatches multiple
            // ReadByte calls at consecutive PAs through the chip. Without the
            // PA-derived byte offset, all 2 / 4 bytes of a word / long read
            // would return prom[startVA & promMask] instead of consecutive
            // PROM bytes. Caught while debugging the mmu_obio_mapping_table
            // walk at 0x0FEF5824 -- see src/docs/sun3-prom-boot-reference.md
            // §7 (boot-blocker history, 2026-05-18 EEPROM probe entry).
            uint vaPageBase = _mmu.LastTranslatedVA & ~(uint)0x1FFFu;
            uint pageOffset = (address - MirrorBase) & 0x1FFFu;
            uint promOffset = (vaPageBase | pageOffset) & _promMask;
            return promOffset < (uint)_promData.Length ? _promData[promOffset] : (byte)0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Read-only silicon mirror -- writes silently dropped (matches
            // legacy "unmapped OBIO -- bus float" semantics; the legacy
            // WriteObioRegister has no handler for the mirror range).
        }
    }
}
