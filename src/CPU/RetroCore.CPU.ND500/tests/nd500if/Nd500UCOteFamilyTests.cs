//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500UCOteFamilyTests.cs
// PURPOSE: The trap-enable register family's WRITE path - measured directly,
//          not reasoned about.
//
// WHY THIS EXISTS. Measured on the functional lane 2026-08-22, cpu-stat runs
// these five instructions in the 11 immediately before the CALL at 0x08000012
// that the microword engine dies inside:
//     080047A9 FDC5  ote1=:      080047B5 FDC6  ote2=:
//     080047B2 FDBB  ote1:=      080047BE FDBC  ote2:=
//     0800471A FD3B  l:=
// It is installing its OWN TRAP HANDLER. Five separate hypotheses aimed at the
// CALL decode itself have been refuted; this is the code that runs just before
// it, and it has a documented history of silent corruption.
//
// WHAT THE MICROCODE DOES (read end to end from CONT-STORE-10611, not sampled).
// Entry 000500B (ote1=:) jumps to 012461B, one of an EIGHT-WAY FAN-IN at
// 012455B-012464B. Each word loads one process-control-block offset and jumps
// to a SHARED body:
//     012461 -> 164 = ote1     012463 -> 204 = mte1
//     012462 -> 170 = ote2     012464 -> 210 = mte2
//     012455 -> 174 = cte1     012457 -> 214 = temm1
//     012456 -> 200 = cte2     012460 -> 220 = temm2
// (That is exactly the NDIX machine/pcb.h group order - independent
// confirmation of those offsets FROM THE MICROCODE rather than from a header.)
//
//     012465  ALU,ADIR A,XD,MMOD D,AL#27 JSR ADDR=007604 SLOW2
//     012466  ALU,ADIR A,AM#10 D,AM#22 JSR ADDR=011527
//     012467  ALU,ADIR A,AM#20 D,AM#27 JSR ADDR=012544
//     012470  ALU,A-1 A,A#0/A,AM#0 PRF,PCONT
//     012471  ALU,ADIR A,AM#27 ORD MEM,WR4 JMP ADDR=000266 W,MEM ST,SAVA
//             PASSAA AA,EA2 AB,IX
//
// THE OBSERVATION: there is NO ORB anywhere in this body - 012471B is ORD. In
// this engine the ORB memory path is what loads the EA latches
// (Prefetch500.cs sets BOTH _regs.Ea1 and _regs.Ea2 = op.Address on an ORB
// memory delivery). With no ORB, this routine loads neither latch itself, so
// the family must rely on the 5018 latching the EA at DECODE. Our decode-time
// latching is documented as EA1 only (INFERRED item 95).
//
// So: if EA2 is not latched at decode, all EIGHT of these instructions write
// through a stale EA2. These tests MEASURE that rather than assert it - the
// prediction is stated in the assertion messages, and whichever way it goes is
// a fact worth having.
// ============================================================================

using RetroCore.CPU.Microcode.ND500UC;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.nd500if
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    public class Nd500UCOteFamilyTests
    {
        /// <summary>Paging is off in this harness, so physical == logical.</summary>
        private const uint Base = 0x00010000;

        /// <summary>Where the local-short operand's B base points.</summary>
        private const uint BReg = Base + 0x200;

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

        private void Poke(uint la, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                _mem.Bytes[la + (uint)i] = bytes[i];
            }
        }

        [Test]
        public void TheEightTrapEnableOpcodes_AllShareOneEntryFanIn()
        {
            // The premise, asserted rather than assumed: ote1=: and ote2=: are
            // mapped and land on ADJACENT entries, which is what a fan-in of
            // consecutive PCB-offset words looks like from the map side.
            MapRow ote1 = DispatchMap500.Lookup(0xFDC5);
            MapRow ote2 = DispatchMap500.Lookup(0xFDC6);

            Assert.That(ote1.Grade, Is.Not.EqualTo(MapGrade.Unmapped), "ote1=: must be mapped");
            Assert.That(ote2.Grade, Is.Not.EqualTo(MapGrade.Unmapped), "ote2=: must be mapped");
            Assert.That(ote2.Entry - ote1.Entry, Is.EqualTo(1),
                $"ote1=: -> {System.Convert.ToString(ote1.Entry, 8)}B and ote2=: -> "
                + $"{System.Convert.ToString(ote2.Entry, 8)}B should be adjacent entries");
        }

        /// <summary>
        /// Runs `ote1=:` with one operand in memory and reads EA2 where 012471B writes through it (PASSAA AA,EA2), and the cell itself.
        /// </summary>
        /// <remarks>
        /// An earlier version read both latches right after the decode, which is when the first fetch unit (Prefetch500) worked out the operand.
        /// The operand comes with the PRF,PCONT of 012470B, one word before 012471B, and that is what the new unit (PrefetchBoard) does.
        /// </remarks>
        [Test]
        public void Ote1Store_WritesThroughEa2_WhichThePcontHasLoaded()
        {
            // FD C5 = ote1=:, then ONE local-short operand byte.
            // Address code 0x40-0x7F: ea = (B) + (code & 0x3F) * 4.
            // 0x44 -> ea = B + 0x10. Three bytes total, which matches the
            // measured length on the functional lane (080047A9 -> 080047AC).
            const byte localShort = 0x44;
            const uint expectedEa = BReg + 0x10;
            const uint enabled = 0x12345678;

            Poke(Base + 0x20, 0xFD, 0xC5, localShort, 0x03);
            Poke(0x74, 0x12, 0x34, 0x56, 0x78);             // OTE1 of process 0, at 164B in its control block
            Assert.That(_cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "the start-up must reach IDLE");
            _cpu.Regs.B = BReg;
            _cpu.Regs.P = Base + 0x20;
            _cpu.Regs.Ea1 = 0;
            _cpu.Regs.Ea2 = 0;
            _cpu.State.Mpc = DispatchEntry;

            Assert.That(_cpu.RunUntil(0x1539, 0x1539, 400), Is.True, "012471B must be reached");
            Assert.That(_cpu.Regs.Ea2, Is.EqualTo(expectedEa), "EA2 must hold the operand's address: 012471B writes through it");

            _cpu.Tick();
            _cpu.Tick();
            Assert.That(_mem.Read(expectedEa, 4), Is.EqualTo(enabled), "OTE1 must be in the operand");
        }
    }
}
