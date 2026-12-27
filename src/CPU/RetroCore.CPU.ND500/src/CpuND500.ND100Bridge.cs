//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-100/ND-500 Bridge - Shared Memory Interface
    /// Implements _private offset for ND-100 address space mapping
    /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 1639-1658
    /// </summary>
    public partial class CpuND500
    {
        #region ND-100 Bridge Constants

        /// <summary>
        /// _private offset - Base offset for ND-100 address space in shared RAM
        /// This offset allows ND-100 word addressing (16-bit) to coexist with
        /// ND-500 byte addressing (32-bit) in the same physical RAM array.
        ///
        /// The ND-100 sees memory as 16-bit words starting at address 0.
        /// The ND-500 sees the same memory as bytes with an offset.
        ///
        /// Example:
        ///   ND-100 address 0x0000 → Physical byte address _private + 0
        ///   ND-100 address 0x0001 → Physical byte address _private + 2
        ///   ND-100 address 0x1000 → Physical byte address _private + 0x2000
        ///
        /// Typical value: 0x40000 (256KB offset)
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 1639-1658
        ///
        /// UNRESOLVED (open question C4, NDInsight OPEN-QUESTIONS-REGISTER-2026-07-20.md):
        /// this 0x40000 default is an unproven legacy convention. On the live 3022/swapper
        /// (D4) path the bridge forces _private = 0 via SetND100PrivateOffset(0), so a
        /// physical ND-100 word W maps straight to byte 2W (e.g. word 0x210718 -> byte
        /// 0x420E30, the 5MPM message buffer, which matched the live trace). Whether the
        /// swapper's message buffer is PRIVATE (offset != 0) or SHARED ND-100 memory is
        /// still open and needs a carve of SINTRAN's SWMSG allocation in MSINIT. Do NOT
        /// change this default without that answer - other (non-3022) consumers may rely
        /// on 0x40000, and the 3022 path already overrides it explicitly.
        /// </summary>
        private uint _private = 0x40000;  // Default: 256KB offset (3022 path overrides to 0; see C4 above)

        /// <summary>
        /// Bytes of host RAM per UNIT of an ND-100-side address operand.
        ///
        /// RESOLVED 2026-07-29 (measured, see below). The ND-100-side operand of RIOM - and of
        /// every other ND-500-to-ND-100 pointer - is produced by SINTRAN's CNVWADR, and what
        /// CNVWADR produces is TRANSPORT-SPECIFIC:
        ///
        ///  - ND500 3022: a 24-bit ND-100 physical WORD address. 2 bytes per unit.
        ///  - ND-5000 / octobus: a BYTE offset inside the 5MPM window. 1 byte per unit.
        ///    This is the same convention the B30 copy microcode uses for RESIRD/RESIWR
        ///    (Nd500MicrocodeServicer.ResolvePhysicalCopyAddress) and the same one X5BEX and
        ///    the mailbox LINK words use (IServicerHost.ResolveMailboxLink).
        ///
        /// MEASUREMENT that settled it (octobus FullFlow harness, 5MBBANK read live = 33, i.e.
        /// SINTRAN's bank value is CORRECT and CNVWADR is doing an intentional conversion):
        /// the swapper's HSWPI arrived as 0x00008E30 and the two candidate readings dumped as
        ///     as WINDOW byte 0x428E30: FFFF FFFF 0427 0001 0000 0000 0005 0005 003B 0840 ...
        ///     as WORD  addr 0x011C60: 0000 0000 0000 0000 0000 0000 0000 0000 0000 0000 ...
        /// The window reading holds the real message (0x427 = 2047B, 0x840 = ADRZERO page
        /// 2112); the word reading is empty. This is why the swapper's RIOM read zeros and it
        /// reported SWPFATAL 0o201 - it scanned a record that had never been filled.
        ///
        /// NOT hardcoded per configuration: Nd500CpuProcessBridge DERIVES this (and _private)
        /// from the servicer's own resolver, so the two engines cannot drift apart.
        /// </summary>
        private uint _nd100BytesPerUnit = 2;   // Default: the ND500 word-address convention

        /// <summary>
        /// Bytes to SUBTRACT after scaling, to turn an ABSOLUTE ND-100 byte address into an
        /// ND-500 PHYSICAL byte address.
        ///
        /// WHY THIS EXISTS (measured 2026-08-23, and it settles the [OPEN 2026-07-20] note in
        /// Riom.cs). The scale alone is not enough, because the two transports hand out
        /// operands in DIFFERENT address spaces:
        ///
        ///   - ND500 3022 : an ABSOLUTE ND-100 physical WORD address. Scaling by 2 yields an
        ///     absolute ND-100 BYTE address (0x00210718 -> 0x00420E30). The CPU's own physical
        ///     path routes through RouteToMpm, where ND-500 address 0 IS the window start, so
        ///     the window base must come off: 0x00420E30 - 0x00420000 = 0x00000E30.
        ///   - octobus/5MPM : already a BYTE offset INSIDE the window, so nothing comes off.
        ///
        /// Leaving this at 0 for the ND500 case put the swapper's single RIOM 4 MB into the
        /// window, in memory that is backed but was never written. Measured, that run reported:
        ///     RIOM count=1 source=0x00210718 -> mappedByte=0x00420E30 dest=0x080240BC halfwords=70
        /// and the gate dump printed both candidate readings side by side:
        ///     SWPINFO-as-byte-offset @phys 0x00210718: 00000000 00000000 ...   (empty)
        ///     SWPINFO-as-word-addr   @phys 0x00000E30: FFFFFFFF 00030001 ...   (the real message)
        /// The transfer therefore delivered zeros, and the chain from there was mechanical:
        /// [0x08024144]=0 -> the outgoing argument -> [0x0802620C]=0 -> R=0 -> `dmof; h1 := r.2`
        /// reads ND-500 PHYSICAL address 2 -> the MPM fill -> "Fatal error from Swapper".
        ///
        /// The same subtraction convention is already documented for NDIX in
        /// MON_600_NDIX.cs: "the ND-500 physical byte address of a packet is (word &lt;&lt; 1) - _private".
        ///
        /// DERIVED, never hardcoded: Nd500CpuProcessBridge computes it from the servicer's own
        /// resolver, so the copy engine and the CPU cannot drift apart.
        /// </summary>
        private int _nd100WindowBase;   // Default 0: subtract nothing (the octobus convention)

        /// <summary>
        /// Shared segment number for ND-100/ND-500 communication
        /// Typically segment 6 (DC_SHSEG) or segment 10 (SHAREINDEX)
        /// Reference: CpuND500.MMU.cs lines 85, 110
        /// </summary>
        private const int ND100_SHARED_SEGMENT = 6;

        #endregion

        #region ND-100 Address Mapping

        /// <summary>
        /// Map ND-100 word address to ND-500 byte address
        /// ND-100 uses 16-bit word addressing, ND-500 uses 32-bit byte addressing
        /// </summary>
        /// <param name="nd100Address">ND-100 word address (16-bit)</param>
        /// <returns>ND-500 physical byte address</returns>
        public uint MapND100ToPhysical(ushort nd100Address)
        {
            return MapND100ToPhysical((uint)nd100Address);
        }

        /// <summary>
        /// Map a full-width ND-100 PHYSICAL word address to an ND-500 byte address.
        /// </summary>
        /// <remarks>
        /// The 16-bit overload cannot express a real DMA source. The ND-100 has a 24-bit address bus,
        /// and SINTRAN hands the ND-500 swapper physical word addresses such as 0x210718
        /// (= byte 0x420E30, the 5MPM message buffer) - well beyond 0xFFFF.
        /// </remarks>
        /// <param name="nd100Address">ND-100 physical word address (up to 24 bits).</param>
        /// <returns>ND-500 physical byte address.</returns>
        public uint MapND100ToPhysical(uint nd100Address)
        {
            // ND-100 operand → host byte address. The scale is the transport's convention:
            // 2 on the ND500 3022 (the operand is a WORD address), 1 on the octobus/5MPM
            // window (the operand is already a BYTE offset). See _nd100BytesPerUnit.
            // Scale into ND-100 bytes, then bring the result into the ND-500's own physical
            // space by removing the window base (0 on the octobus, where the operand is
            // already window-relative). 64-bit arithmetic so the subtraction cannot wrap
            // silently on a source that legitimately sits below the window.
            uint byteAddress = (uint)((long)_private + ((long)nd100Address * _nd100BytesPerUnit) - _nd100WindowBase);

            Logger.Dbg($"ND-100 address map: 0x{nd100Address:X4} → 0x{byteAddress:X8}", Logger.LogLevel.Machine);

            return byteAddress;
        }

        /// <summary>
        /// Map ND-500 physical byte address back to ND-100 word address
        /// Used for reverse mapping when ND-500 needs to communicate addresses to ND-100
        /// </summary>
        /// <param name="nd500Address">ND-500 physical byte address</param>
        /// <returns>ND-100 word address, or 0xFFFF if not in ND-100 space</returns>
        public ushort MapPhysicalToND100(uint nd500Address)
        {
            // Check if address is in ND-100 shared region
            if (nd500Address < _private)
            {
                Logger.Dbg($"Address 0x{nd500Address:X8} is below _private offset, not in ND-100 space", Logger.LogLevel.Machine);
                return 0xFFFF;  // Invalid ND-100 address
            }

            // Remove _private offset and convert back to operand units (inverse of
            // MapND100ToPhysical - must use the SAME scale or the round trip is lossy).
            // Add the window base back before unscaling - the exact inverse of
            // MapND100ToPhysical, or the round trip is lossy.
            long byteOffset = (long)nd500Address + _nd100WindowBase - _private;
            ushort nd100Address = (ushort)(byteOffset / _nd100BytesPerUnit);

            Logger.Dbg($"ND-500 address map: 0x{nd500Address:X8} → ND-100: 0x{nd100Address:X4}", Logger.LogLevel.Machine);

            return nd100Address;
        }

        /// <summary>
        /// Read word from ND-100 address space
        /// Handles endianness conversion between ND-100 (big-endian words) and memory
        /// </summary>
        /// <param name="nd100Address">ND-100 word address</param>
        /// <returns>16-bit word value</returns>
        public ushort ReadND100Word(ushort nd100Address)
        {
            return ReadND100Word((uint)nd100Address);
        }

        /// <summary>
        /// Read a word from a full-width ND-100 PHYSICAL word address (up to 24 bits).
        /// </summary>
        /// <param name="nd100Address">ND-100 physical word address.</param>
        /// <returns>16-bit word value, big-endian as the ND-100 stores it.</returns>
        public ushort ReadND100Word(uint nd100Address)
        {
            uint physicalAddress = MapND100ToPhysical(nd100Address);

            // MUST go through the ROUTED physical path, not SystemBus directly.
            //
            // RESOLVED 2026-07-29. This method used to call SystemBus.ReadMemory, which bypasses
            // RouteToMpm and therefore never reaches the MPM window at all. On the octobus the
            // ND-500's memory IS the multiport memory (ND-500 address 0 = window start), so the
            // shared message the swapper wants is only visible through that routing - reading
            // SystemBus returned zeros no matter what base offset was configured, which is
            // exactly why the old [OPEN] note observed "the source reads zero either way".
            // ReadPhysical16 already assembles the big-endian halfword the ND-100 stores and
            // falls back to SystemBus when no MPM is attached, so the ND500 path is unchanged.
            return ReadPhysical16(physicalAddress);
        }

        /// <summary>
        /// Write word to ND-100 address space
        /// Handles endianness conversion between ND-100 (big-endian words) and memory
        /// </summary>
        /// <param name="nd100Address">ND-100 word address</param>
        /// <param name="value">16-bit word value to write</param>
        public void WriteND100Word(ushort nd100Address, ushort value)
        {
            WriteND100Word((uint)nd100Address, value);
        }

        /// <summary>
        /// Write a word to a full-width ND-100 PHYSICAL word address (up to 24 bits).
        /// </summary>
        /// <param name="nd100Address">ND-100 physical word address.</param>
        /// <param name="value">16-bit word value to write.</param>
        public void WriteND100Word(uint nd100Address, ushort value)
        {
            uint physicalAddress = MapND100ToPhysical(nd100Address);

            // Routed physical write - the exact inverse of ReadND100Word, and for the same
            // reason (see the note there): a raw SystemBus write would miss the MPM window
            // entirely on the octobus. WritePhysical16 stores the big-endian halfword pair.
            WritePhysical16(physicalAddress, value);
        }

        /// <summary>
        /// Set _private offset (base address for ND-100 shared memory)
        /// Should be called during system initialization after memory map is established
        /// </summary>
        /// <param name="offset">Physical byte address offset for ND-100 space</param>
        public void SetND100PrivateOffset(uint offset)
        {
            _private = offset;
            Logger.Dbg($"ND-100 _private offset set to 0x{_private:X8}", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Set BOTH halves of the ND-100 address mapping at once: the base byte address that
        /// operand 0 refers to, and how many host bytes one operand unit spans.
        /// </summary>
        /// <param name="baseByteAddress">Host byte address that ND-100-side operand 0 denotes.</param>
        /// <param name="bytesPerUnit">2 for the ND500 3022 word-address convention, 1 for the
        /// octobus 5MPM window byte-offset convention. Must be 1 or 2 - any other value means the
        /// caller derived it from something that is not an ND address convention.</param>
        /// <remarks>
        /// Callers must DERIVE these from the transport rather than hardcode them; see
        /// Nd500CpuProcessBridge, which asks the servicer's own resolver.
        /// </remarks>
        /// <param name="windowBase">
        /// Bytes to subtract AFTER scaling, turning an absolute ND-100 byte address into an
        /// ND-500 physical one. 0 (the default, and the octobus case) leaves behaviour exactly
        /// as it was. See <see cref="_nd100WindowBase"/> for why the ND500 3022 needs it.
        /// </param>
        public void SetND100AddressMapping(uint baseByteAddress, uint bytesPerUnit, int windowBase = 0)
        {
            if (bytesPerUnit != 1 && bytesPerUnit != 2)
                throw new ArgumentOutOfRangeException(nameof(bytesPerUnit),
                    $"ND-100 operand scale must be 1 (window byte offset) or 2 (word address), got {bytesPerUnit}");

            _private = baseByteAddress;
            _nd100BytesPerUnit = bytesPerUnit;
            _nd100WindowBase = windowBase;
            _nd100MappingConfigured = true;
            Logger.Dbg($"ND-100 mapping set: base=0x{_private:X8} bytesPerUnit={_nd100BytesPerUnit} windowBase=0x{_nd100WindowBase:X8}", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Whether <see cref="SetND100AddressMapping"/> has ever run on this CPU.
        /// </summary>
        /// <remarks>
        /// This exists because the UNCONFIGURED state is not a distinctive one. The field
        /// initialisers are the ND500 convention (base 0x40000, 2 bytes per unit, window base 0),
        /// so a path that never wires the mapping does not fail - it silently behaves like a
        /// ND500 3022. On an octobus transport that reproduces the original swapper fault
        /// exactly, and on the ND500 transport it still gets the window base wrong. Reading the
        /// three values back therefore CANNOT tell "nobody configured this" from "configured, and
        /// these are the values", which is the one distinction a zero-reading diagnostic needs.
        /// </remarks>
        private bool _nd100MappingConfigured;

        /// <summary>
        /// DIAGNOSTIC: the live ND-100 operand mapping, in the form a reader can check against the
        /// transport rule rather than having to derive it.
        /// </summary>
        /// <remarks>
        /// Expected values, both DERIVED by Nd500CpuProcessBridge from the servicer's own
        /// resolver and never hardcoded:
        ///  - ND500 3022: base=0x00000000 bytesPerUnit=2 windowBase=0x00420000. SINTRAN's
        ///    CNVWADR emits a physical WORD address and the resolver returns an ABSOLUTE ND-100
        ///    byte address, but the CPU reads through RouteToMpm where ND-500 address 0 IS the
        ///    window start - so the window base must come OFF. Left at 0, the swapper's single
        ///    RIOM maps 0x00210718 to 0x00420E30, which is 4 MB into an 8 MB window: backed, never
        ///    written, so it transfers zeros and SINTRAN prints "Fatal error from Swapper".
        ///  - octobus/5MPM: base=0x00000000 bytesPerUnit=1 windowBase=0x00000000. The operand is
        ///    already a window-relative byte offset, so subtracting the base again would overshoot.
        /// "NOT CONFIGURED" is reported as its own answer and is never folded into the values,
        /// because those two readings need opposite fixes.
        /// </remarks>
        public string ND100MappingReport =>
            (_nd100MappingConfigured ? "configured" : "NOT CONFIGURED (still the field defaults)")
            + $" base=0x{_private:X8} bytesPerUnit={_nd100BytesPerUnit} windowBase=0x{_nd100WindowBase:X8}";

        /// <summary>
        /// How far an ND-100-side operand advances per HALFWORD transferred - i.e. per 16 bits.
        /// A halfword is 2 bytes, so this is 1 under the word-address convention and 2 under the
        /// window byte-offset convention. RIOM steps its source with this.
        /// </summary>
        public uint ND100OperandStepPerHalfword => 2 / _nd100BytesPerUnit;

        /// <summary>DIAGNOSTIC: how many RIOM instructions this CPU has executed.</summary>
        public uint RiomCount;

        /// <summary>DIAGNOSTIC: ND-100-side operand of the most recent RIOM, as the program gave it.</summary>
        public uint LastRiomSource;

        /// <summary>DIAGNOSTIC: ND-500 destination (logical byte address) of the most recent RIOM.</summary>
        public uint LastRiomDest;

        /// <summary>DIAGNOSTIC: halfword count of the most recent RIOM.</summary>
        public uint LastRiomHalfwords;

        /// <summary>DIAGNOSTIC: host byte address the most recent RIOM's source mapped to. This is
        /// the number that tells a correct mapping apart from one that reads empty memory.</summary>
        public uint LastRiomMappedByte;

        /// <summary>
        /// Get current _private offset
        /// </summary>
        /// <returns>Physical byte address offset for ND-100 space</returns>
        public uint GetND100PrivateOffset()
        {
            return _private;
        }

        #endregion

        #region ND-100 Bus Interface

        /// <summary>
        /// Handle ND-100 bus access via segment 31 (PC_OMC)
        /// This is called when an indirect segment with PC_OMC flag is accessed
        /// Implements TAG/MAR/DATA protocol for ND-100 communication
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 419-531
        /// </summary>
        /// <param name="operation">Operation type (read/write/control)</param>
        /// <param name="nd100Address">ND-100 address for the operation</param>
        /// <param name="data">Data for write operations</param>
        /// <returns>Data for read operations</returns>
        /// <remarks>
        /// This entry point is the segment-31 (PC_OMC) TAG/MAR/DATA register protocol and takes a
        /// 16-bit ND-100 address on purpose - that is what the segment-31 doorbell path carries.
        /// It is DISTINCT from the RIOM DMA path, which calls the uint (24-bit) overloads of
        /// ReadND100Word/WriteND100Word directly and is not capped at 0xFFFF. If a future
        /// segment-31 use ever needs a >16-bit address, widen this signature to uint then; today
        /// nothing does, so the ushort parameter is left as-is rather than widened speculatively.
        /// </remarks>
        public ushort ND100BusAccess(ND100BusOperation operation, ushort nd100Address, ushort data = 0)
        {
            switch (operation)
            {
                case ND100BusOperation.Read:
                    Logger.Dbg($"ND-100 bus read from 0x{nd100Address:X4}", Logger.LogLevel.Machine);
                    return ReadND100Word(nd100Address);

                case ND100BusOperation.Write:
                    Logger.Dbg($"ND-100 bus write to 0x{nd100Address:X4} = 0x{data:X4}", Logger.LogLevel.Machine);
                    WriteND100Word(nd100Address, data);
                    return 0;

                case ND100BusOperation.Control:
                    Logger.Dbg($"ND-100 bus control operation at 0x{nd100Address:X4}", Logger.LogLevel.Machine);
                    // Handle control operations (DMA, interrupts, etc.)
                    return 0;

                default:
                    Logger.Dbg($"Unknown ND-100 bus operation: {operation}", Logger.LogLevel.Machine);
                    return 0;
            }
        }

        /// <summary>
        /// Check if a virtual address maps to ND-100 shared memory
        /// </summary>
        /// <param name="virtualAddress">ND-500 virtual address</param>
        /// <returns>True if address is in ND-100 shared segment</returns>
        public bool IsND100SharedMemory(uint virtualAddress)
        {
            // Extract segment number (bits 31-27)
            int segment = (int)((virtualAddress >> 27) & 0x1F);

            // Check if this is the ND-100 shared segment
            return segment == ND100_SHARED_SEGMENT;
        }

        #endregion
    }

    /// <summary>
    /// ND-100 bus operation types
    /// Used for ND-100/ND-500 communication via segment 31
    /// </summary>
    public enum ND100BusOperation
    {
        /// <summary>Read operation from ND-100 address space</summary>
        Read = 0,

        /// <summary>Write operation to ND-100 address space</summary>
        Write = 1,

        /// <summary>Control operation (DMA, interrupts, etc.)</summary>
        Control = 2
    }
}
