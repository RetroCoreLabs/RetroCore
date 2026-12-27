//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
#if SINTRAN_EMULATION
using RetroCore.CPU.ND500.Sintran;
#endif


/* 
 * ND-500 CPU Emulation
 *
 *
 *
 * ND-500 Assembler in SINTRAN
 * =========================
 * Info: https://www.ndwiki.org/wiki/ND-500_Assembler
 * Reference manual: http://sintran.com/sintran/library/libsw/ND-60113-02-EN.pdf
 * 
 * Found on disk: ND-10311A 
 *	(FLOPPY-USER)ASSEMBLER-500:BPUN   39327 bytes
 * 
 * Load reentrean in SINTRAN:
 *	DUMP-REE ASSEMBLER-500              0            1 assembler-500:bpun
 * 
 * 
*/
namespace RetroCore.CPU.ND500
{

    [ChipConfig(
    Frequency = 40_000_000,
    Description = "ND-500",
    Manufacturer = "Norsk Data",
    PartNumber = "ND-500")]

    [CpuDescription(
    endian: "BigEndian",
    addressBits: 32,
    numericPresentation: "Hex",
    callStackConvention: "StackBased",
    stackRegister: "S")]

    // INd500ProcessCpu (run-thread lifecycle + ParkOnIdle) lets the octobus attach path
    // accept a non-CpuND500 CPU object (the CpuND5000Adapter) - see
    // TRACKB-SHARED-ND500-CPU-INTERFACE-DESIGN-2026-07-21.md. CpuND500 already has every
    // member, so this is a pure interface addition with no body changes.
    public partial class CpuND500 : CpuBase, IND500Cpu, INd500ProcessCpu
    {

        /// <summary>
        /// WHICH ND-500 GENERATION THIS CPU IS. ND500 (the ND500 3022 machine) or ND5000.
        /// </summary>
        /// <remarks>
        /// The CPU needs this because on a real machine several monitor calls are handled by the
        /// MICROCODE before the ND-100 ever sees them, and this CPU plays the microcode's role.
        /// The screening set (CALL_END) covers the inline user-buffer copy for {504B,511B,512B},
        /// a dirty-cache dump for 270B/271B/333B/335B/500B, local start/stop/swapper assists for
        /// 501B/502B/600B, a wait variant for 117B/120B/144B/201B, and one NDIX case that answers
        /// WITHOUT stopping. Those differ between the generations, so an assist implemented
        /// unconditionally would be right on one machine and wrong on the other - the 5MPM
        /// reference warns in as many words that "An emulator that treats 512B and 513B alike
        /// will be wrong on the ND-5000 side", and Nd500Generation's own remarks list further
        /// MICFU divergences (34B, 46B, and the dropped 05/27B).
        ///
        /// SET, NEVER INFERRED FROM THE BUS. The servicer's remarks record the measurement: the
        /// semantics follow the LOADED CONTROL STORE, not the interface, because the live machine
        /// runs a 5800-revision store behind an ND500 3022. The two AttachRealCpu sites copy the
        /// servicer's value in, so the servicer stays the single authority and this cannot drift
        /// away from it.
        /// </remarks>
        public Servicer.Nd500Generation Generation { get; set; } = Servicer.Nd500Generation.ND500;


        public Registers regs;
        public Instructionset instructionset;

        /// <summary>
        /// IND500Cpu interface implementation - returns base CpuRegisters field
        /// </summary>
        RegistersBase IND500Cpu.CpuRegisters => base.CpuRegisters;

