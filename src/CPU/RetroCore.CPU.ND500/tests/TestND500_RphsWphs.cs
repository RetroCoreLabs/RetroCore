//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// RPHS / WPHS - read from and write to a PHYSICAL SEGMENT.
    /// <para>
    /// ND-05.009.4 sections 16.31 and 16.32. Both take ONE operand (the domain number) and carry
    /// everything else in the index registers:
    /// </para>
    /// <code>
    ///   RPHS:  while I1 &gt; 0 do  S([I4,I3) -&gt; D(&lt;domain&gt;.I2) ; I3+1 ; I2+1 ; I1-1  enddo
    ///   WPHS:  while I1 &gt; 0 do  S(&lt;domain&gt;.I2) -&gt; D(I4.I3) ; I3+1 ; I2+1 ; I1-1  enddo
    ///
    ///   I1 = byte count
    ///   I2 = logical address on the domain
    ///   I3 = address on the physical segment
    ///   I4 = physical segment number
    /// </code>
    /// <para>
    /// The move stops when I1 reaches 0 OR a page boundary is reached on the physical segment,
    /// and Z reports which: 1 when every byte moved, 0 when it stopped at a boundary with bytes
    /// still left. That makes it a PARTIAL-MOVE instruction the caller loops on.
    /// </para>
    /// <para>
    /// REGRESSION VALUE: until 2026-08-03 both implementations demanded THREE operands while the
    /// decoder emits ONE, so the guard fired on every execution and the instruction was dead -
    /// silently a no-op in C#, an illegal-operand trap in nd500x. They also took the source from
    /// an operand instead of [I4,I3], ignored I3 and I4, never stopped at a page boundary, and
    /// set Z unconditionally. RPHS is the instruction the SINTRAN swapper faults on, so a dead
    /// RPHS is not a cosmetic gap.
    /// </para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    public class TestND500_RphsWphs : ND500InstructionTestBase
    {
        /// <summary>
        /// Assemble one statement into memory at <paramref name="address"/> and return its bytes.
        /// </summary>
        private byte[] AssembleAndLoad(string assembly, uint address)
        {
            var result = ND500Assembler.AssembleSingleStatement(assembly);

            Assert.That(result.Success, Is.True,
                $"Assembly failed for '{assembly}': {string.Join("; ", result.Errors)}");

            for (int i = 0; i < result.Bytes.Length; i++)
            {
                mem.WriteMemory(address + (uint)i, result.Bytes[i]);
            }

            return result.Bytes;
        }

        /// <summary>
        /// Put the CPU in the privileged state both instructions require, and leave the MMU off
        /// so the physical-segment address is used as-is (see the documented assumption in
        /// TranslatePhysicalSegmentAddress). That keeps these tests about the MOVE semantics -
        /// the PST walk itself is covered by the MMU fixtures.
        /// </summary>
        private void SetupPrivileged()
        {
            regs.ST.PIA = true;
        }

        /// <summary>
        /// The decoder emits one operand. The handler must accept it - this is the exact guard
        /// that made the instruction dead.
        /// </summary>
        [Test]
        public void Rphs_AcceptsTheSingleDomainOperand_AndCopies()
        {
            SetupPrivileged();

            const uint sourceOnSegment = TEST_DATA_ADDRESS;          // I3
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;     // I2
            byte[] payload = { 0x11, 0x22, 0x33, 0x44 };

            for (uint i = 0; i < payload.Length; i++)
                mem.WriteMemory(sourceOnSegment + i, payload[i]);

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = (uint)payload.Length;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;                 // physical segment number

            ExecuteInstruction(TEST_CODE_ADDRESS);

            for (uint i = 0; i < payload.Length; i++)
            {
                Assert.That(mem.ReadMemory(destOnDomain + i), Is.EqualTo(payload[i]),
                    $"RPHS must copy byte {i} from [I4,I3) to the domain. If nothing was copied "
                    + "the operand-count guard rejected the instruction again.");
            }
        }

        /// <summary>
        /// I1, I2 and I3 must be counted down / advanced, and Z set, exactly as section 16.31
        /// specifies. A completed move leaves I1 = 0 and Z = 1.
        /// </summary>
        [Test]
        public void Rphs_UpdatesIndexRegistersAndSetsZ_OnCompletion()
        {
            SetupPrivileged();

            const uint sourceOnSegment = TEST_DATA_ADDRESS;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;
            const uint count = 8;

            for (uint i = 0; i < count; i++)
                mem.WriteMemory(sourceOnSegment + i, (byte)(0xA0 + i));

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = count;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                Assert.That(regs.I1, Is.EqualTo(0u), "I1 counts down to 0 on a completed move.");
                Assert.That(regs.I2, Is.EqualTo(destOnDomain + count), "I2 advances by the bytes moved.");
                Assert.That(regs.I3, Is.EqualTo(sourceOnSegment + count), "I3 advances by the bytes moved.");
                Assert.That(regs.ST.Z, Is.True, "Z = 1 when no bytes are left.");
            });
        }

        /// <summary>
        /// The page-boundary stop. Starting 4 bytes below a 2048-byte boundary and asking for 64
        /// bytes must move exactly 4 and leave the rest, with Z clear so the caller loops.
        /// <para>
        /// This is the property that makes RPHS a partial move; an implementation that copies
        /// the whole count passes every other test here and still diverges from the hardware the
        /// moment a transfer crosses a page.
        /// </para>
        /// </summary>
        [Test]
        public void Rphs_StopsAtAPageBoundaryOnThePhysicalSegment_AndClearsZ()
        {
            SetupPrivileged();

            const uint pageSize = 2048;                              // PGSHIFT = 11
            const uint boundary = TEST_DATA_ADDRESS + pageSize;      // 0x2000 + 0x800 = 0x2800
            const uint bytesBeforeBoundary = 4;
            const uint sourceOnSegment = boundary - bytesBeforeBoundary;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x4000;
            const uint requested = 64;

            for (uint i = 0; i < requested; i++)
                mem.WriteMemory(sourceOnSegment + i, (byte)(i + 1));

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = requested;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                Assert.That(regs.I1, Is.EqualTo(requested - bytesBeforeBoundary),
                    "Only the bytes up to the page boundary move; the rest stay in I1.");
                Assert.That(regs.I3, Is.EqualTo(boundary),
                    "I3 stops exactly ON the page boundary, ready for the caller to resume.");
                Assert.That(regs.ST.Z, Is.False,
                    "Z = 0 when the move stopped at a page boundary with bytes left.");
            });

            // The byte past the boundary must NOT have been copied.
            Assert.That(mem.ReadMemory(destOnDomain + bytesBeforeBoundary), Is.EqualTo(0),
                "Nothing beyond the page boundary may be transferred.");
        }

        /// <summary>
        /// WPHS is the same move in the opposite direction: domain -> physical segment.
        /// </summary>
        [Test]
        public void Wphs_CopiesFromTheDomainToThePhysicalSegment()
        {
            SetupPrivileged();

            const uint sourceOnDomain = TEST_DATA_ADDRESS;           // I2
            const uint destOnSegment = TEST_DATA_ADDRESS + 0x400;    // I3
            byte[] payload = { 0xDE, 0xAD, 0xBE, 0xEF };

            for (uint i = 0; i < payload.Length; i++)
                mem.WriteMemory(sourceOnDomain + i, payload[i]);

            AssembleAndLoad("WPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = (uint)payload.Length;
            regs.I2 = sourceOnDomain;
            regs.I3 = destOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                for (uint i = 0; i < payload.Length; i++)
                {
                    Assert.That(mem.ReadMemory(destOnSegment + i), Is.EqualTo(payload[i]),
                        $"WPHS must copy byte {i} from the domain to [I4,I3).");
                }
                Assert.That(regs.I1, Is.EqualTo(0u), "I1 counts down to 0.");
                Assert.That(regs.ST.Z, Is.True, "Z = 1 when no bytes are left.");
            });
        }

        /// <summary>
        /// A zero byte count must move nothing and still report completion - the loop condition
        /// is "while I1 &gt; 0", so an empty move is a completed move.
        /// </summary>
        [Test]
        public void Rphs_WithZeroCount_MovesNothingAndSetsZ()
        {
            SetupPrivileged();

            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = 0;
            regs.I2 = destOnDomain;
            regs.I3 = TEST_DATA_ADDRESS;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                Assert.That(regs.I1, Is.EqualTo(0u), "I1 stays 0.");
                Assert.That(regs.I2, Is.EqualTo(destOnDomain), "I2 must not advance when nothing moves.");
                Assert.That(regs.ST.Z, Is.True, "Z = 1 - no bytes left.");
            });
        }

        // =====================================================================================
        // OPERAND ENCODING - the 2026-08-03 regression
        //
        // Until 2026-08-03 both emulators marked operand 0 of RPHS/WPHS as O_DIR, meaning "four
        // inline literal bytes, no address code". That is wrong: the operand is an ordinary
        // operand. The cost was not a wrong result - it was a wrong LENGTH, so decoding resumed
        // one byte early, INSIDE the operand, and every instruction after it was garbage. That is
        // exactly the SINTRAN swapper's "1 10533B" protect violation.
        //
        // These tests exist because an operand-length bug is SILENT: the instruction itself still
        // does the right thing, and the damage only shows up as a fault somewhere else entirely.
        // =====================================================================================

        /// <summary>
        /// Address code 0o304 = "32-bit absolute address follows". Encoding, byte for byte:
        /// <code>
        ///   377 365   opcode 0xFFF5 (RPHS)                 2 bytes
        ///   304       address code - absolute, 32-bit      1 byte
        ///   xx xx xx xx  the address                       4 bytes
        ///                                                  = 7 bytes total
        /// </code>
        /// This is the exact shape found in the SINTRAN swapper at 0o1000010525. The address code
        /// itself is proven by a sibling instruction in the same routine that the ND-500
        /// disassembler already decodes correctly:
        /// <code>
        ///   1000010477: 104 304 010 002 075 154   w test $1000436554
        /// </code>
        /// where 0x08023D6C written in octal IS 0o1000436554.
        /// <para>
        /// REGRESSION GUARD: with O_DIR set the length is 6, not 7. Assert on the length, because
        /// that single byte is the whole defect.
        /// </para>
        /// </summary>
        [Test]
        public void Rphs_WithAbsoluteAddressOperand_IsSevenBytesLong()
        {
            SetupPrivileged();

            const uint domainNumberCell = TEST_DATA_ADDRESS + 0x100;   // where the operand points
            const uint sourceOnSegment = TEST_DATA_ADDRESS;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;

            // The domain number lives IN MEMORY - that is the point of a non-direct operand.
            WriteWord(domainNumberCell, regs.CED);

            mem.WriteMemory(sourceOnSegment, 0x5A);

            WriteInstruction(TEST_CODE_ADDRESS, new byte[]
            {
                0xFF, 0xF5,                                            // opcode - RPHS
                0xC4,                                                  // 0o304 - absolute, 32-bit
                (byte)(domainNumberCell >> 24), (byte)(domainNumberCell >> 16),
                (byte)(domainNumberCell >> 8),  (byte)(domainNumberCell & 0xFF) // the address, big-endian
            });

            regs.I1 = 1;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                AssertPCAdvanced(TEST_CODE_ADDRESS, 7);
                Assert.That(mem.ReadMemory(destOnDomain), Is.EqualTo(0x5A),
                    "The move must still happen - a length bug does not stop the instruction "
                    + "working, which is precisely why it went unnoticed for so long.");
            });
        }

        /// <summary>
        /// WPHS carries the identical encoding, and was fixed in the same change. Testing only
        /// RPHS would leave half the defect live.
        /// </summary>
        [Test]
        public void Wphs_WithAbsoluteAddressOperand_IsSevenBytesLong()
        {
            SetupPrivileged();

            const uint domainNumberCell = TEST_DATA_ADDRESS + 0x100;
            const uint sourceOnDomain = TEST_DATA_ADDRESS;
            const uint destOnSegment = TEST_DATA_ADDRESS + 0x400;

            WriteWord(domainNumberCell, regs.CED);
            mem.WriteMemory(sourceOnDomain, 0xA5);

            WriteInstruction(TEST_CODE_ADDRESS, new byte[]
            {
                0xFF, 0xF4,                                            // opcode - WPHS
                0xC4,                                                  // 0o304 - absolute, 32-bit
                (byte)(domainNumberCell >> 24), (byte)(domainNumberCell >> 16),
                (byte)(domainNumberCell >> 8),  (byte)(domainNumberCell & 0xFF)
            });

            regs.I1 = 1;
            regs.I2 = sourceOnDomain;
            regs.I3 = destOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                AssertPCAdvanced(TEST_CODE_ADDRESS, 7);
                Assert.That(mem.ReadMemory(destOnSegment), Is.EqualTo(0xA5),
                    "The move must still happen.");
            });
        }

        /// <summary>
        /// The decisive test: the instruction AFTER the RPHS must be reached, and must be the one
        /// that was actually assembled there.
        /// <para>
        /// This reproduces the swapper's byte layout directly. In the real image:
        /// </para>
        /// <code>
        ///   1000010525: 377 365 304 010 001 115 054   rphs &lt;abs&gt;
        ///   1000010534: 300 057                       go $57
        /// </code>
        /// With the O_DIR bug, decoding resumed at 0o10533 - one byte INSIDE the operand - and the
        /// "next instruction" was two operand bytes reinterpreted as an opcode. Here the follower
        /// is a second RPHS with a distinctive register effect, so landing anywhere but on it
        /// leaves an observable difference rather than a silent one.
        /// </summary>
        [Test]
        public void Rphs_DecodingResumesOnTheNextInstruction_NotInsideTheOperand()
        {
            SetupPrivileged();

            const uint domainNumberCell = TEST_DATA_ADDRESS + 0x100;
            const uint sourceOnSegment = TEST_DATA_ADDRESS;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;
            const uint followerAddress = TEST_CODE_ADDRESS + 7;

            WriteWord(domainNumberCell, regs.CED);
            mem.WriteMemory(sourceOnSegment, 0x11);
            mem.WriteMemory(sourceOnSegment + 1, 0x22);

            WriteInstruction(TEST_CODE_ADDRESS, new byte[]
            {
                0xFF, 0xF5, 0xC4,
                (byte)(domainNumberCell >> 24), (byte)(domainNumberCell >> 16),
                (byte)(domainNumberCell >> 8),  (byte)(domainNumberCell & 0xFF)
            });

            // The follower, at +7. Same encoding, so it is 7 bytes too.
            WriteInstruction(followerAddress, new byte[]
            {
                0xFF, 0xF5, 0xC4,
                (byte)(domainNumberCell >> 24), (byte)(domainNumberCell >> 16),
                (byte)(domainNumberCell >> 8),  (byte)(domainNumberCell & 0xFF)
            });

            regs.I1 = 2;                 // one byte for each of the two instructions
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            // First instruction.
            ExecuteInstruction(TEST_CODE_ADDRESS);
            Assert.That(regs.PC, Is.EqualTo(followerAddress),
                "The first RPHS must leave PC on the follower, not inside its own operand.");

            // Second instruction - reached only if the first one's length was right.
            ExecuteInstruction(regs.PC);

            Assert.Multiple(() =>
            {
                AssertPCAdvanced(followerAddress, 7);
                Assert.That(mem.ReadMemory(destOnDomain), Is.EqualTo(0x11),
                    "First RPHS moved its byte.");
                Assert.That(mem.ReadMemory(destOnDomain + 1), Is.EqualTo(0x22),
                    "Second RPHS moved its byte - so the follower really did execute as an RPHS.");
                Assert.That(regs.I1, Is.EqualTo(0u), "Both bytes accounted for.");
            });
        }

        /// <summary>
        /// A short local operand (b.NN) is a single byte, so the whole instruction is 3 bytes.
        /// Testing a second address code proves the fix restored normal operand decoding rather
        /// than swapping one hard-coded length for another.
        /// <para>
        /// 0o105 = mode 01 (B-relative), displacement 5 WORDS = 20 bytes = 0o24, i.e. b.24 - the
        /// same encoding the swapper uses two instructions before the RPHS.
        /// </para>
        /// </summary>
        [Test]
        public void Rphs_WithLocalOperand_IsThreeBytesLong()
        {
            SetupPrivileged();

            const uint frameBase = TEST_DATA_ADDRESS + 0x800;
            const uint sourceOnSegment = TEST_DATA_ADDRESS;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;

            regs.B = frameBase;
            WriteWord(frameBase + 0x14, regs.CED);      // b.24 octal = 20 decimal = 0x14
            mem.WriteMemory(sourceOnSegment, 0x77);

            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0xFF, 0xF5, 0x45 });  // 0x45 = 0o105

            regs.I1 = 1;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                AssertPCAdvanced(TEST_CODE_ADDRESS, 3);
                Assert.That(mem.ReadMemory(destOnDomain), Is.EqualTo(0x77));
            });
        }

        /// <summary>
        /// NEGATIVE / TABLE GUARD. The defect lived in the instruction table, not in the handler,
        /// so guard the table directly: neither RPHS nor WPHS may flag any operand as direct.
        /// <para>
        /// This is the cheapest possible regression detector - it fails the moment someone
        /// regenerates the tables from a stale instructions.json. There are four copies of that
        /// file in the two repositories and all four had to be corrected; a single missed one
        /// brings the swapper trap straight back.
        /// </para>
        /// </summary>
        [Test]
        public void RphsAndWphs_MustNotFlagAnyOperandAsDirect()
        {
            const ushort RPHS_OPCODE = 0xFFF5;
            const ushort WPHS_OPCODE = 0xFFF4;

            Assert.Multiple(() =>
            {
                Assert.That(cpu.instructionset.InstructionDictionary.ContainsKey(RPHS_OPCODE), Is.True,
                    "RPHS (0xFFF5) must be in the instruction table.");
                Assert.That(cpu.instructionset.InstructionDictionary.ContainsKey(WPHS_OPCODE), Is.True,
                    "WPHS (0xFFF4) must be in the instruction table.");

                Assert.That(cpu.instructionset.InstructionDictionary[RPHS_OPCODE].DirectOperandMask,
                    Is.EqualTo((byte)0),
                    "RPHS operand 0 is an ORDINARY operand (an address code plus whatever it "
                    + "needs), not four inline literal bytes. Setting O_DIR here makes the "
                    + "instruction 6 bytes instead of 7, so decoding resumes inside the operand - "
                    + "the SINTRAN swapper's '1 10533B' protect violation.");
                Assert.That(cpu.instructionset.InstructionDictionary[WPHS_OPCODE].DirectOperandMask,
                    Is.EqualTo((byte)0),
                    "WPHS carries the identical encoding - see the RPHS message.");
            });
        }

        // =====================================================================================
        // EDGE CASES around the page-boundary stop
        // =====================================================================================

        /// <summary>
        /// The two stop conditions can coincide: a move that ends EXACTLY on a page boundary has
        /// no bytes left, so it completed. Z must be 1.
        /// <para>
        /// This is the case that separates "stop when I1 = 0" from "stop at a boundary". An
        /// implementation that checks the boundary first, or that checks it after the last byte,
        /// reports a false partial move here and the caller loops forever on a transfer that is
        /// already finished.
        /// </para>
        /// </summary>
        [Test]
        public void Rphs_EndingExactlyOnAPageBoundary_CountsAsComplete()
        {
            SetupPrivileged();

            const uint pageSize = 2048;
            const uint boundary = TEST_DATA_ADDRESS + pageSize;
            const uint count = 8;
            const uint sourceOnSegment = boundary - count;      // ends exactly ON the boundary
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x4000;

            for (uint i = 0; i < count; i++)
                mem.WriteMemory(sourceOnSegment + i, (byte)(0xC0 + i));

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = count;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                for (uint i = 0; i < count; i++)
                {
                    Assert.That(mem.ReadMemory(destOnDomain + i), Is.EqualTo((byte)(0xC0 + i)),
                        $"Byte {i} must move - the boundary is the END of this transfer, not a stop.");
                }
                Assert.That(regs.I1, Is.EqualTo(0u), "No bytes left.");
                Assert.That(regs.I3, Is.EqualTo(boundary), "I3 lands on the boundary.");
                Assert.That(regs.ST.Z, Is.True,
                    "Z = 1: no bytes left wins over 'a boundary was reached'. Reporting a partial "
                    + "move here makes the caller loop on a finished transfer.");
            });
        }

        /// <summary>
        /// Starting ON a boundary must transfer the page that begins there, not stop immediately.
        /// <para>
        /// The boundary check only applies AFTER at least one byte has moved - otherwise a caller
        /// resuming a partial move (I3 left sitting exactly on a boundary by the previous
        /// execution) would make no progress and hang.
        /// </para>
        /// </summary>
        [Test]
        public void Rphs_StartingOnAPageBoundary_StillTransfers()
        {
            SetupPrivileged();

            const uint pageSize = 2048;
            const uint sourceOnSegment = TEST_DATA_ADDRESS + pageSize;   // exactly on a boundary
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x4000;
            const uint count = 4;

            for (uint i = 0; i < count; i++)
                mem.WriteMemory(sourceOnSegment + i, (byte)(0x40 + i));

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = count;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                Assert.That(regs.I1, Is.EqualTo(0u),
                    "An I3 already on a boundary must not stop the move dead - that is how a "
                    + "resumed partial transfer makes progress.");
                Assert.That(mem.ReadMemory(destOnDomain), Is.EqualTo(0x40));
                Assert.That(regs.ST.Z, Is.True);
            });
        }

        /// <summary>
        /// The partial move is meant to be RESUMED. Two executions of the same instruction, with
        /// the registers left exactly as the first one wrote them, must complete a transfer that
        /// crosses one page boundary - and must not move a byte twice or skip one.
        /// <para>
        /// This is the loop the SINTRAN swapper actually runs, so it is the behaviour that
        /// matters most; the single-execution tests above only cover one half of it each.
        /// </para>
        /// </summary>
        [Test]
        public void Rphs_ResumingAfterAPageBoundary_CompletesTheTransferExactlyOnce()
        {
            SetupPrivileged();

            const uint pageSize = 2048;
            const uint boundary = TEST_DATA_ADDRESS + pageSize;
            const uint before = 6;
            const uint after = 10;
            const uint total = before + after;
            const uint sourceOnSegment = boundary - before;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x4000;

            for (uint i = 0; i < total; i++)
                mem.WriteMemory(sourceOnSegment + i, (byte)(0x80 + i));

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = total;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            // First execution - stops at the boundary.
            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                Assert.That(regs.I1, Is.EqualTo(after), "First pass moves only up to the boundary.");
                Assert.That(regs.ST.Z, Is.False, "Z = 0 - bytes still left.");
            });

            // Second execution - the registers carry the resume state, untouched.
            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                Assert.That(regs.I1, Is.EqualTo(0u), "Second pass finishes the transfer.");
                Assert.That(regs.ST.Z, Is.True, "Z = 1 - complete.");
                Assert.That(regs.I2, Is.EqualTo(destOnDomain + total), "I2 advanced by the total.");
                Assert.That(regs.I3, Is.EqualTo(sourceOnSegment + total), "I3 advanced by the total.");

                for (uint i = 0; i < total; i++)
                {
                    Assert.That(mem.ReadMemory(destOnDomain + i), Is.EqualTo((byte)(0x80 + i)),
                        $"Byte {i} must appear exactly once and in order across the two passes.");
                }
                Assert.That(mem.ReadMemory(destOnDomain + total), Is.EqualTo(0),
                    "Nothing past the requested count may be written.");
            });
        }

        /// <summary>
        /// A single byte - the smallest move that does anything. Guards against an off-by-one in
        /// the loop condition, which the multi-byte tests would not distinguish from correct.
        /// </summary>
        [Test]
        public void Rphs_WithSingleByte_MovesExactlyOne()
        {
            SetupPrivileged();

            const uint sourceOnSegment = TEST_DATA_ADDRESS;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;

            mem.WriteMemory(sourceOnSegment, 0x3C);
            mem.WriteMemory(sourceOnSegment + 1, 0xFF);   // must NOT be copied

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = 1;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                Assert.That(mem.ReadMemory(destOnDomain), Is.EqualTo(0x3C));
                Assert.That(mem.ReadMemory(destOnDomain + 1), Is.EqualTo(0),
                    "Exactly one byte - not two.");
                Assert.That(regs.I1, Is.EqualTo(0u));
                Assert.That(regs.ST.Z, Is.True);
            });
        }

        /// <summary>
        /// WPHS must stop at a page boundary on the PHYSICAL SEGMENT (I3, the destination side),
        /// not on the domain address (I2). The two sides advance together, so a test that only
        /// checks "some bytes stopped" cannot tell which register drove the stop.
        /// <para>
        /// Here I2 is deliberately far from any boundary while I3 sits just below one: if the
        /// implementation watched the domain side instead, the whole 64 bytes would move.
        /// </para>
        /// </summary>
        [Test]
        public void Wphs_StopsOnThePhysicalSegmentBoundary_NotTheDomainAddress()
        {
            SetupPrivileged();

            const uint pageSize = 2048;
            const uint boundary = TEST_DATA_ADDRESS + pageSize;
            const uint bytesBeforeBoundary = 4;
            const uint destOnSegment = boundary - bytesBeforeBoundary;   // I3 - near a boundary
            const uint sourceOnDomain = TEST_DATA_ADDRESS + 0x4100;      // I2 - nowhere near one
            const uint requested = 64;

            for (uint i = 0; i < requested; i++)
                mem.WriteMemory(sourceOnDomain + i, (byte)(i + 1));

            AssembleAndLoad("WPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = requested;
            regs.I2 = sourceOnDomain;
            regs.I3 = destOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                Assert.That(regs.I1, Is.EqualTo(requested - bytesBeforeBoundary),
                    "The stop must be driven by I3 (the physical segment), not I2.");
                Assert.That(regs.I3, Is.EqualTo(boundary), "I3 stops on the boundary.");
                Assert.That(regs.ST.Z, Is.False, "Z = 0 - bytes still left.");
                Assert.That(mem.ReadMemory(boundary), Is.EqualTo(0),
                    "Nothing past the boundary may be written.");
            });
        }

        // =====================================================================================
        // NEGATIVE TESTS - what must NOT happen
        // =====================================================================================

        /// <summary>
        /// Both instructions are privileged. Executed without PIA they must trap and move nothing.
        /// <para>
        /// A privilege check that traps but copies anyway is worse than no check at all: it leaks
        /// physical memory to an unprivileged domain while looking correct in the trap log.
        /// </para>
        /// </summary>
        [Test]
        public void Rphs_WithoutPrivilege_TrapsAndMovesNothing()
        {
            regs.ST.PIA = false;                    // deliberately NOT privileged

            const uint sourceOnSegment = TEST_DATA_ADDRESS;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;

            mem.WriteMemory(sourceOnSegment, 0x99);

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = 4;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            // No trap handler is installed on a bare test CPU, so a fatal trap leaves RaiseTrap by
            // throwing. Asserting the throw is what proves the privilege check actually FIRED,
            // rather than the instruction quietly doing nothing for some unrelated reason.
            Assert.Catch<CPUException>(() => ExecuteInstruction(TEST_CODE_ADDRESS),
                "An unprivileged RPHS must raise a trap.");

            Assert.Multiple(() =>
            {
                Assert.That(mem.ReadMemory(destOnDomain), Is.EqualTo(0),
                    "An unprivileged RPHS must not transfer a single byte.");
                Assert.That(regs.I1, Is.EqualTo(4u),
                    "The registers must be left untouched - nothing was moved, so nothing counts down.");
            });
        }

        /// <summary>
        /// The same rule for WPHS, which writes INTO a physical segment - the more dangerous
        /// direction of the two.
        /// </summary>
        [Test]
        public void Wphs_WithoutPrivilege_TrapsAndWritesNothing()
        {
            regs.ST.PIA = false;

            const uint sourceOnDomain = TEST_DATA_ADDRESS;
            const uint destOnSegment = TEST_DATA_ADDRESS + 0x400;

            mem.WriteMemory(sourceOnDomain, 0x66);

            AssembleAndLoad("WPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = 4;
            regs.I2 = sourceOnDomain;
            regs.I3 = destOnSegment;
            regs.I4 = 0;

            Assert.Catch<CPUException>(() => ExecuteInstruction(TEST_CODE_ADDRESS),
                "An unprivileged WPHS must raise a trap.");

            Assert.Multiple(() =>
            {
                Assert.That(mem.ReadMemory(destOnSegment), Is.EqualTo(0),
                    "An unprivileged WPHS must not write into a physical segment.");
                Assert.That(regs.I1, Is.EqualTo(4u), "Registers untouched.");
            });
        }

        /// <summary>
        /// A move must not run past its count into the next page even when there is plenty of room
        /// - i.e. the boundary stop must not become an excuse to transfer more than I1 asked for.
        /// </summary>
        [Test]
        public void Rphs_MustNotMoveMoreBytesThanRequested()
        {
            SetupPrivileged();

            const uint sourceOnSegment = TEST_DATA_ADDRESS;
            const uint destOnDomain = TEST_DATA_ADDRESS + 0x400;
            const uint requested = 3;

            for (uint i = 0; i < 16; i++)
                mem.WriteMemory(sourceOnSegment + i, (byte)(0xE0 + i));

            AssembleAndLoad("RPHS $0", TEST_CODE_ADDRESS);

            regs.I1 = requested;
            regs.I2 = destOnDomain;
            regs.I3 = sourceOnSegment;
            regs.I4 = 0;

            ExecuteInstruction(TEST_CODE_ADDRESS);

            Assert.Multiple(() =>
            {
                for (uint i = 0; i < requested; i++)
                    Assert.That(mem.ReadMemory(destOnDomain + i), Is.EqualTo((byte)(0xE0 + i)));

                Assert.That(mem.ReadMemory(destOnDomain + requested), Is.EqualTo(0),
                    "Byte 4 was never requested and must not appear.");
                Assert.That(regs.I3, Is.EqualTo(sourceOnSegment + requested),
                    "I3 advanced by exactly the requested count.");
            });
        }
    }
}
