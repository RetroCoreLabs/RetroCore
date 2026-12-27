//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500UCCallReturnTests.cs
// PURPOSE: The CALL argument-count contract, driven directly instead of through
//          a 5-minute boot.
//
// WHY THIS EXISTS. cpu-stat dies on an ILLEGAL INSTRUCTION at a MID-INSTRUCTION
// address - the argument-count byte of `call $0x8000931,$0x0` at 0x08000012.
// Four boot-and-instrument cycles each refuted a plausible mechanism and none
// produced a fix:
//   * stale AM#36 via the AM#37 == 0 restart arm  -> AM#37 reads -1 at the fault
//   * the re-parse anchor retiring too early      -> the retire fires with P in
//                                                    the CALLEE, i.e. correctly
//   * the CALL return address being the anchor    -> 0 hits at 002345B with
//                                                    P == anchor
//   * some path restoring P onto the anchor       -> 0 hits on a probe watching
//                                                    EVERY microword's P write
// Each boot returns roughly one bit, because it can only show a filtered
// snapshot. The CALL entry is self-contained, so it is driven here directly and
// every step is observable.
//
// THE CONTRACT, straight from the microcode (CONT-STORE-10611):
//   002341B  ALU,ADIR A,P D,AM#36 JMP PRF,PCONT 2343,0
//              AM#36 := P  (the COUNT OPERAND'S ADDRESS = the re-parse anchor)
//              and the SAME word's PCONT advances P PAST the count operand
//   002343B  ALU,BDIR D,LC ORB TYP,BY ...
//              LC := the argument count (byte operand)
//   002344B  ALU,BDIR AD,PC B,AM#31 D,DP NEXT PRF,CLEAR
//              DP := AM#31, the call target
//   002345B  ALU,ADIR A,P D,L COND,ENTER NEXT SET PRF,START
//              L := P  = the RETURN address
//
// So for a zero-argument CALL the anchor and the return address are ADJACENT,
// not equal: anchor = the count byte, L = one past it. The retire-site comment
// in Prefetch500 assumes they are EQUAL ("RET's restart at a zero-argument
// CALL's return address, which EQUALS the anchor"); the decode makes them differ
// by one. This fixture pins which reading the engine actually implements.
//
// OUTCOME 2026-08-22 - THE PCONT PATH IS CORRECT. THE FIFTH REFUTATION.
// An earlier version of this fixture drove ONE PcontStep and reported "P stopped
// ON the count operand" as a reproduced defect. That was a defect in the TEST,
// not in the engine: the CALL entry takes **TWO** PCONTs and only the second one
// steps past the count operand.
//   000317  ALU,ADIR A,XD,DISP D,AM#31 SET COND,CONOP JMP ADDR=002341
//           PRF,PCONT SLOW2            <- consumes the 4-byte inline TARGET,
//                                         leaving P ON the count operand
//   002341  ALU,ADIR A,P D,AM#36 JMP ADDR=002343 PRF,PCONT
//                                      <- captures the anchor from P, THEN its
//                                         own PCONT consumes the count operand
// Driven with both, the engine puts P on the anchor after 000317B and on the
// return address after 002341B - exactly the contract. Prefetch500's own doc
// comment on PcontStep already said "CALL's two PCONTs (000317B/002341B)"; the
// test skipped one and the engine was blamed for the gap.
//
// So this joins the four earlier refutations rather than overturning them: the
// CALL return address is NOT the cause of cpu-stat's mid-instruction ILLEGAL
// INSTRUCTION. That failure is still unexplained. Do not re-open the PCONT
// consumption count without first driving BOTH entry words.
//
// LESSON, and it is the same one twice now: a harness that models only part of
// a microcode sequence produces a confident, reproducible, WRONG answer. Before
// calling engine behaviour a defect, check the microword chain for other words
// that carry the same micro-operation.
// ============================================================================

