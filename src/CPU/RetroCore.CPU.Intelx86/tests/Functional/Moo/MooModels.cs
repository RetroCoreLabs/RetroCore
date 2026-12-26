//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Generic MOO data model — CPU-agnostic.
//
// MOO ("Machine Opcode Operation") is the chunked binary container that the
// SingleStepTests project uses to publish its 80286 and 80386 (386EX) test
// corpora. The format is documented at https://github.com/dbalsom/moo
// (doc/moo_format_v1.md, version 1.1). These DTOs deliberately carry NO
// dependency on the Intel x86 CPU package — they describe the file format
// only, so the reader can later be lifted verbatim into a shared package and
// reused by other CPU test harnesses (the user's stated intent: "we may be
// using moo on other cpu's").
//

namespace RetroCore.CPU.Intelx86.Tests.Functional.Moo
{
    /// <summary>
    /// CPU identity decoded from the MOO header chunk's 4-character CPU ID
    /// field. Drives which register layout (16-bit <c>REGS</c> vs 32-bit
    /// <c>RG32</c>) a consumer should expect in the per-test states.
    /// </summary>
    public enum MooCpuId
    {
        /// <summary>Unrecognised / unset CPU ID.</summary>
        Unknown,
        /// <summary>Intel 8088 — header ID <c>"8088"</c>.</summary>
        Intel8088,
        /// <summary>Intel 8086 — header ID <c>"8086"</c>.</summary>
        Intel8086,
        /// <summary>NEC V20 — header ID <c>"V20 "</c>.</summary>
        NecV20,
        /// <summary>NEC V30 — header ID <c>"V30 "</c>.</summary>
        NecV30,
        /// <summary>Intel 80186 — header ID <c>"186 "</c>.</summary>
        Intel80186,
        /// <summary>Intel 80286 — header ID <c>"C286"</c>.</summary>
        Intel80286,
        /// <summary>Intel 80386 (386EX-derived) — header ID <c>"386E"</c>.</summary>
        Intel80386,
    }

    /// <summary>
    /// Canonical register indices for the two MOO register layouts. The index
    /// is the bit position within the <c>REGS</c> / <c>RG32</c> presence
    /// bitmask, matching the reference parser's <c>REG_ORDER</c> /
    /// <c>REG_ORDER_386</c> arrays exactly.
    /// </summary>
    /// <remarks>
    /// Order taken verbatim from moo2json.py:
    ///  - 16-bit: ax, bx, cx, dx, cs, ss, ds, es, sp, bp, si, di, ip, flags.
    ///  - 32-bit: cr0, cr3, eax, ebx, ecx, edx, esi, edi, ebp, esp, cs, ds, es, fs, gs, ss, eip, eflags, dr6, dr7.
    /// </remarks>
    public static class MooRegIndex
    {
        // ── 16-bit REGS layout (REG_ORDER) ──────────────────────────────
        /// <summary>16-bit index of AX.</summary>
        public const int Ax = 0;
        /// <summary>16-bit index of BX.</summary>
        public const int Bx = 1;
        /// <summary>16-bit index of CX.</summary>
        public const int Cx = 2;
        /// <summary>16-bit index of DX.</summary>
        public const int Dx = 3;
        /// <summary>16-bit index of CS.</summary>
        public const int Cs = 4;
        /// <summary>16-bit index of SS.</summary>
        public const int Ss = 5;
        /// <summary>16-bit index of DS.</summary>
        public const int Ds = 6;
        /// <summary>16-bit index of ES.</summary>
        public const int Es = 7;
        /// <summary>16-bit index of SP.</summary>
        public const int Sp = 8;
        /// <summary>16-bit index of BP.</summary>
        public const int Bp = 9;
        /// <summary>16-bit index of SI.</summary>
        public const int Si = 10;
        /// <summary>16-bit index of DI.</summary>
        public const int Di = 11;
        /// <summary>16-bit index of IP.</summary>
        public const int Ip = 12;
        /// <summary>16-bit index of FLAGS.</summary>
        public const int Flags = 13;
        /// <summary>Number of registers in the 16-bit layout.</summary>
        public const int Count16 = 14;

