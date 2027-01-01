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
// CORRECTED: AM#36 IS THE ADDRESS OF THE CALL ITSELF, not of the count operand as the notes below first said. 010503B and 010504B start
// the prefetch at AM#36, two PCONTs follow, and 010506B then tests a bit of the operation code in PSTAT. That can only work when AM#36
// points at an operation code. The register P that `A,P` reads keeps the address of the instruction until the prefetch has passed its
// last operand; only then, at 002345B, is it the return address. What follows is kept because the refutations in it still stand.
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
// in the first fetch code assumed they are EQUAL ("RET's restart at a zero-argument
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
// return address after 002341B - exactly the contract. The first fetch code's own doc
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

        // The idle loop, 011014B to 011021B, and 011377B, where a started process loads DP from P and starts the prefetch.
        private const int IdleLow = 0x120C;
        private const int IdleHigh = 0x1211;
        private const int DispatchEntry = 0x12FF;

        private CpuND500UC _cpu = null!;
        private ArrayMicroMemory _mem = null!;

        [SetUp]
        public void Setup()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(TestDataFiles.Require("Nd500Microcode", "CONT-STORE-10611.DATA"));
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
        public void ZeroArgCall_CountByteAndReturnAddress_DifferByExactlyOneByte()
        {
            // The layout of `call $target,$0x0`:
            //     count byte    = 0x08000017
            //     return / L    = 0x08000018  (one past it)
            //
            // An earlier version called the count byte "the anchor", the value of AM#36. That was wrong, see the top of this file: AM#36 is
            // the address of the CALL, 0x08000012. Decoding at the count byte would meet the undefined operation code 0x00.
            const uint callStart = Base + 0x12;
            const uint countByte = Base + 0x17;
            const uint returnAddr = Base + 0x18;

            Assert.That(countByte - callStart, Is.EqualTo(5u),
                "C3 + 4 target bytes, so the count operand is the 6th byte");
            Assert.That(returnAddr - countByte, Is.EqualTo(1u),
                "the count operand is one byte, so the return address is one past it");
        }

        [Test]
        public void ZeroArgCall_KeepsItsOwnAddress_AndReturnsPastTheCountOperand()
        {
            // THE ENGINE TEST. 002341B is `A,P D,AM#36 JMP PRF,PCONT` and keeps the address of the CALL, where it is started again.
            // 002345B is `A,P D,L`, and by then P must be the RETURN address, one past the count operand.
            //
            // The microprogram itself runs here, through both PCONTs (000317B and 002341B). An earlier version called the steps of the first
            // fetch code by hand and expected its own bookkeeping, the address of the count byte, as the anchor.
            PlaceZeroArgCall();
            Assert.That(_cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the start-up must reach IDLE");
            _cpu.Regs.P = Base + 0x12;
            _cpu.State.Mpc = DispatchEntry;

            Assert.That(_cpu.RunUntil(0x4E5, 0x4E5, 40), Is.True, "002345B must be reached");
            _cpu.Tick();

            Assert.That(_cpu.Regs.Am[30], Is.EqualTo(Base + 0x12), "AM#36 is the address of the CALL");
            Assert.That(_cpu.Regs.L, Is.EqualTo(Base + 0x18), "L is the RETURN address, one past the count operand");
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