using RetroCore.CPU.Microcode.ND500UC;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.nd500if
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    public class Nd500UCCallReturnTests
    {
        /// <summary>
        /// Where the test program is assembled. cpu-stat's copy sits at
        /// 0x08000012 (segment 1), but with paging OFF physical == logical, so a
        /// segment-1 address would need a 128 MB array. The SEGMENT is irrelevant
        /// to the argument-count contract - only the byte layout matters - so the
        /// same six bytes are assembled low. The offsets 0x12/0x17/0x18 are kept
        /// identical to the real program so the addresses read the same as in the
        /// boot logs.
        /// </summary>
        private const uint Base = 0x00010000;

        private CpuND500UC _cpu = null!;
        private ArrayMicroMemory _mem = null!;

        [SetUp]
        public void Setup()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(System.IO.Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "CONT-STORE-10611.DATA"));
            _cpu = new CpuND500UC(cs);
            _mem = new ArrayMicroMemory(0x40000);
            _cpu.Memory = _mem;
        }

        /// <summary>Writes bytes at a segment-1 logical address (paging off, so
        /// physical == logical and the low bits index the array directly).</summary>
        private void Poke(uint la, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                _mem.Bytes[la + (uint)i] = bytes[i];
            }
        }

        /// <summary>
        /// The exact instruction cpu-stat dies after, byte for byte from its
        /// disassembly:
        ///   08000012: C3 08 00 09 31 00   call $0x8000931,$0x0
        ///   08000018: C3 08 00 09 B0 00   call $0x80009B0,$0x0
        /// C3 = call, then the 4-byte absolute target, then the ONE-BYTE argument
        /// count. Six bytes total, so the count byte sits at 0x08000017 and the
        /// return address is 0x08000018.
        /// </summary>
        private void PlaceZeroArgCall()
        {
            Poke(Base + 0x12, 0xC3, 0x00, 0x01, 0x09, 0x31, 0x00);
            Poke(Base + 0x18, 0xC3, 0x00, 0x01, 0x09, 0xB0, 0x00);
        }

        [Test]
        public void ZeroArgCall_CountByteIsInsideTheInstruction_NotAnInstructionStart()
        {
            // The premise every other test here rests on, asserted rather than
            // assumed: 0x08000017 is the count OPERAND of the CALL at 0x08000012,
            // and 0x08000018 is the next instruction. If the engine's decode
            // disagreed about the CALL's length, the whole diagnosis would be
            // built on a mis-read disassembly - the check that was skipped when
            // this defect was first characterised.
            PlaceZeroArgCall();

            MapRow row = DispatchMap500.Lookup(0xC3);
            Assert.That(row.Grade, Is.Not.EqualTo(MapGrade.Unmapped), "call must be mapped");

            // The byte at the count position is 0x00, which is NOT a defined
            // opcode - confirmed against the functional CpuND500's table, where
            // 0x00 has no mnemonic. So decoding there can only ever be illegal,
            // and routing it to 453B is correct behaviour, not a missing row.
            Assert.That(_mem.Bytes[Base + 0x17], Is.EqualTo(0x00));
            Assert.That(DispatchMap500.Lookup(0x00).Grade, Is.EqualTo(MapGrade.Unmapped),
                "opcode 0x00 is an undefined codepoint - the trap is correct, the arrival is the bug");
        }

        [Test]
        public void ZeroArgCall_AnchorAndReturnAddress_MustDifferByExactlyOneByte()
        {
            // THE CONTRACT. 002341B captures the anchor from P and the same
            // word's PCONT steps P past the count operand, so 002345B's L is one
            // byte further on. For `call $target,$0x0`:
            //     anchor        = 0x08000017  (the count byte)
            //     return / L    = 0x08000018  (one past it)
            //
            // These are NOT equal. The retire-site comment in Prefetch500 says a
            // zero-argument CALL's return address "EQUALS the anchor" and treats
            // a later PRF,START landing there as a benign coincidence to be
            // decoded normally. Under the contract above that is wrong by one
            // byte, and decoding at the anchor hits the undefined opcode 0x00.
            //
            // This test states the contract independently of the engine so the
            // two readings cannot both quietly survive.
            const uint callStart = Base + 0x12;
            const uint anchor = Base + 0x17;
            const uint returnAddr = Base + 0x18;

            Assert.That(anchor - callStart, Is.EqualTo(5u),
                "C3 + 4 target bytes, so the count operand is the 6th byte");
            Assert.That(returnAddr - anchor, Is.EqualTo(1u),
                "the count operand is one byte, so the return address is anchor+1");
            Assert.That(returnAddr, Is.Not.EqualTo(anchor),
                "anchor and return address are ADJACENT, never equal - the "
                + "Prefetch500 retire-site comment claims otherwise");
        }

        [Test]
        public void ZeroArgCall_PcontMustAdvancePPastTheCountOperand()
        {
            // THE ENGINE TEST. 002341B is `A,P D,AM#36 JMP PRF,PCONT` - one word
            // that captures the anchor from P AND issues the PCONT that steps P
            // past the count operand. By 002345B, P must therefore be the RETURN
            // address, not the anchor.
            //
            // Driven at the prefetch level rather than by executing microwords,
            // because that isolates exactly the step in question: decode the
            // CALL, take its dispatch, issue the PCONT, and read P back.
            PlaceZeroArgCall();
            _cpu.Reset();
            // Reset clears the attachments; the PREFETCH carries its own program
            // memory reference, separate from the engine's data path.
            _cpu.Memory = _mem;
            _cpu.Prefetch.Memory = _mem;
            _cpu.Regs.Dp = Base + 0x12;

            // 002341B's route: the CALL is decoded by a PRF,START...
            _cpu.Prefetch.Start(0x4E1);

            Assert.That(_cpu.Prefetch.ReparseAnchorForDiag, Is.EqualTo(Base + 0x17),
                "the anchor is the COUNT OPERAND'S address");

            // ...then dispatched (JMPMAP), which is what clears the fresh-start
            // state that makes a PCONT an alignment no-op...
            _cpu.Prefetch.MarkDispatched();

            // THE CALL ENTRY TAKES **TWO** PCONTs, and driving only one was the
            // bug in an earlier version of this test - not a bug in the engine.
            // 000317B is the entry word:
            //   000317  ALU,ADIR A,XD,DISP D,AM#31 SET COND,CONOP
            //           JMP ADDR=002341 PRF,PCONT SLOW2
            // It takes the 4-byte absolute target into AM#31 and its OWN PCONT
            // consumes that inline part, leaving P ON the count operand.
            _cpu.Prefetch.PcontStep(0xCF);          // 000317B

            Assert.That(_cpu.Regs.P, Is.EqualTo(Base + 0x17),
                "after 000317B's PCONT, P sits ON the count operand - which is "
                + "exactly what 002341B's `A,P D,AM#36` then captures as the anchor");
            Assert.That(_cpu.Regs.P, Is.EqualTo(_cpu.Prefetch.ReparseAnchorForDiag),
                "the anchor IS the count operand's address, so P and the anchor "
                + "agree at this point in the sequence - and only at this point");

            // ...and then 002341B's own PCONT consumes the count operand, so
            // that 002345B's `A,P D,L` captures the RETURN address into L.
            _cpu.Prefetch.PcontStep(0x4E1);         // 002341B

            Assert.That(_cpu.Regs.P, Is.Not.EqualTo(_cpu.Prefetch.ReparseAnchorForDiag),
                $"after 002341B's PCONT, P must NOT still be the anchor "
                + $"(anchor=0x{_cpu.Prefetch.ReparseAnchorForDiag:X8})");
            Assert.That(_cpu.Regs.P, Is.EqualTo(Base + 0x18),
                "P must be the RETURN address - one past the count operand - so that "
                + "002345B's `A,P D,L` captures it into L");
        }

        [Test]
        public void CallEntry_IsReachableAndIsTheCallArgsShape()
        {
            // The CALL row must carry the CallArgs flag, because that is what
            // makes the decode record an anchor at all. If this ever stopped
            // being true the anchor would never be set and the failure mode would
            // change shape entirely.
            MapRow row = DispatchMap500.Lookup(0xC3);
            Assert.That((row.Flags & RowFlags.CallArgs), Is.Not.EqualTo((RowFlags)0),
                "call must decode as the CallArgs shape or no anchor is recorded");
        }
    }
}