        // ── 32-bit RG32 layout (REG_ORDER_386) ──────────────────────────
        /// <summary>32-bit index of CR0.</summary>
        public const int Cr0 = 0;
        /// <summary>32-bit index of CR3.</summary>
        public const int Cr3 = 1;
        /// <summary>32-bit index of EAX.</summary>
        public const int Eax = 2;
        /// <summary>32-bit index of EBX.</summary>
        public const int Ebx = 3;
        /// <summary>32-bit index of ECX.</summary>
        public const int Ecx = 4;
        /// <summary>32-bit index of EDX.</summary>
        public const int Edx = 5;
        /// <summary>32-bit index of ESI.</summary>
        public const int Esi = 6;
        /// <summary>32-bit index of EDI.</summary>
        public const int Edi = 7;
        /// <summary>32-bit index of EBP.</summary>
        public const int Ebp = 8;
        /// <summary>32-bit index of ESP.</summary>
        public const int Esp = 9;
        /// <summary>32-bit index of CS (segment selector — upper 16 bits ignored).</summary>
        public const int Cs32 = 10;
        /// <summary>32-bit index of DS.</summary>
        public const int Ds32 = 11;
        /// <summary>32-bit index of ES.</summary>
        public const int Es32 = 12;
        /// <summary>32-bit index of FS.</summary>
        public const int Fs32 = 13;
        /// <summary>32-bit index of GS.</summary>
        public const int Gs32 = 14;
        /// <summary>32-bit index of SS.</summary>
        public const int Ss32 = 15;
        /// <summary>32-bit index of EIP.</summary>
        public const int Eip = 16;
        /// <summary>32-bit index of EFLAGS.</summary>
        public const int Eflags = 17;
        /// <summary>32-bit index of DR6.</summary>
        public const int Dr6 = 18;
        /// <summary>32-bit index of DR7.</summary>
        public const int Dr7 = 19;
        /// <summary>Number of registers in the 32-bit layout.</summary>
        public const int Count32 = 20;
    }

    /// <summary>
    /// A register snapshot decoded from a <c>REGS</c> / <c>RG32</c> subchunk
    /// plus its companion <c>RMSK</c> / <c>RM32</c> validity mask. The
    /// <see cref="PresentMask"/> records which registers carried a value in
    /// the (sparse) MOO state; the optional mask data records, per register,
    /// which BITS are DEFINED and therefore must be compared.
    /// </summary>
    /// <remarks>
    /// MOO <c>final</c> states are sparse — they list only the registers that
    /// CHANGED. A consumer overlays a final snapshot onto the initial one:
    /// for any register whose present-bit is clear in the final mask, the
    /// expected value is the initial value.
    /// <para>
    /// <b>RMSK / RM32 bit polarity:</b> in a per-register mask value, a SET bit
    /// marks a DEFINED result bit (compare it); a CLEAR bit marks an undefined
    /// bit (ignore it). Verified against the 80286 SHR-by-1 capture, whose
    /// flag mask <c>0xFFEF</c> clears exactly AF — the one flag Intel documents
    /// as undefined after a shift. When a register has no mask entry, every bit
    /// is treated as defined.
    /// </para>
    /// </remarks>
    public sealed class MooRegisterSet
    {
        /// <summary>True when this set uses the 32-bit <c>RG32</c> layout; false for 16-bit <c>REGS</c>.</summary>
        public bool Is32Bit;

        /// <summary>Bit <c>i</c> set when register index <c>i</c> carries a value in <see cref="Values"/>.</summary>
        public uint PresentMask;

        /// <summary>Register values indexed by the canonical <see cref="MooRegIndex"/> position. Length is 14 (16-bit) or 20 (32-bit).</summary>
        public uint[] Values = System.Array.Empty<uint>();

        /// <summary>Bit <c>i</c> set when register index <c>i</c> carries a validity mask in <see cref="MaskValues"/>.</summary>
        public uint MaskPresentMask;

        /// <summary>Per-register validity masks: a SET bit marks a DEFINED result bit (compare), a CLEAR bit an undefined bit (ignore). Length matches <see cref="Values"/>.</summary>
        public uint[] MaskValues = System.Array.Empty<uint>();

        /// <summary>
        /// Try to read a register value by canonical index.
        /// </summary>
        /// <param name="index">Canonical register index — a <see cref="MooRegIndex"/> constant.</param>
        /// <param name="value">Receives the register value when present; otherwise 0.</param>
        /// <returns><c>true</c> when the register's present-bit is set.</returns>
        public bool TryGetValue(int index, out uint value)
        {
            if (index >= 0 && (PresentMask & (1u << index)) != 0 && index < Values.Length)
            {
                value = Values[index];
                return true;
            }
            value = 0;
            return false;
        }

        /// <summary>
        /// Try to read a register's defined-bit validity mask by canonical index.
        /// </summary>
        /// <param name="index">Canonical register index — a <see cref="MooRegIndex"/> constant.</param>
        /// <param name="mask">Receives the validity mask (set bit = defined) when present; otherwise 0.</param>
        /// <returns><c>true</c> when the register has a validity mask entry.</returns>
        public bool TryGetMask(int index, out uint mask)
        {
            if (index >= 0 && (MaskPresentMask & (1u << index)) != 0 && index < MaskValues.Length)
            {
                mask = MaskValues[index];
                return true;
            }
            mask = 0;
            return false;
        }
    }

