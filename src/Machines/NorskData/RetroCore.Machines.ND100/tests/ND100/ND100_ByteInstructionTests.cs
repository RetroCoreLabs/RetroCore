//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Machines.ND100;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Unit tests for the ND-100 byte instructions LBYT / SBYT and the
    /// BSET ZRO/ONE SSPTM (PTM) bracket that SINTRAN wraps around them.
    ///
    /// Background: DOCS\BUG_SINTRAN_M_ErrorText_Garbled.md
    /// SINTRAN III M prints its ERS error text garbled (":EER@^") on RetroCore while
    /// the independent nd100x C emulator prints the full line. The signature points at
    /// the byte-pointer path:
    ///
    ///   - Strings are packed 2 chars per 16-bit word.
    ///   - LBYT/SBYT address a byte via T (word base) and X (byte index):
    ///         effective word address = (T) + X/2
    ///         X even => LEFT/HIGH byte of the word (ND-100 is big-endian in the word)
    ///         X odd  => RIGHT/LOW byte of the word
    ///   - SINTRAN brackets the access with:
    ///         BSET ZRO SSPTM   ; clear PTM  => byte access uses the NORMAL page table
    ///         SBYT
    ///         BSET ONE SSPTM   ; restore PTM => APT selection active again
    ///
    /// These tests validate both the pure byte-address semantics (paging off) and the
    /// PTM/APT interaction (paging on, two different page tables), aligned with the
    /// C reference implementation in nd100x (src/cpu/cpu_instr.c ndfunc_lbyt/ndfunc_sbyt
    /// and src/cpu/cpu_mms.c mapVirtualToPhysical: APT is only used when PTM && UseAPT).
    /// </summary>
    public class ND100_ByteInstructionTests
    {
        // Opcodes (octal => hex)
        private const ushort OP_LBYT = 0xC480;          // 0142200
        private const ushort OP_SBYT = 0xC580;          // 0142600
        private const ushort OP_BSET_ZRO_SSPTM = 0xF800; // 0174000, bn=0 (SSPTM), dr=0 (STS)
        private const ushort OP_BSET_ONE_SSPTM = 0xF880; // 0174200, bn=0 (SSPTM), dr=0 (STS)

        // Fixed address where test opcodes are planted (identity-mapped in the paging tests)
        private const uint CODE_ADDR = 0x0100;

        private ND100Memory mem;
        private CpuND100 cpu;
        private Registers regs;
        private RetroCore.CPU.ND100.Registers ndregs;

        private readonly CpuND100.CpuType cputype = CpuND100.CpuType.ND100CX;
        private readonly CpuND100.MMSType mmstype = CpuND100.MMSType.MMS1;

        [SetUp]
        public void Setup()
        {
            mem = new ND100Memory(8 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test); // 8 MWord = 16 MB
            var systemBus = mem.Bus;
            cpu = new CpuND100(systemBus, cputype, mmstype) { PhysicalMemory = mem };
            regs = (Registers)cpu.CpuRegisters;
            ndregs = regs;
        }

        #region Helper Methods

        private void WriteMemory(uint address, ushort value)
        {
            cpu.WriteVirtualMemory(address, value, CpuND100.PageTable.StandardPageTable);
        }

        private ushort ReadMemory(uint address)
        {
            return (ushort)cpu.ReadVirtualMemory(address, CpuND100.PageTable.StandardPageTable);
        }

        /// <summary>
        /// Plant an opcode at CODE_ADDR, then fetch and execute it exactly like the CPU loop does.
        /// </summary>
        private void Execute(ushort opcode)
        {
            WriteMemory(CODE_ADDR, opcode);
            regs.PC = (ushort)CODE_ADDR;
            var di = cpu.FetchInstruction(CODE_ADDR);
            regs.fetchedInstructionRef = di;
            regs.PC++; // PC points past the opcode before execution, as in the real fetch loop
            regs.ExecuteFetchedInstruction();
        }

        /// <summary>
        /// Set up the Page Control Register for the given level (copied from ND100_MMS1Test).
        /// </summary>
        private void setPCR(ushort ring, ushort level, ushort apt, ushort ptn)
        {
            if (ring > 0b11) throw new Exception("Invalid ring");
            if (level > 15) throw new Exception("Invalid level");
            if ((apt > 0b11) || (ptn > 0b11)) throw new Exception("Page table number must be 0-3 in MMS1 mode");

            ushort pcr = (ushort)(ring |
                         0 << 2 |    // bit 2 = 0 => MMS1 (4 page tables)
                     level << 3 |    // level
                       apt << 7 |    // alternative page table number
                      (ptn << 11));  // normal page table number

            ndregs.PCR[regs.PIL] = pcr;
        }

        /// <summary>
        /// Enable paging (extended mode) with:
        ///   PT0 (normal PT):      identity map    VPN => PPN = vpn
        ///   PT1 (alternative PT): offset map      VPN => PPN = vpn + 64
        /// All pages get WPM|RPM|FPM and ring 3, PCR runs ring 3, level 0, ptn=0, apt=1.
        /// This makes normal-PT and APT accesses land in physically different pages so the
        /// PTM gating of LBYT/SBYT is directly observable in physical memory.
        /// </summary>
        private void SetupPagingWithSplitTables()
        {
            regs.PONI = true; // paging on
            regs.SEXI = true; // extended mode: PTs shadow at 177000 (0xFE00), 2 words per entry

            // WPM (bit 15) | RPM (bit 14) | FPM (bit 13) | ring 3 (bits 10-9) in the high PTE word
            ushort highPT = (ushort)(1 << 15 | 1 << 14 | 1 << 13 | 3 << 9);

            uint shadowMem = 0xFE00;
            for (int pageTable = 0; pageTable < 4; pageTable++)
            {
                for (ushort vpn = 0; vpn < 64; vpn++)
                {
                    // PT0 identity-maps; PT1 maps 64 pages higher; PT2/PT3 also offset (unused)
                    ushort ppn = (ushort)(vpn + pageTable * 64);

                    ndregs.pagingTables.Write(shadowMem++, highPT, regs.SEXI);
                    ndregs.pagingTables.Write(shadowMem++, ppn, regs.SEXI);
                }
            }

            setPCR(3, 0, 1, 0); // ring 3, level 0, APT = PT1, normal PT = PT0
        }

        #endregion

        #region LBYT - pure byte addressing (paging off)

        [Test]
        public void LBYT_EvenX_ReadsHighByte()
        {
            regs.PONI = false;

            // Word at 0x1000 + 4/2 = 0x1002 holds 0xABCD; X=4 (even) => HIGH byte 0xAB
            WriteMemory(0x1002, 0xABCD);
            ndregs.currentRegisters.T = 0x1000;
            ndregs.currentRegisters.X = 4;
            ndregs.currentRegisters.A = 0xFFFF; // must be fully replaced (bits 8-15 cleared)

            Execute(OP_LBYT);

            Assert.That(ndregs.currentRegisters.A, Is.EqualTo(0x00AB), "Even X must read the LEFT/HIGH byte and clear A bits 8-15");
        }

        [Test]
        public void LBYT_OddX_ReadsLowByte()
        {
            regs.PONI = false;

            // Word at 0x1000 + 5/2 = 0x1002 holds 0xABCD; X=5 (odd) => LOW byte 0xCD
            WriteMemory(0x1002, 0xABCD);
            ndregs.currentRegisters.T = 0x1000;
            ndregs.currentRegisters.X = 5;
            ndregs.currentRegisters.A = 0xFFFF;

            Execute(OP_LBYT);

            Assert.That(ndregs.currentRegisters.A, Is.EqualTo(0x00CD), "Odd X must read the RIGHT/LOW byte and clear A bits 8-15");
        }

        [Test]
        public void LBYT_XCrossesWordBoundary()
        {
            regs.PONI = false;

            // "ABCD" packed big-endian: word0 = 'A''B', word1 = 'C''D'
            WriteMemory(0x2000, 0x4142); // 'A'=0x41, 'B'=0x42
            WriteMemory(0x2001, 0x4344); // 'C'=0x43, 'D'=0x44

            ndregs.currentRegisters.T = 0x2000;

            char[] expected = { 'A', 'B', 'C', 'D' };
            for (ushort x = 0; x < 4; x++)
            {
                ndregs.currentRegisters.X = x;
                Execute(OP_LBYT);
                Assert.That(ndregs.currentRegisters.A, Is.EqualTo((ushort)expected[x]),
                    $"LBYT with X={x} must return '{expected[x]}'");
            }
        }

        [Test]
        public void LBYT_EffectiveAddressWrapsAt64K()
        {
            regs.PONI = false;

            // T=0xFFFF, X=2 => word address 0xFFFF + 1 = 0x10000, which must wrap to 0x0000
            // (the C reference passes the address as a 16-bit ushort, so it truncates)
            WriteMemory(0x0000, 0x5A3C);
            ndregs.currentRegisters.T = 0xFFFF;
            ndregs.currentRegisters.X = 2;

            Execute(OP_LBYT);

            Assert.That(ndregs.currentRegisters.A, Is.EqualTo(0x005A), "Effective word address must wrap modulo 64K like the C reference");
        }

        #endregion

        #region SBYT - pure byte addressing (paging off)

        [Test]
        public void SBYT_EvenX_WritesHighByte_PreservesLowByte()
        {
            regs.PONI = false;

            WriteMemory(0x1002, 0x1122);
            ndregs.currentRegisters.T = 0x1000;
            ndregs.currentRegisters.X = 4;      // even => LEFT/HIGH byte
            ndregs.currentRegisters.A = 0x00AA;

            Execute(OP_SBYT);

            Assert.That(ReadMemory(0x1002), Is.EqualTo(0xAA22), "Even X must replace only the HIGH byte");
            Assert.That(ndregs.currentRegisters.A, Is.EqualTo(0x00AA), "A must be unchanged by SBYT");
        }

        [Test]
        public void SBYT_OddX_WritesLowByte_PreservesHighByte()
        {
            regs.PONI = false;

            WriteMemory(0x1002, 0x1122);
            ndregs.currentRegisters.T = 0x1000;
            ndregs.currentRegisters.X = 5;      // odd => RIGHT/LOW byte
            ndregs.currentRegisters.A = 0x00AA;

            Execute(OP_SBYT);

            Assert.That(ReadMemory(0x1002), Is.EqualTo(0x11AA), "Odd X must replace only the LOW byte");
            Assert.That(ndregs.currentRegisters.A, Is.EqualTo(0x00AA), "A must be unchanged by SBYT");
        }

        [Test]
        public void SBYT_UsesOnlyLowByteOfA()
        {
            regs.PONI = false;

            // Only A bits 0-7 are stored; the garbage in A bits 8-15 must not leak into memory
            WriteMemory(0x1000, 0x0000);
            ndregs.currentRegisters.T = 0x1000;
            ndregs.currentRegisters.X = 0;      // even => HIGH byte
            ndregs.currentRegisters.A = 0x77AA;

            Execute(OP_SBYT);

            Assert.That(ReadMemory(0x1000), Is.EqualTo(0xAA00), "Only A bits 0-7 may be stored (as the HIGH byte here)");
        }

        /// <summary>
        /// The exact SINTRAN string-builder idiom: store "ERROR" byte by byte with SBYT
        /// (X = 0..4 from word base T), then verify the packed big-endian words and read
        /// the string back with LBYT. This is the operation that produces the garbled
        /// ":EER@^" console text if byte selection or ordering is wrong.
        /// </summary>
        [Test]
        public void SBYT_LBYT_RoundTrip_PackedString_ERROR()
        {
            regs.PONI = false;

            const string text = "ERROR";
            const uint strBase = 0x3000;

            // Pre-fill with a marker so we can see that SBYT preserves untouched halves
            WriteMemory(strBase + 0, 0x5555);
            WriteMemory(strBase + 1, 0x5555);
            WriteMemory(strBase + 2, 0x5555);

            // Store the string with SBYT, X = byte index 0..4
            for (ushort i = 0; i < text.Length; i++)
            {
                ndregs.currentRegisters.T = (ushort)strBase;
                ndregs.currentRegisters.X = i;
                ndregs.currentRegisters.A = (ushort)text[i];
                Execute(OP_SBYT);
            }

            // Packed big-endian, 2 chars per word: 'E''R' | 'R''O' | 'R' + untouched 0x55
            Assert.That(ReadMemory(strBase + 0), Is.EqualTo(0x4552), "word0 must be 'E'(hi) 'R'(lo)");
            Assert.That(ReadMemory(strBase + 1), Is.EqualTo(0x524F), "word1 must be 'R'(hi) 'O'(lo)");
            Assert.That(ReadMemory(strBase + 2), Is.EqualTo(0x5255), "word2 must be 'R'(hi) with the untouched low marker byte");

            // Read the string back with LBYT
            var sb = new System.Text.StringBuilder();
            for (ushort i = 0; i < text.Length; i++)
            {
                ndregs.currentRegisters.T = (ushort)strBase;
                ndregs.currentRegisters.X = i;
                Execute(OP_LBYT);
                sb.Append((char)ndregs.currentRegisters.A);
            }

            Assert.That(sb.ToString(), Is.EqualTo(text), "LBYT must read back the exact string SBYT stored");
        }

        #endregion

        #region BSET SSPTM - the PTM bracket

        [Test]
        public void BSET_ZRO_SSPTM_ClearsPTM()
        {
            ndregs.currentRegisters.STS.PTM = true;

            Execute(OP_BSET_ZRO_SSPTM);

            Assert.That(ndregs.currentRegisters.STS.PTM, Is.False, "BSET ZRO SSPTM must clear the PTM bit in STS");
        }

        [Test]
        public void BSET_ONE_SSPTM_SetsPTM()
        {
            ndregs.currentRegisters.STS.PTM = false;

            Execute(OP_BSET_ONE_SSPTM);

            Assert.That(ndregs.currentRegisters.STS.PTM, Is.True, "BSET ONE SSPTM must set the PTM bit in STS");
        }

        #endregion

        #region MOVB / MOVBF / BFILL - block byte instructions (paging off)

        // Opcodes (octal => hex)
        private const ushort OP_BFILL = 0xC058; // 0140130
        private const ushort OP_MOVB = 0xC059;  // 0140131
        private const ushort OP_MOVBF = 0xC05A; // 0140132

        /// <summary>
        /// MOVB copies min(lens, lend) bytes and must leave the C-reference end state:
        /// D/T bit 15 = end parity, T bits 0-11 = bytes moved, A/X = end word addresses.
        /// (nd100x DoMOVB in src/cpu/cpu_instr.c is the source of truth.)
        /// </summary>
        [Test]
        public void MOVB_CopiesBytes_AndSetsCReferenceEndState()
        {
            regs.PONI = false;

            // Source: "ERROR!" packed big-endian at 0x4000 (6 bytes, starts at LEFT byte)
            WriteMemory(0x4000, 0x4552); // 'E','R'
            WriteMemory(0x4001, 0x524F); // 'R','O'
            WriteMemory(0x4002, 0x5221); // 'R','!'

            // Destination field at 0x4100, pre-filled with a marker
            WriteMemory(0x4100, 0x5555);
            WriteMemory(0x4101, 0x5555);
            WriteMemory(0x4102, 0x5555);
            WriteMemory(0x4103, 0x5555);

            // Descriptors: A/D = source (start LEFT byte, 6 bytes), X/T = dest (start LEFT byte, 8 bytes)
            ndregs.currentRegisters.A = 0x4000;
            ndregs.currentRegisters.D = 6;          // bit15=0 (left), bit14=0 (normal PT), len=6
            ndregs.currentRegisters.X = 0x4100;
            ndregs.currentRegisters.T = 8;          // bit15=0 (left), bit14=0 (normal PT), len=8

            ushort pcBefore = (ushort)(CODE_ADDR + 1);
            Execute(OP_MOVB);

            // Copied text (dest > source => low-to-high copy)
            Assert.That(ReadMemory(0x4100), Is.EqualTo(0x4552), "dest word0 must be 'E','R'");
            Assert.That(ReadMemory(0x4101), Is.EqualTo(0x524F), "dest word1 must be 'R','O'");
            Assert.That(ReadMemory(0x4102), Is.EqualTo(0x5221), "dest word2 must be 'R','!'");
            Assert.That(ReadMemory(0x4103), Is.EqualTo(0x5555), "dest word3 must be untouched");

            // C-reference end state: len=6 (even) => end parity 0
            Assert.That(ndregs.currentRegisters.T & 0x0FFF, Is.EqualTo(6), "T bits 0-11 = number of bytes moved");
            Assert.That((ndregs.currentRegisters.T >> 15) & 1, Is.EqualTo(0), "T bit 15 = end parity (even)");
            Assert.That((ndregs.currentRegisters.D >> 15) & 1, Is.EqualTo(0), "D bit 15 = end parity (even)");
            Assert.That(ndregs.currentRegisters.D & 0x0FFF, Is.EqualTo(0), "D bits 0-11 nulled");

            // A/X end values per the C reference. dest > source selects the HIGH-TO-LOW
            // branch, whose last executed index is i=0, so addr_s = source, addr_d = dest:
            //   gA = addr_s + ((len + s_lr) >> 1) = 0x4000 + 3 = 0x4003
            //   gX = addr_d + ((len + d_lr) >> 1) = 0x4100 + 3 = 0x4103
            Assert.That(ndregs.currentRegisters.A, Is.EqualTo(0x4003), "A end value per C reference");
            Assert.That(ndregs.currentRegisters.X, Is.EqualTo(0x4103), "X end value per C reference");

            // Skip return
            Assert.That(regs.PC, Is.EqualTo(pcBefore + 1), "MOVB always takes the skip return");
        }

        /// <summary>
        /// MOVB with an ODD byte count must only touch the copied halves, and bit 15 must end up
        /// pointing at the NEXT FREE byte — parity (len + d_lr) &amp; 1 = (3 + 0) &amp; 1 = 1 here.
        /// </summary>
        /// <remarks>
        /// CORRECTED 2026-07-20 (expected value changed from 0 to 1 — read this before reverting).
        ///
        /// This assertion previously locked in 0 with the rationale "per the C reference, dest &gt;
        /// source selects the high-to-low branch which resets i to 0 after the loop, so the end
        /// parity in bit 15 is (0 + d_lr) = 0 here — NOT the odd-length parity one might expect.
        /// Verbatim alignment wins." That expectation was copied from nd100x, not from hardware,
        /// and its own wording flagged it as counter-intuitive. It is WRONG:
        ///
        ///   * The manual states "After execution, bit 15 of the D and T registers point to the end
        ///     of the field that has been moved" (nd100-markdown cpu_documentation.md:5481). The end
        ///     of the field is the byte AFTER the last one moved, so its half is the start half
        ///     advanced by the byte count.
        ///   * The real ND-110 RASK microcode oracle, stepped on this exact shape (source 01500 ->
        ///     dest 01540, i.e. the same descending source &lt; dest case, destination word 0360),
        ///     returns D=8000 T=8003 X=0361 for len=3 startHalf=L and D=0000 T=0003 X=0362 for
        ///     len=3 startHalf=R — i.e. exactly (len + d_lr) &amp; 1, reproduced bit-for-bit across
        ///     runs and self-consistent with the bytes it actually wrote.
        ///
        /// Here 3 bytes are copied starting on the left half of 0x4100, so they occupy 0x4100 high,
        /// 0x4100 low and 0x4101 high; the next free byte is 0x4101 LOW = a right half = bit 15 = 1.
        /// The old expectation of 0 pointed back at 0x4101's HIGH byte, which the move had just
        /// overwritten. Locked by the oracle-validated
        /// ND110_CompareOpcodes.MOVB_MOVBF_EndOfFieldHalf_MatchesMicrocode.
        /// </remarks>
        [Test]
        public void MOVB_OddLength_SetsEndParity()
        {
            regs.PONI = false;

            WriteMemory(0x4000, 0x4142); // 'A','B'
            WriteMemory(0x4001, 0x4344); // 'C','D'
            WriteMemory(0x4100, 0x0000);
            WriteMemory(0x4101, 0x7777);

            ndregs.currentRegisters.A = 0x4000;
            ndregs.currentRegisters.D = 3;          // 3 bytes: 'A','B','C'
            ndregs.currentRegisters.X = 0x4100;
            ndregs.currentRegisters.T = 8;

            Execute(OP_MOVB);

            Assert.That(ReadMemory(0x4100), Is.EqualTo(0x4142), "word0 = 'A','B'");
            Assert.That(ReadMemory(0x4101), Is.EqualTo(0x4377), "word1 high = 'C', low untouched");
            Assert.That((ndregs.currentRegisters.T >> 15) & 1, Is.EqualTo(1), "T bit 15 = end-of-field half = (len + d_lr) & 1 = (3 + 0) & 1 (RASK microcode; manual cpu_documentation.md:5481)");
            Assert.That(ndregs.currentRegisters.T & 0x0FFF, Is.EqualTo(3), "T count = 3 bytes moved");
        }

        /// <summary>
        /// REGRESSION: MOVB must select the SOURCE byte-half with s_lr, not d_lr.
        /// </summary>
        /// <remarks>
        /// FIX A, 2026-08-21. The read used to be
        /// <c>thebyte = ((i + d_lr) &amp; 1) ? thebyte : (thebyte &gt;&gt; 8) &amp; 0xFF;</c>
        /// with a comment saying "byte-half select uses d_lr on the read side too - exactly
        /// as the C reference". nd100x really does that
        /// (E:\Dev\Emulators\ND\nd100x\src\cpu\cpu_instr.c, DoMOVB), so this was a faithful
        /// port of a real defect: the line ABOVE it picks the source WORD with s_lr, and the
        /// two together identify ONE source byte, so they must use the SAME selector.
        ///
        /// It is invisible whenever s_lr == d_lr, which is why every existing MOVB test
        /// missed it - they all start both fields on the left half.
        ///
        /// Here the source starts on the LEFT half and the destination on the RIGHT half of
        /// two DIFFERENT, non-overlapping words, so only FIX A is in play (no overlap, so the
        /// direction fix cannot mask or cause the result).
        /// </remarks>
        [Test]
        public void MOVB_SourceHalfDiffersFromDestHalf_ReadsWithSLr_NotDLr()
        {
            regs.PONI = false;

            // Source "ABCD" at 0x4000, starting on the LEFT byte.
            WriteMemory(0x4000, 0x4142); // 'A','B'
            WriteMemory(0x4001, 0x4344); // 'C','D'

            // Destination at 0x4100, starting on the RIGHT byte, pre-filled with markers.
            WriteMemory(0x4100, 0x5555);
            WriteMemory(0x4101, 0x5555);
            WriteMemory(0x4102, 0x5555);

            ndregs.currentRegisters.A = 0x4000;
            ndregs.currentRegisters.D = 4;                  // s_lr = 0 (LEFT), len = 4
            ndregs.currentRegisters.X = 0x4100;
            ndregs.currentRegisters.T = (ushort)(4 | 0x8000); // d_lr = 1 (RIGHT), len = 4

            Execute(OP_MOVB);

            // Destination byte i sits at word 0x4100 + ((i + 1) >> 1), half (i + 1) & 1:
            //   i=0 -> 0x4100 low, i=1 -> 0x4101 high, i=2 -> 0x4101 low, i=3 -> 0x4102 high
            Assert.That(ReadMemory(0x4100), Is.EqualTo(0x5541),
                "0x4100: high untouched marker, low = 'A' (source byte 0, read from the LEFT half)");
            Assert.That(ReadMemory(0x4101), Is.EqualTo(0x4243),
                "0x4101 = 'B','C' - reading the source with d_lr instead of s_lr corrupts these");
            Assert.That(ReadMemory(0x4102), Is.EqualTo(0x4455),
                "0x4102: high = 'D', low untouched marker");
        }

        /// <summary>
        /// REGRESSION: an in-place MOVB that shifts a packed string RIGHT by one byte must
        /// copy DESCENDING, or it overwrites its own source.
        /// </summary>
        /// <remarks>
        /// FIX B, 2026-08-21. The direction test was <c>dir = (source &lt; dest)</c>, comparing
        /// WORD addresses only. When the two fields share a word but start on different halves,
        /// that yields "ascending" for a move that goes FORWARD in memory, and each source byte
        /// is destroyed before it is read.
        ///
        /// The nd100x C reference does not implement this case at all - it has an explicit
        /// <c>else if (source - dest == 0) { /* :TODO: check bytes to determine direction ... */ }</c>
        /// (E:\Dev\Emulators\ND\nd100x\src\cpu\cpu_instr.c, DoMOVB), so the reference author
        /// knew the case was unfinished. The manual states MOVB "takes care of source- and
        /// destination-field overlap", so the direction must come from the real BYTE positions.
        ///
        /// THIS IS THE REAL SINTRAN CASE. The ND-500 monitor builds "(user)TERMINAL-1" at
        /// 100236B-100244B by shifting the 16-character user name right one byte in place to
        /// open room for the '(' - source == dest, s_lr = 0, d_lr = 1, len = 16. With the old
        /// code "SYSTEM" printed as "YSTSMS S S S S S" on a real boot. Both fixes are required:
        /// FIX A alone gives "SSSSSSSSSSSSSSSS", FIX B alone gives "YSTSME".
        /// </remarks>
        [Test]
        public void MOVB_InPlaceRightShiftByOneByte_SintranNameBuilder_Regression()
        {
            regs.PONI = false;

            // "SYSTEM" + 10 blanks, packed big-endian at 0x4200 (the 16-char user-name field).
            WriteMemory(0x4200, 0x5359); // 'S','Y'
            WriteMemory(0x4201, 0x5354); // 'S','T'
            WriteMemory(0x4202, 0x454D); // 'E','M'
            WriteMemory(0x4203, 0x2020);
            WriteMemory(0x4204, 0x2020);
            WriteMemory(0x4205, 0x2020);
            WriteMemory(0x4206, 0x2020);
            WriteMemory(0x4207, 0x2020);
            WriteMemory(0x4208, 0x2020); // receives the 16th shifted byte in its high half

            // Same word base for both fields; source starts LEFT, destination starts RIGHT.
            ndregs.currentRegisters.A = 0x4200;
            ndregs.currentRegisters.D = 16;                    // s_lr = 0 (LEFT), len = 16
            ndregs.currentRegisters.X = 0x4200;
            ndregs.currentRegisters.T = (ushort)(16 | 0x8000); // d_lr = 1 (RIGHT), len = 16

            Execute(OP_MOVB);

            // Every source byte moves one byte later, so the field reads 'S' 'Y' 'S' 'T' 'E' 'M'
            // starting at byte 1. Byte 0 (0x4200 high) is not a destination and keeps its value.
            Assert.That(ReadMemory(0x4200), Is.EqualTo(0x5353),
                "0x4200: high = untouched original 'S', low = shifted 'S'");
            Assert.That(ReadMemory(0x4201), Is.EqualTo(0x5953), "0x4201 = 'Y','S'");
            Assert.That(ReadMemory(0x4202), Is.EqualTo(0x5445), "0x4202 = 'T','E'");
            Assert.That(ReadMemory(0x4203), Is.EqualTo(0x4D20), "0x4203 = 'M',' '");
            Assert.That(ReadMemory(0x4204), Is.EqualTo(0x2020), "0x4204 = two blanks");

            // The old code produced (0x53 << 8) | (src_word & 0xFF) from 0x4201 onwards -
            // 0x5353, 0x5354... - which is what printed as "YSTSMS S S S S S".
            Assert.That(ReadMemory(0x4201), Is.Not.EqualTo(0x5354),
                "0x4201 = 0x5354 is the pre-fix corruption signature (frozen 'S' in the high half)");
        }

        /// <summary>
        /// MOVBF decrements both byte counters and reports them in D/T bits 0-11
        /// (a successful copy ends with both reduced by the number of bytes moved).
        /// </summary>
        [Test]
        public void MOVBF_CopiesForward_AndDecrementsCounters()
        {
            regs.PONI = false;

            WriteMemory(0x4000, 0x484F); // 'H','O'
            WriteMemory(0x4001, 0x4C41); // 'L','A'
            WriteMemory(0x4100, 0x0000);
            WriteMemory(0x4101, 0x0000);

            ndregs.currentRegisters.A = 0x4000;
            ndregs.currentRegisters.D = 4;          // source: 4 bytes
            ndregs.currentRegisters.X = 0x4100;
            ndregs.currentRegisters.T = 6;          // dest: room for 6

            ushort pcBefore = (ushort)(CODE_ADDR + 1);
            Execute(OP_MOVBF);

            Assert.That(ReadMemory(0x4100), Is.EqualTo(0x484F), "word0 = 'H','O'");
            Assert.That(ReadMemory(0x4101), Is.EqualTo(0x4C41), "word1 = 'L','A'");

            // C reference: lens/lend decremented by bytes moved => D count 0, T count 2
            Assert.That(ndregs.currentRegisters.D & 0x0FFF, Is.EqualTo(0), "D count = 4-4 = 0");
            Assert.That(ndregs.currentRegisters.T & 0x0FFF, Is.EqualTo(2), "T count = 6-4 = 2");

            // No forbidden overlap => skip return
            Assert.That(regs.PC, Is.EqualTo(pcBefore + 1), "MOVBF takes the skip return when no overlap");
        }

        /// <summary>
        /// BFILL fills the destination field with A's low byte and leaves the
        /// C-reference end state (T &= 0x7000 + end parity in bit 15, X = end word).
        /// </summary>
        [Test]
        public void BFILL_FillsField_AndSetsCReferenceEndState()
        {
            regs.PONI = false;

            WriteMemory(0x4200, 0x1111);
            WriteMemory(0x4201, 0x1111);
            WriteMemory(0x4202, 0x1111);

            ndregs.currentRegisters.A = (ushort)'*';   // fill byte 0x2A
            ndregs.currentRegisters.X = 0x4200;
            ndregs.currentRegisters.T = 5;             // 5 bytes, start LEFT byte, normal PT

            ushort pcBefore = (ushort)(CODE_ADDR + 1);
            Execute(OP_BFILL);

            Assert.That(ReadMemory(0x4200), Is.EqualTo(0x2A2A), "word0 fully filled");
            Assert.That(ReadMemory(0x4201), Is.EqualTo(0x2A2A), "word1 fully filled");
            Assert.That(ReadMemory(0x4202), Is.EqualTo(0x2A11), "word2 high filled, low untouched");

            Assert.That(ndregs.currentRegisters.T & 0x0FFF, Is.EqualTo(0), "T count nulled");
            Assert.That((ndregs.currentRegisters.T >> 15) & 1, Is.EqualTo(1), "T bit 15 = end parity (5 is odd => right)");
            Assert.That(ndregs.currentRegisters.X, Is.EqualTo(0x4202), "X = word containing the next free byte");

            Assert.That(regs.PC, Is.EqualTo(pcBefore + 1), "BFILL always takes the skip return");
        }

        /// <summary>
        /// REGRESSION (the SINTRAN M ":EER@^" bug class): MOVB must honour the
        /// PER-OPERAND page-table flags in D bit 14 (source) and T bit 14 (destination).
        /// The pre-fix implementation forced the APT for BOTH operands, so a copy that
        /// should read via the APT and write via the normal PT (or vice versa) landed
        /// in the wrong physical pages. Verified against nd100x DoMOVB (s_apt/d_apt from
        /// gD/gT bit 14) + cpu_mms.c (APT is selected only when STS_PTM &amp;&amp; UseAPT).
        /// </summary>
        [Test]
        public void MOVB_HonoursPerOperandAptBits()
        {
            SetupPagingWithSplitTables();
            ndregs.currentRegisters.STS.PTM = true; // PTM on: bit-14 APT requests take effect

            // VA 0x0800 = VPN 2. PT0 (normal) maps to phys page 2; PT1 (APT) to phys page 66.
            const ushort srcVa = 0x0800;
            const ushort dstVa = 0x0C00; // VPN 3 => phys page 3 (normal) / 67 (APT)
            const uint physSrcApt = (2u + 64u) << 10;
            const uint physDstNormal = 3u << 10;
            const uint physDstApt = (3u + 64u) << 10;
            const uint physSrcNormal = 2u << 10;

            // Put "HI" only in the APT view of the source, a marker in the normal view
            cpu.WritePhysicalMemory(physSrcApt, ('H' << 8) | 'I');
            cpu.WritePhysicalMemory(physSrcNormal, 0x2121); // '!!' — must NOT be copied
            cpu.WritePhysicalMemory(physDstNormal, 0x0000);
            cpu.WritePhysicalMemory(physDstApt, 0x0000);

            // MOVB: source = APT (D bit 14 = 1), destination = NORMAL PT (T bit 14 = 0)
            ndregs.currentRegisters.A = srcVa;
            ndregs.currentRegisters.D = (ushort)((1 << 14) | 2); // src via APT, 2 bytes
            ndregs.currentRegisters.X = dstVa;
            ndregs.currentRegisters.T = 2;                       // dst via normal PT, 2 bytes

            Execute(OP_MOVB);

            Assert.That(cpu.ReadPhysicalMemory(physDstNormal), Is.EqualTo(('H' << 8) | 'I'),
                "Destination (normal PT) must receive the APT-source bytes");
            Assert.That(cpu.ReadPhysicalMemory(physDstApt), Is.EqualTo(0x0000),
                "The APT view of the destination must stay untouched (T bit 14 = 0)");

            regs.PONI = false;
        }

        /// <summary>
        /// REGRESSION: MOVBF with a forbidden overlap must STILL COPY and only suppress
        /// the skip return (nd100x DoMOVBF copies unconditionally; overlap only gates
        /// gPC++). The pre-fix implementation returned early without copying.
        /// </summary>
        [Test]
        public void MOVBF_ForbiddenOverlap_StillCopies_NoSkip()
        {
            regs.PONI = false;

            // Source at 0x5000, destination overlapping at 0x5001 (source < dest and
            // source + len/2 - 1 > dest => forbidden overlap per the C formula)
            WriteMemory(0x5000, 0x4142); // 'A','B'
            WriteMemory(0x5001, 0x4344); // 'C','D'
            WriteMemory(0x5002, 0x0000);
            WriteMemory(0x5003, 0x0000);

            ndregs.currentRegisters.A = 0x5000;
            ndregs.currentRegisters.D = 6;      // 6 bytes source
            ndregs.currentRegisters.X = 0x5001;
            ndregs.currentRegisters.T = 6;      // 6 bytes dest

            ushort pcBefore = (ushort)(CODE_ADDR + 1);
            Execute(OP_MOVBF);

            // No skip return on forbidden overlap
            Assert.That(regs.PC, Is.EqualTo(pcBefore), "Forbidden overlap must suppress the skip return");

            // But the copy DID happen (destination word0 received source word0's bytes)
            Assert.That(ReadMemory(0x5001), Is.EqualTo(0x4142), "MOVBF must copy even when overlap is forbidden");
        }

        #endregion

        #region PTM / alternative page table interaction (paging on)

        /// <summary>
        /// With PTM=1 the byte access must go through the ALTERNATIVE page table (PT1,
        /// mapped 64 pages higher); after BSET ZRO SSPTM (PTM=0) the identical SBYT must
        /// go through the NORMAL page table (PT0, identity map). This is investigation
        /// step 2 from the bug report: "does the byte access honour the cleared state?"
        /// </summary>
        [Test]
        public void SBYT_HonoursPTM_APTWhenSet_NormalPTWhenCleared()
        {
            SetupPagingWithSplitTables();

            // VA 0x0800 = VPN 2, DIP 0.
            //   via PT0 (identity):  physical word (2)      << 10 = 0x00800
            //   via PT1 (offset 64): physical word (2 + 64) << 10 = 0x10800
            const ushort byteBase = 0x0800;
            const uint physNormal = 2u << 10;
            const uint physApt = (2u + 64u) << 10;

            // Clear both physical destination words directly
            cpu.WritePhysicalMemory(physNormal, 0x0000);
            cpu.WritePhysicalMemory(physApt, 0x0000);

            // --- PTM = 1: SBYT must write through the ALTERNATIVE page table ---
            Execute(OP_BSET_ONE_SSPTM);
            ndregs.currentRegisters.T = byteBase;
            ndregs.currentRegisters.X = 0;       // even => HIGH byte
            ndregs.currentRegisters.A = 'E';
            Execute(OP_SBYT);

            Assert.That(cpu.ReadPhysicalMemory(physApt), Is.EqualTo('E' << 8), "With PTM=1, SBYT must write via the APT mapping");
            Assert.That(cpu.ReadPhysicalMemory(physNormal), Is.EqualTo(0x0000), "With PTM=1, the normal-PT page must stay untouched");

            // --- BSET ZRO SSPTM: PTM = 0, the same SBYT must now use the NORMAL page table ---
            Execute(OP_BSET_ZRO_SSPTM);
            ndregs.currentRegisters.T = byteBase;
            ndregs.currentRegisters.X = 0;
            ndregs.currentRegisters.A = 'F';
            Execute(OP_SBYT);

            Assert.That(cpu.ReadPhysicalMemory(physNormal), Is.EqualTo('F' << 8), "With PTM=0, SBYT must write via the NORMAL page table");
            Assert.That(cpu.ReadPhysicalMemory(physApt), Is.EqualTo('E' << 8), "With PTM=0, the APT page must stay untouched");

            // --- BSET ONE SSPTM restores the bracket ---
            Execute(OP_BSET_ONE_SSPTM);
            Assert.That(ndregs.currentRegisters.STS.PTM, Is.True, "The SINTRAN bracket must leave PTM restored to 1");

            regs.PONI = false;
        }

        /// <summary>
        /// Same PTM gating check for LBYT: the load must come from the page table selected
        /// by the current PTM state.
        /// </summary>
        [Test]
        public void LBYT_HonoursPTM_APTWhenSet_NormalPTWhenCleared()
        {
            SetupPagingWithSplitTables();

            const ushort byteBase = 0x0800; // VPN 2, DIP 0
            const uint physNormal = 2u << 10;
            const uint physApt = (2u + 64u) << 10;

            // Different content in the two physical pages so the source is unambiguous
            cpu.WritePhysicalMemory(physNormal, 'N' << 8); // via normal PT
            cpu.WritePhysicalMemory(physApt, 'A' << 8);    // via alternative PT

            ndregs.currentRegisters.T = byteBase;
            ndregs.currentRegisters.X = 0; // even => HIGH byte

            // PTM = 1 => LBYT reads via APT
            Execute(OP_BSET_ONE_SSPTM);
            Execute(OP_LBYT);
            Assert.That(ndregs.currentRegisters.A, Is.EqualTo((ushort)'A'), "With PTM=1, LBYT must read via the APT mapping");

            // PTM = 0 => LBYT reads via the normal PT
            Execute(OP_BSET_ZRO_SSPTM);
            ndregs.currentRegisters.T = byteBase;
            ndregs.currentRegisters.X = 0;
            Execute(OP_LBYT);
            Assert.That(ndregs.currentRegisters.A, Is.EqualTo((ushort)'N'), "With PTM=0, LBYT must read via the NORMAL page table");

            regs.PONI = false;
        }

        #endregion
    }
}