        /// <summary>
        /// Read CPU register by enum
        /// </summary>
        uint IND500Cpu.ReadRegister(IND500Cpu.ND500Register register)
        {
            if (regs == null)
                return 0;

            switch (register)
            {
                case IND500Cpu.ND500Register.PC:
                case IND500Cpu.ND500Register.P:
                    return regs.PC;
                case IND500Cpu.ND500Register.ST1:
                    return regs.ST?.ST1 ?? 0;
                case IND500Cpu.ND500Register.ST2:
                    return regs.ST?.ST2 ?? 0;
                case IND500Cpu.ND500Register.I1: return regs.I1;
                case IND500Cpu.ND500Register.I2: return regs.I2;
                case IND500Cpu.ND500Register.I3: return regs.I3;
                case IND500Cpu.ND500Register.I4: return regs.I4;
                case IND500Cpu.ND500Register.A1: return regs.A1;
                case IND500Cpu.ND500Register.A2: return regs.A2;
                case IND500Cpu.ND500Register.A3: return regs.A3;
                case IND500Cpu.ND500Register.A4: return regs.A4;
                case IND500Cpu.ND500Register.E1: return regs.E1;
                case IND500Cpu.ND500Register.E2: return regs.E2;
                case IND500Cpu.ND500Register.E3: return regs.E3;
                case IND500Cpu.ND500Register.E4: return regs.E4;
                case IND500Cpu.ND500Register.L: return regs.L;
                case IND500Cpu.ND500Register.B: return regs.B;
                case IND500Cpu.ND500Register.R: return regs.R;
                case IND500Cpu.ND500Register.TOS: return regs.TOS;
                case IND500Cpu.ND500Register.LL: return regs.LL;
                case IND500Cpu.ND500Register.HL: return regs.HL;
                case IND500Cpu.ND500Register.THA: return regs.THA;
                case IND500Cpu.ND500Register.CED: return regs.CED;
                case IND500Cpu.ND500Register.CAD: return regs.CAD;
                case IND500Cpu.ND500Register.PS: return regs.PS;
                case IND500Cpu.ND500Register.DITBASE: return regs.DITBASE;
                case IND500Cpu.ND500Register.PSTP: return PSTP;
                case IND500Cpu.ND500Register.OTE1: return regs.OTE1;
                case IND500Cpu.ND500Register.OTE2: return regs.OTE2;
                case IND500Cpu.ND500Register.CTE1: return regs.CTE1;
                case IND500Cpu.ND500Register.CTE2: return regs.CTE2;
                case IND500Cpu.ND500Register.MTE1: return regs.MTE1;
                case IND500Cpu.ND500Register.MTE2: return regs.MTE2;
                case IND500Cpu.ND500Register.TEMM1: return regs.TEMM1;
                case IND500Cpu.ND500Register.TEMM2: return regs.TEMM2;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Write CPU register by enum
        /// </summary>
        void IND500Cpu.WriteRegister(IND500Cpu.ND500Register register, uint value)
        {
            if (regs == null)
                return;

            switch (register)
            {
                case IND500Cpu.ND500Register.PC:
                case IND500Cpu.ND500Register.P:
                    regs.PC = value;
                    break;
                case IND500Cpu.ND500Register.ST1:
                    if (regs.ST != null)
                        regs.ST.ST1 = value;
                    break;
                case IND500Cpu.ND500Register.ST2:
                    if (regs.ST != null)
                        regs.ST.ST2 = value;
                    break;
                case IND500Cpu.ND500Register.I1: regs.I1 = value; break;
                case IND500Cpu.ND500Register.I2: regs.I2 = value; break;
                case IND500Cpu.ND500Register.I3: regs.I3 = value; break;
                case IND500Cpu.ND500Register.I4: regs.I4 = value; break;
                case IND500Cpu.ND500Register.A1: regs.A1 = value; break;
                case IND500Cpu.ND500Register.A2: regs.A2 = value; break;
                case IND500Cpu.ND500Register.A3: regs.A3 = value; break;
                case IND500Cpu.ND500Register.A4: regs.A4 = value; break;
                case IND500Cpu.ND500Register.E1: regs.E1 = value; break;
                case IND500Cpu.ND500Register.E2: regs.E2 = value; break;
                case IND500Cpu.ND500Register.E3: regs.E3 = value; break;
                case IND500Cpu.ND500Register.E4: regs.E4 = value; break;
                case IND500Cpu.ND500Register.L: regs.L = value; break;
                case IND500Cpu.ND500Register.B: regs.B = value; break;
                case IND500Cpu.ND500Register.R: regs.R = value; break;
                case IND500Cpu.ND500Register.TOS: regs.TOS = value; break;
                case IND500Cpu.ND500Register.LL: regs.LL = value; break;
                case IND500Cpu.ND500Register.HL: regs.HL = value; break;
                case IND500Cpu.ND500Register.THA: regs.THA = value; break;
                case IND500Cpu.ND500Register.CED: regs.CED = value; break;
                case IND500Cpu.ND500Register.CAD: regs.CAD = value; break;
                case IND500Cpu.ND500Register.PS: regs.PS = value; break;
                case IND500Cpu.ND500Register.DITBASE: regs.DITBASE = value; break;
                case IND500Cpu.ND500Register.PSTP: PSTP = value; break;
                case IND500Cpu.ND500Register.OTE1: regs.OTE1 = value; break;
                case IND500Cpu.ND500Register.OTE2: regs.OTE2 = value; break;
                case IND500Cpu.ND500Register.CTE1: regs.CTE1 = value; break;
                case IND500Cpu.ND500Register.CTE2: regs.CTE2 = value; break;
                case IND500Cpu.ND500Register.MTE1: regs.MTE1 = value; break;
                case IND500Cpu.ND500Register.MTE2: regs.MTE2 = value; break;
                case IND500Cpu.ND500Register.TEMM1: regs.TEMM1 = value; break;
                case IND500Cpu.ND500Register.TEMM2: regs.TEMM2 = value; break;
            }
        }

        /// <summary>
        /// Event raised when ND-500 writes to its TAG register.
        /// NDBusND500IF subscribes to this to trigger Level 12 interrupt on ND-100.
        /// </summary>
        public event Action<ushort> TagWritten;

        /// <summary>
        /// Write to the TAG register (ND-500 → ND-100 communication).
        /// This triggers the TagWritten event which NDBusND500IF handles.
        /// Used by ND-500 microcode to request monitor calls, signal page faults, etc.
        /// </summary>
        /// <param name="tagValue">TAG value: bits 0-4 = code, bits 8-11 = process number</param>
        public void WriteTag(ushort tagValue)
        {
            // Raise event for NDBusND500IF to handle
            TagWritten?.Invoke(tagValue);
        }

        /// <summary>
        /// WEXT device 0: hand one word to the ACCP input buffer (D,SPEC,AIB). On the
        /// octobus generation that buffer is what TagWritten carries - see
        /// OctobusND5000Station.AttachCpu - so the word goes out the same way the
        /// station's own answer-interrupt frame does.
        /// </summary>
        /// <param name="value">The register; the ACCP input buffer takes the low 16 bits.</param>
        /// <returns>false when there is no ACCP to take the word: nothing is attached, or
        /// this is the ND-500 generation, where TagWritten is the TAG register of the
        /// 3022/5015 interface and not an ACCP. The instruction then sets K. That an
        /// ND-500 answers WEXT this way is INFERRED from the manual calling WEXT an
        /// '87 extension with device 0 = "OCTO-bus / ACCP"; it is not measured.</returns>
        public bool WriteExternalDeviceAccp(uint value)
        {
            var handler = TagWritten;
            if (handler == null || Generation != Servicer.Nd500Generation.ND5000)
            {
                return false;
            }

            handler((ushort)value);
            return true;
        }

        // ═══════════════════════════════════════════════════════
        // MPM (MULTIPORT MEMORY) PORT B ACCESS
        // ═══════════════════════════════════════════════════════
        //
        // The MPM (Multiport Memory) is shared RAM accessible by both ND-100 and ND-500.
        // It has two ports:
        //   - Port A: ND-100 access at physical addresses starting at 0x00420000
        //   - Port B: ND-500 access when bit 31 is set in DATA memory address
        //
        // When ND-500 accesses DATA memory with bit 31 set (0x80000000+):
        //   - Bit 31 indicates MPM access (not regular memory)
        //   - The offset is the address with bit 31 cleared (address & 0x7FFFFFFF)
        //   - This offset maps directly to MPM byte offset 0 to mpmSize-1
        //
        // This allows both CPUs to share data without ND-100 needing 32-bit addressing.
        // The NDBusND500IF configures MPM via SetMpmMemory() during CPU attachment.
        //
        // Reference: ND-500/ND-100 Interface (PCB 3022) documentation
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// MPM (Multiport Memory) RAM object for Port B access.
        /// Same physical memory as NDBusND500IF.DeviceRAM (Port A).
        /// </summary>
        private RetroCore.SystemBus.Memory.RAM _mpmMemory;

        /// <summary>
        /// Size of MPM in bytes (default 8MB).
        /// </summary>
        private uint _mpmSize;

        /// <summary>
        /// Physical start address of MPM in ND-100 address space.
        /// Used to calculate actual RAM offset for Port B accesses.
        /// </summary>
        /// <summary>
        /// Non-zero while this thread is inside an ND-500 Port B access to the shared MPM.
        ///
        /// WHY: Port B reads and writes reach the SAME TracingRam the ND-100 uses, so the
        /// access trace cannot tell the two sides apart on its own. It stamps the ND-100 PC on
        /// every entry, and for an ND-500-originated access that PC is simply whatever the
        /// ND-100 was executing at the time - the parked wait loop, usually. A reader who takes
        /// that PC at face value gets a confident answer about an instruction that did nothing.
        /// This flag lets the stamper record NO pc for those, so a missing pc means "not from
        /// the ND-100" instead of quietly meaning the wrong thing.
        ///
        /// DO NOT SIMPLIFY THIS TO A BOOL. The word helpers call the byte helpers, so the
        /// accesses NEST. A bool would be cleared on the inner return while the outer access
        /// was still in progress, the rest of that access would be stamped with the ND-100 PC
        /// again, and the exact trap this exists to close would be re-armed - silently, and
        /// only for multi-byte accesses, which is the worst possible way to get it back.
        /// [ThreadStatic] so a second emulation thread cannot clear another thread's flag; each
        /// thread tracks only its own nesting.
        /// </summary>
        [System.ThreadStatic]
        public static int Nd500PortBDepth;

        private uint _mpmStartAddress;

        // ND-500/5000 CPU-side view of shared-memory activity. Unlike the raw RAM-level
        // ring (NDBusND500IF.MpmTrace), this one is recorded HERE where the CPU's split
        // I/D space and PC are known: each entry carries width, PC, and Instruction-vs-Data
        // space. Addresses are normalised to the ND-100 physical MPM address (0x420000+off)
        // so entries line up with the raw ring. Disabled by default (zero cost).
        private readonly RetroCore.Buses.NDBus.Memory.MpmAccessTrace _mpmActivityTrace =
            new RetroCore.Buses.NDBus.Memory.MpmAccessTrace(128, "nd500-cpu");

        /// <summary>
        /// Ring buffer of this ND-500/5000 CPU's shared-memory (MPM) accesses, tagged
        /// with PC and Instruction/Data space. Enable it (optionally windowed, optionally
        /// resized via SetCapacity) before a run to see exactly what the CPU touches in
        /// shared memory. Separate from the raw RAM-level trace on NDBusND500IF.MpmTrace.
        /// </summary>
        public RetroCore.Buses.NDBus.Memory.MpmAccessTrace MpmActivityTrace => _mpmActivityTrace;

        // Record one ND-500 MPM access, normalising the offset to the ND-100 physical
        // MPM address so it matches the raw ring. Cheap no-op when the trace is disabled.
        private void TraceMpm500(bool write, uint mpmOffset, uint value, byte width, byte space)
        {
            RetroCore.Buses.NDBus.Memory.MpmAccessTrace t = _mpmActivityTrace;
            if (t.Enabled)
                t.Record(write, _mpmStartAddress + mpmOffset, value, width, regs.PC, space);
        }

        /// <summary>
        /// Configure the MPM (Multiport Memory) for Port B access from ND-500.
        /// Called by NDBusND500IF.AttachCpu() when connecting the ND-500 to the interface.
        ///
        /// The MPM is dual-ported shared memory:
        /// - Port A: ND-100 accesses at physical addresses 0x00420000-0x0043FFFF
        /// - Port B: ND-500 accesses when bit 31 is set in DATA memory addresses
        ///
        /// After this call, any ND-500 DATA memory access with bit 31 set (0x80000000+)
        /// will be routed to the MPM at offset = address &amp; 0x7FFFFFFF.
        /// </summary>
        /// <param name="mpmMemory">The MPM RAM object (same as NDBusND500IF.DeviceRAM)</param>
        /// <param name="mpmSize">Size of MPM in bytes (default 8MB)</param>
        public void SetMpmMemory(RetroCore.SystemBus.Memory.RAM mpmMemory, uint mpmSize)
        {
            _mpmMemory = mpmMemory;
            _mpmSize = mpmSize;
            _mpmStartAddress = mpmMemory?.StartAddress ?? 0;
            Logger.Log($"[ND-500] MPM Port B configured: Start=0x{_mpmStartAddress:X8}, Size={mpmSize / 1024}KB", Logger.LogLevel.CPU);
        }

        // ── SHARED-MEMORY DIAGNOSTICS (2026-08-23) ───────────────────────────
        // The ND-500's memory IS the multiport memory on these systems - ND-500
        // physical address 0 is the MPM window start (live MEM-CONF capture
        // 2026-07-16), and RouteToMpm sends any plain physical address below the
        // window size to the MPM. All of that is dead unless SetMpmMemory was
        // actually called: with _mpmMemory null every physical access falls
        // through to the CPU's own SystemBus, which on a test harness is a
        // PRIVATE array the ND-100 never wrote. The swapper's deliberate
        // MMU-off read then returns the unmapped fill instead of shared data.
        // These read-only properties exist so a harness can PRINT whether the
        // memory is shared rather than assume it.

        /// <summary>True when a shared MPM has been attached via <see cref="SetMpmMemory"/>.</summary>
        public bool MpmAttached => _mpmMemory != null;

        /// <summary>
        /// The shared memory object this CPU is on, or null. Used as an identity only: CPUs
        /// that return the same object share their processes.
        /// </summary>
        public object SharedMemoryIdentity => _mpmMemory;

        /// <summary>Size in bytes of the attached MPM window, 0 when none is attached.</summary>
        public uint MpmAttachedSize => _mpmMemory != null ? _mpmSize : 0u;

        /// <summary>ND-100-side start address of the attached MPM RAM, 0 when none is attached.</summary>
        public uint MpmAttachedStartAddress => _mpmMemory != null ? _mpmStartAddress : 0u;

        /// <summary>
        /// Read a 32-bit word straight off the PHYSICAL path, MMU untouched - the same
        /// routing the swapper's dmof reads use. Diagnostic only: it lets a harness show
        /// what a given physical address really holds (shared bytes, or the fill of a
        /// private array) instead of inferring it from a failure downstream.
        /// </summary>
        public uint ReadPhysicalWord32ForDiagnostics(uint physicalAddress)
        {
            return ReadPhysical32(physicalAddress);
        }

        /// <summary>
        /// Read a single byte from MPM via Port B (ND-500 side).
        ///
        /// The caller should first check if the address has bit 31 set using IsMpmAddress().
        /// The offset parameter should be the address with bit 31 cleared (address &amp; 0x7FFFFFFF).
        /// </summary>
        /// <param name="offset">Byte offset into MPM (0 to mpmSize-1)</param>
        /// <returns>Byte value at offset, or 0xFF if MPM not configured or offset out of range</returns>
        public byte ReadMpmByte(uint offset)
        {
            if (_mpmMemory == null || offset >= _mpmSize)
            {
#if DEBUG_MPM_ACCESS
				Logger.Log($"[MPM-PortB] ReadByte FAIL: offset=0x{offset:X8}, mpm={(_mpmMemory != null ? "configured" : "null")}, size=0x{_mpmSize:X8}", Logger.LogLevel.Warning);
#endif
                return 0xFF;
            }
            Nd500PortBDepth++;
            byte value;
            try { value = _mpmMemory.Read(_mpmStartAddress + offset); }
            finally { Nd500PortBDepth--; }
#if DEBUG_MPM_ACCESS
			Logger.Log($"[MPM-PortB] ReadByte: offset=0x{offset:X8} -> 0x{value:X2}", Logger.LogLevel.Device);
#endif
            return value;
        }

        /// <summary>
        /// Write a single byte to MPM via Port B (ND-500 side).
        ///
        /// The caller should first check if the address has bit 31 set using IsMpmAddress().
        /// The offset parameter should be the address with bit 31 cleared (address &amp; 0x7FFFFFFF).
        /// </summary>
        /// <param name="offset">Byte offset into MPM (0 to mpmSize-1)</param>
        /// <param name="value">Byte value to write</param>
        public void WriteMpmByte(uint offset, byte value)
        {
            if (_mpmMemory == null || offset >= _mpmSize)
            {
#if DEBUG_MPM_ACCESS
				Logger.Log($"[MPM-PortB] WriteByte FAIL: offset=0x{offset:X8}, value=0x{value:X2}, mpm={(_mpmMemory != null ? "configured" : "null")}, size=0x{_mpmSize:X8}", Logger.LogLevel.Warning);
#endif
                return;
            }
#if DEBUG_MPM_ACCESS
			Logger.Log($"[MPM-PortB] WriteByte: offset=0x{offset:X8} <- 0x{value:X2}", Logger.LogLevel.Device);
#endif
            Nd500PortBDepth++;
            try { _mpmMemory.Write(_mpmStartAddress + offset, value); }
            finally { Nd500PortBDepth--; }
        }

        /// <summary>
        /// Read a 32-bit word from MPM via Port B (ND-500 side, big-endian byte order).
        ///
        /// ND-500 is big-endian: the most significant byte is at the lowest address.
        /// For example, reading 0x12345678 from offset 0:
        ///   - Offset 0: 0x12 (MSB)
        ///   - Offset 1: 0x34
        ///   - Offset 2: 0x56
        ///   - Offset 3: 0x78 (LSB)
        ///
        /// This is the same byte order that ND-100 writes via Port A, enabling
        /// direct data sharing without byte-swapping.
        /// </summary>
        /// <param name="offset">Byte offset into MPM (0 to mpmSize-4), must be 4-byte aligned for proper access</param>
        /// <returns>32-bit value in big-endian byte order, or 0xFFFFFFFF if MPM not configured or offset out of range</returns>
        public uint ReadMpmWord32(uint offset)
        {
            if (_mpmMemory == null || offset + 3 >= _mpmSize)
            {
#if DEBUG_MPM_ACCESS
				Logger.Log($"[MPM-PortB] ReadWord32 FAIL: offset=0x{offset:X8}, mpm={(_mpmMemory != null ? "configured" : "null")}, size=0x{_mpmSize:X8}", Logger.LogLevel.Warning);
#endif
                return 0xFFFFFFFF;
            }
            byte b0 = _mpmMemory.Read(_mpmStartAddress + offset);
            byte b1 = _mpmMemory.Read(_mpmStartAddress + offset + 1);
            byte b2 = _mpmMemory.Read(_mpmStartAddress + offset + 2);
            byte b3 = _mpmMemory.Read(_mpmStartAddress + offset + 3);
            uint value = (uint)((b0 << 24) | (b1 << 16) | (b2 << 8) | b3);
#if DEBUG_MPM_ACCESS
			Logger.Log($"[MPM-PortB] ReadWord32: offset=0x{offset:X8} -> 0x{value:X8} (bytes: {b0:X2} {b1:X2} {b2:X2} {b3:X2})", Logger.LogLevel.Device);
#endif
            return value;
        }

        /// <summary>
        /// Write a 32-bit word to MPM via Port B (ND-500 side, big-endian byte order).
        ///
        /// ND-500 is big-endian: the most significant byte is stored at the lowest address.
        /// For example, writing 0x12345678 to offset 0:
        ///   - Offset 0: 0x12 (MSB)
        ///   - Offset 1: 0x34
        ///   - Offset 2: 0x56
        ///   - Offset 3: 0x78 (LSB)
        ///
        /// Data written by ND-500 via Port B can be read by ND-100 via Port A
        /// without byte-swapping (ND-100 is also big-endian for 16-bit words).
        /// </summary>
        /// <param name="offset">Byte offset into MPM (0 to mpmSize-4), must be 4-byte aligned for proper access</param>
        /// <param name="value">32-bit value to write</param>
        public void WriteMpmWord32(uint offset, uint value)
        {
            if (_mpmMemory == null || offset + 3 >= _mpmSize)
            {
#if DEBUG_MPM_ACCESS
				Logger.Log($"[MPM-PortB] WriteWord32 FAIL: offset=0x{offset:X8}, value=0x{value:X8}, mpm={(_mpmMemory != null ? "configured" : "null")}, size=0x{_mpmSize:X8}", Logger.LogLevel.Warning);
#endif
                return;
            }
#if DEBUG_MPM_ACCESS
			byte b0 = (byte)((value >> 24) & 0xFF);
			byte b1 = (byte)((value >> 16) & 0xFF);
			byte b2 = (byte)((value >> 8) & 0xFF);
			byte b3 = (byte)(value & 0xFF);
			Logger.Log($"[MPM-PortB] WriteWord32: offset=0x{offset:X8} <- 0x{value:X8} (bytes: {b0:X2} {b1:X2} {b2:X2} {b3:X2})", Logger.LogLevel.Device);
#endif
            // MARKED so the MPM trace names the ND-500 CPU as the writer. This path is NOT the
            // Port B accessor family, so it does not raise Nd500PortBDepth, and before this
            // marker its writes showed as `unattributed` while the row's nd100was= column made
            // them look like ND-100 code. MEASURED 2026-09-23 by taking a managed stack trace at
            // the write: SINTRAN descriptor byte 0o24 is written from here, by CLEBI.
            // The ND-500 P at this store, so a trace row can name WHICH instruction wrote the
            // cell. Captured HERE rather than every instruction: MPM stores are rare compared
            // with execution, so this costs nothing on the hot path.
            //
            // WHY IT IS NEEDED [2026-09-23]: the stack trace that found this path named CLEBI,
            // and CLEBI can only CLEAR bits (value & ~(1<<n)). The watched byte goes
            // 0x00 -> 0x04 -> 0x05, which SETS bits - so not every write here is CLEBI, and a
            // single sampled stack must not be generalised to all of them.
            // _currentInstructionAddress, NOT regs.P. regs.P is advanced BEFORE the instruction
            // runs, so during execution it holds the NEXT instruction's address - the same trap
            // the trapping-P/restart-P comment in CpuND500.Execute.cs warns about.
            // MEASURED 2026-09-24: this reported the bit-9 PUTBI at 0x08000CE5, and disassembling
            // the trail showed 0x08000CE5 is the FOLLOWING `getbf` - the PUTBI is at 0x08000CE0.
            // The mnemonic was right (it comes from fetchedInstruction), so only the address lied,
            // which is the hardest kind of wrong to notice.
            Nd500StoreP = _currentInstructionAddress;
            // The four integer registers at the store. The bit written by a PUTBI comes from one
            // of these, and the INDEX that selected the table entry is in another - so capturing
            // all four turns "bit 9 := 0" into "index N gave 0", which is the table mapping
            // itself, observed rather than probed. Reading the table by address would need a
            // translation that matches how the guest reads it, and a mismatched probe has given
            // wrong answers here before.
            Nd500StoreI1 = regs.I1; Nd500StoreI2 = regs.I2;
            Nd500StoreI3 = regs.I3; Nd500StoreI4 = regs.I4;
            // ...and WHICH instruction it is. Captured here rather than disassembled afterwards:
            // the decoded instruction is already in hand at the store, so this is exact - no
            // re-decode, no alignment question, no chance of reading a different moment's code.
            Nd500StoreMnemonic = regs.fetchedInstruction?.Mnemonic;
            Nd500CpuStoreDepth++;
            try
            {
                _mpmMemory.Write(_mpmStartAddress + offset, (byte)((value >> 24) & 0xFF));
                _mpmMemory.Write(_mpmStartAddress + offset + 1, (byte)((value >> 16) & 0xFF));
                _mpmMemory.Write(_mpmStartAddress + offset + 2, (byte)((value >> 8) & 0xFF));
                _mpmMemory.Write(_mpmStartAddress + offset + 3, (byte)(value & 0xFF));
            }
            finally { Nd500CpuStoreDepth--; }
        }

        /// <summary>
        /// Non-zero while the ND-500 CPU is storing into the MPM window through its own memory
        /// path (NOT the Port B accessors, which use <see cref="Nd500PortBDepth"/>).
        /// [ThreadStatic] for the same reason as <see cref="Nd500PortBDepth"/>: with several
        /// ND-5000 CPUs each on its own thread, a shared count is incremented and decremented
        /// by all of them at once and does not come back to zero.
        /// </summary>
        [System.ThreadStatic]
        public static int Nd500CpuStoreDepth;

        /// <summary>
        /// The ND-500 P at the most recent MPM store through <c>WriteMpmWord32</c>. Meaningful
        /// only on a row whose writer is the ND-500 CPU; 0 otherwise.
        /// </summary>
        public static uint Nd500StoreP;

        /// <summary>Mnemonic of the ND-500 instruction performing the most recent MPM store.</summary>
        public static string Nd500StoreMnemonic;

        /// <summary>
        /// Bit number and bit value of the most recent BIT instruction (PUTBI / CLEBI).
        /// Meaningful only on a row whose mnemonic is one of those - they are NOT cleared
        /// between instructions, so reading them on any other row reports a stale bit.
        /// </summary>
        public static byte Nd500StoreBitNo;

        /// <summary>See <see cref="Nd500StoreBitNo"/>.</summary>
        public static byte Nd500StoreBitValue;

        /// <summary>Integer register PUTBI took the bit value from. Same staleness caveat.</summary>
        public static byte Nd500StoreBitReg;

        /// <summary>I1-I4 at the most recent ND-500 MPM store.</summary>
        public static uint Nd500StoreI1, Nd500StoreI2, Nd500StoreI3, Nd500StoreI4;

        // ═══════════════════════════════════════════════════════
        // INTERNAL CPU STATE FOR CALL/ENT HANDOFF
        // ═══════════════════════════════════════════════════════
        // These are CPU-internal registers not visible to programs
        // Used to pass argument information from CALL/CALLG to ENTS/ENTF/etc.

        /// <summary>
        /// Number of arguments from last CALL/CALLG instruction
        /// Transferred to B.N by entry point instructions
        /// </summary>
        internal uint PendingCallArgCount { get; set; }

        /// <summary>
        /// Argument addresses from last CALL/CALLG instruction (max 256)
        /// Transferred to B.20+ by entry point instructions
        /// </summary>
        internal uint[] PendingCallArgAddresses { get; set; } = new uint[256];

        /// <summary>
        /// Return address from last CALL/CALLG instruction
        /// Transferred to B.RETA and L by entry point instructions.
        /// Non-zero means the CALL/ENT interlock is LIVE: a CALL has run and its entry-point
        /// instruction has not consumed it yet. Setting it to zero also drops
        /// <see cref="PendingCallAnchor"/>, so the two can never disagree about whether a call
        /// is in progress - nine ENT* handlers clear the interlock and none of them should have
        /// to remember a second field.
        /// </summary>
        internal uint PendingCallReturnAddress
        {
            get => _pendingCallReturnAddress;
            set
            {
                _pendingCallReturnAddress = value;
                if (value == 0) PendingCallAnchor = 0;
            }
        }

        private uint _pendingCallReturnAddress;

        /// <summary>
        /// The address of the CALL/CALLG instruction that opened the live interlock - our
        /// stand-in for the microcode's AM#36 anchor.
        /// </summary>
        /// <remarks>
        /// WHY A RESTART NEEDS THIS. The ND-500 requires an ENT* to follow a CALL, and the
        /// microcode carries "a call is in progress" in AM#37 (zero means in a call, set at
        /// 002346B). AM#36 holds the anchor to go back to. NEITHER is in the context save/load
        /// tables at 010362B-010457B, so neither survives a process switch - and yet a page
        /// fault between the CALL and its ENT* is completely ordinary on a demand-paged machine.
        ///
        /// The hardware solves it by baking the anchor into the trap record instead of trying to
        /// keep AM#36 alive: the fault collector at 011211B/011212B falls into 011075B/011076B,
        /// which compute DP := (AM#37 == 0) ? AM#36 : P, and 011243B writes that P out. So a
        /// fault taken inside a call is reported against the CALL, SINTRAN restarts the process
        /// there, the CALL replays, and the interlock is rebuilt before the ENT* runs again.
        ///
        /// MEASURED, which is why this exists (CONVERT-DOM-A03, 2026-08-26): CALL at 0x080016BC
        /// -> ENTM at 0x08009D21 (opcode 0xDF, immediately after it, exactly as the architecture
        /// wants). The ENTM page-faulted on its OWN operand at 0x0800C9A8, the swapper ran on
        /// this same CPU object and its own CALL/ENT traffic cleared the shared interlock, the
        /// domain resumed at the ENTM, and the ENTM raised "ENTM must follow CALL" - the machine
        /// printing "INSTRUCTION SEQUENCE ERROR at program address 1 116456B".
        ///
        /// We re-execute WHOLE instructions rather than resuming mid-instruction, so the anchor
        /// is the CALL's own start address rather than AM#36's mid-instruction argument-list
        /// point. Replaying a CALL is safe: it recomputes argument addresses, reloads L and
        /// jumps. It does not build the frame - that is the ENT*'s job.
        /// </remarks>
        internal uint PendingCallAnchor { get; set; }

        // ═══════════════════════════════════════════════════════
        // PROCESS SWITCH CONTROL (SOLO/TUTTI)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Process switch timeout counter for SOLO/TUTTI sequences
        /// Counts microcycles while PSD flag is set
        /// Maximum 256 microcycles for unprivileged mode before DT trap
        /// No limit in privileged mode
        /// Reference: f:\instructions.md Chapter 16.1-16.2
        /// </summary>
        internal int ProcessSwitchTimeoutCounter { get; set; }

#if SINTRAN_EMULATION
        // ═══════════════════════════════════════════════════════
        // SINTRAN EMULATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// SINTRAN monitor call emulation layer.
        /// Intercepts calls to segment 31 (37 octal) and executes
        /// SINTRAN monitor functions in emulation.
        /// </summary>
        public SintranEmulation SintranEmulation { get; private set; }
#endif

        public CpuND500(RegistersBase regs, ISystemBus systemBus) : base(systemBus)
        {
            // The base class here takes only the bus; the old one also took the registers.
            CpuRegisters = new Registers();
            this.regs = (Registers)CpuRegisters;  // FIX: Use 'this.' to assign to field, not parameter!
            systemBus.SetEndian(Endian.BigEndian); // ND-500 uses Big Endian
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Hex; // Set default numeric to Hexadecimal

            // ND-500 ADDRESSING ARCHITECTURE:
            //   - Virtual addresses: 32 bits (per-domain address space, used by PC and all instructions)
            //   - Physical addresses: 24 bits (actual RAM addresses, 16MB maximum physical memory)
            //   - MMU translates: 32-bit virtual → 24-bit physical via segment/page tables
            //   - MemoryAddressBits = 32 controls PC display width and address masking
            this.DataMemoryWidth = DataMemoryWidth.Bit8;  // Data bus is 8-bit (byte-addressed)
            this.MemoryAddressBits = 32; // 32-bit virtual addressing (PC width and display format)
            // In this repository the bus mask and the CPU's own mask are two values, and neither is
            // worked out from the line above. Both get the same 32 bits the old base class gave them.
            Bus.SetAddressBusMask(32);
            AddressMask = 0xFFFFFFFF;

            this.regs = (Registers)base.CpuRegisters;  // FIX: Use 'this.' to assign to field, not parameter!

            // Arm the frame probe if ND500_FRAMEPROBE names any addresses. Parsed once here so
            // the execute path only ever does a null check. No variable = no cost.
            ConfigureFrameProbeFromEnvironment();

            // Initialize instructionset with context (SystemBus pattern)
            instructionset = new Instructionset(this, this.regs, Bus);

            // Initialize disassembler with context
            disassembler = new DisAssembler(this);

            // Set trace header for file output
            InitializeTraceHeader();

            // Initialize breakpoint manager (CPU infrastructure)
            // (The old base class made its own break point manager here. In this repository break points
            // are with the debugger that is attached to the CPU, so there is nothing to make.)

            // Initialize MMU (PST, PCB table)
            InitializeMMU();

            // Initialize physical memory and domain tracking
            InitializePhysicalMemory();
            InitializeDomainTracking();

#if SINTRAN_EMULATION
            // Initialize SINTRAN emulation layer
            SintranEmulation = new SintranEmulation(this);
            SintranEmulation.Initialize();  // Opens scratch file 64 if enabled
            Logger.Log("[ND-500] SINTRAN emulation layer initialized", Logger.LogLevel.CPU);
#endif

            Logger.Log("[ND-500] CPU initialized with SystemBus successfully", Logger.LogLevel.CPU);
        }

        /// <summary>
        /// Apply MMU configuration to this CPU instance
        /// Should be called after construction, before running any code
        /// Reference: ND500_MMU_DOMAIN_MASTER_REFERENCE.md Section 8
        /// </summary>
        public void ApplyMMUConfiguration(MMUConfiguration config)
        {
            if (config == null)
            {
                Logger.Log("No MMU configuration provided, using defaults", Logger.LogLevel.CPU);
                return;
            }

            config.ApplyToCpu(this);
        }

        /// <summary>
        /// Get current Registers instance (property for external access)
        /// </summary>
        public Registers Registers => regs;

        public Dictionary<uint, string> Disassemble(uint address, uint endAddress)
        {
            return disassembler.Disassemble(address, endAddress);
        }

        public List<string> DumpOpCodes()
        {
            return instructionset.DumpOpCodes();
        }
        public override void RaiseInterrupt(IrqType type)
        {

        }


        protected uint ExecuteOneClockCycleImpl(bool IsStepping)
        {
#if ND500_STEP_TRACE
            // Per-step file trace, opt-in at compile time only (R1b): the
            // unconditional AppendAllText to ONE fixed temp file was a
            // cross-instance file-contention hazard with multiple CPU threads
            // (survey finding 8a) and a per-step I/O cost even single-threaded.
            if (IsStepping)
            {
                System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retrocore_emu_debug.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} [ND500-EXEC] ExecuteOneClockCycleImpl called, IsStepping={IsStepping}, PC=0x{regs.PC:X8}\n");
            }
#endif

            // Call the CPU tick with trap handling
            TickCpu();

            // Clock all IO devices
            // (The old base class raised its per-cycle event here, which the ND-500 machine used to
            // clock its devices. In this repository the machine's device scheduler does that with the
            // ticks ExecuteOne returns, so nothing is raised here.)

#if ND500_STEP_TRACE
            if (IsStepping)
            {
                System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "retrocore_emu_debug.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} [ND500-EXEC] ExecuteOneClockCycleImpl done, PC now=0x{regs.PC:X8}\n");
            }
#endif

            return regs.PC;
        }

        private string GetDebuggerDisplay()
        {
            return ToString();
        }
    }
}