    /// <summary>
    /// A single memory cell from a MOO <c>RAM </c> subchunk: a 24/32-bit
    /// linear address and the byte stored there.
    /// </summary>
    public struct MooRamEntry
    {
        /// <summary>Linear memory address (little-endian uint32 in the file).</summary>
        public uint Address;
        /// <summary>Byte value at <see cref="Address"/>.</summary>
        public byte Value;
    }

    /// <summary>
    /// Canonical bus-status meaning decoded from the raw <c>bus_status</c> byte.
    /// The raw encoding DIFFERS per CPU (8088/8086 use the octal S0–S2 values,
    /// the 80286 and 80386 use different bit packings), so the reader maps each
    /// CPU's raw value onto this single shared enum. Verified against the MOO
    /// format spec's per-CPU bus-status table (moo_format_v1.md).
    /// </summary>
    public enum MooBusStatus : byte
    {
        /// <summary>Interrupt acknowledge.</summary>
        InterruptAck = 0,
        /// <summary>I/O read (IN).</summary>
        IoRead = 1,
        /// <summary>I/O write (OUT).</summary>
        IoWrite = 2,
        /// <summary>Memory data read.</summary>
        MemRead = 3,
        /// <summary>Memory data write.</summary>
        MemWrite = 4,
        /// <summary>Halt acknowledge.</summary>
        Halt = 5,
        /// <summary>Code (instruction prefetch) fetch.</summary>
        CodeFetch = 6,
        /// <summary>Passive / idle — no active bus transfer.</summary>
        Passive = 7,
    }

    /// <summary>
    /// Queue-operation status decoded from the raw <c>queue_op_status</c> byte.
    /// Valid only for the 8088 / 8086 / V20 / V30 captures, whose Maximum-mode
    /// QS0 / QS1 pins record it; the 80286 / 80386 have no queue-status pins so
    /// their captures always report <see cref="None"/>.
    /// </summary>
    /// <remarks>
    /// Per the MOO spec and the SingleStepTests README, a queue-op status
    /// reflects an operation that occurred on the PREVIOUS cycle — correlating a
    /// queue op back to a T-state requires offsetting by one cycle.
    /// </remarks>
    public enum MooQueueOp : byte
    {
        /// <summary>No queue operation this cycle.</summary>
        None = 0,
        /// <summary>First byte of an opcode read from the queue (instruction boundary).</summary>
        FirstByte = 1,
        /// <summary>Queue emptied / flushed (control transfer).</summary>
        Emptied = 2,
        /// <summary>A subsequent (non-first) byte read from the queue.</summary>
        Subsequent = 3,
    }

    /// <summary>
    /// One captured CPU clock from a MOO <c>CYCL</c> subchunk (or one entry of
    /// the 8088 v2 JSON <c>cycles</c> array). Mirrors the 15-byte per-cycle
    /// record: external pins, the multiplexed address/data latch, the i8288
    /// memory / IO command status, the bus-status and T-state enums, and (8088 /
    /// 8086 only) the prefetch-queue operation plus the byte it moved.
    /// </summary>
    public struct MooCycle
    {
        /// <summary>Pin bitfield 0 — bit0 ALE, bit1 BHE, bit2 READY, bit3 LOCK (8088/8086 layout).</summary>
        public byte PinBitfield0;

        /// <summary>20/24/32-bit multiplexed address latched on this cycle.</summary>
        public uint AddressLatch;

        /// <summary>Raw segment-status enum byte (S3/S4 → active segment).</summary>
        public byte SegmentStatus;

        /// <summary>i8288 memory-command bitfield — bit0 Write, bit1 Advanced-Write, bit2 Read.</summary>
        public byte MemoryStatus;

        /// <summary>i8288 IO-command bitfield — bit0 Write, bit1 Advanced-Write, bit2 Read.</summary>
        public byte IoStatus;

        /// <summary>Pin bitfield 1 — bit0 BHE (second pin group).</summary>
        public byte PinBitfield1;

        /// <summary>16-bit data-bus value sampled on this cycle.</summary>
        public ushort DataBus;

        /// <summary>Canonical bus status (raw per-CPU encoding already mapped).</summary>
        public MooBusStatus BusStatus;

        /// <summary>T-state index — 0 = Ti (idle), 1 = T1/Ts, 2 = T2/Tc, 3 = T3, 4 = T4.</summary>
        public byte TState;

        /// <summary>Prefetch-queue operation that occurred (8088 / 8086 only).</summary>
        public MooQueueOp QueueOp;

        /// <summary>Byte moved by <see cref="QueueOp"/> when one occurred; otherwise 0.</summary>
        public byte QueueByte;
    }

    /// <summary>
    /// One side (initial or final) of a MOO test's CPU + memory state.
    /// </summary>
    public sealed class MooState
    {
        /// <summary>Register snapshot (16-bit <c>REGS</c> or 32-bit <c>RG32</c>), with any companion undefined-bit mask folded in.</summary>
        public MooRegisterSet Registers = new MooRegisterSet();

        /// <summary>Memory cells listed for this state. Length is <see cref="RamCount"/>.</summary>
        public MooRamEntry[] Ram = System.Array.Empty<MooRamEntry>();

        /// <summary>Number of valid entries in <see cref="Ram"/>.</summary>
        public int RamCount;

        /// <summary>Prefetch-queue bytes from the optional <c>QUEU</c> subchunk; empty for real-mode 286 tests.</summary>
        public byte[] Queue = System.Array.Empty<byte>();
    }

    /// <summary>
    /// Decoded <c>EXCP</c> subchunk — present only when the instruction raised
    /// a CPU exception (80286 / 80386 corpora). Carries the interrupt/vector
    /// number and the linear stack address where the FLAGS image was pushed,
    /// so undefined flag bits in that pushed image can be masked on compare.
    /// </summary>
    public sealed class MooException
    {
        /// <summary>True when the test carried an <c>EXCP</c> subchunk.</summary>
        public bool Present;

        /// <summary>Exception / interrupt vector number that was raised.</summary>
        public byte Number;

        /// <summary>Linear address on the stack where the pushed FLAGS word lives.</summary>
        public uint FlagsAddressOnStack;
    }

    /// <summary>
    /// One decoded MOO <c>TEST</c> chunk: the instruction bytes plus the
    /// initial and final CPU/memory states and any raised exception.
    /// </summary>
    public sealed class MooTest
    {
        /// <summary>Zero-based test index within the file.</summary>
        public uint Index;

        /// <summary>Human-readable disassembly from the <c>NAME</c> subchunk.</summary>
        public string Name = string.Empty;

        /// <summary>Raw instruction opcode bytes from the <c>BYTS</c> subchunk. Length is <see cref="ByteCount"/>.</summary>
        public byte[] Bytes = System.Array.Empty<byte>();

        /// <summary>Number of valid bytes in <see cref="Bytes"/>.</summary>
        public int ByteCount;

        /// <summary>Pre-execution CPU + memory state (<c>INIT</c>).</summary>
        public MooState Initial = new MooState();

        /// <summary>Post-execution CPU + memory state (<c>FINA</c>) — sparse; only changed values are present.</summary>
        public MooState Final = new MooState();

        /// <summary>Exception raised by the instruction, if any (<c>EXCP</c>).</summary>
        public MooException Exception = new MooException();

        /// <summary>Per-cycle bus trace from the <c>CYCL</c> subchunk; empty when absent. Length is <see cref="CycleCount"/>.</summary>
        public MooCycle[] Cycles = System.Array.Empty<MooCycle>();

        /// <summary>Number of valid entries in <see cref="Cycles"/> — the captured total cycle count for the instruction.</summary>
        public int CycleCount;

        /// <summary>SHA-1 identity of the test from the <c>HASH</c> subchunk (20 bytes).</summary>
        public byte[] Hash = System.Array.Empty<byte>();
    }

    /// <summary>
    /// A fully parsed MOO file: header identity plus every decoded
    /// <see cref="MooTest"/>.
    /// </summary>
    public sealed class MooFile
    {
        /// <summary>CPU identity decoded from the header chunk.</summary>
        public MooCpuId CpuId;

        /// <summary>Format major version from the header chunk.</summary>
        public byte MajorVersion;

        /// <summary>Format minor version from the header chunk.</summary>
        public byte MinorVersion;

        /// <summary>Test count declared in the header chunk.</summary>
        public uint DeclaredTestCount;

        /// <summary>Instruction mnemonic from the <c>META</c> chunk (space-trimmed).</summary>
        public string Mnemonic = string.Empty;

        /// <summary>CPU mode from the <c>META</c> chunk: 0 = real mode.</summary>
        public byte CpuMode;

        /// <summary>File-level default validity mask from a top-level <c>RMSK</c> / <c>RM32</c> chunk (set bit = defined), applied when a test's final state has none. Null when absent.</summary>
        public MooRegisterSet? DefaultMask;

        /// <summary>All decoded tests, in file order. Length is <see cref="TestCount"/>.</summary>
        public MooTest[] Tests = System.Array.Empty<MooTest>();

        /// <summary>Number of valid entries in <see cref="Tests"/>.</summary>
        public int TestCount;
    }
}
