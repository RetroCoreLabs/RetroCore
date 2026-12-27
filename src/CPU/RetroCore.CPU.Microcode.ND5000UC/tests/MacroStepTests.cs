//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Phase O2 (ORACLE-VALIDATION-PLAN-2026-07-21.md): CpuND5000UC.StepOneMacroInstruction
    /// advances EXACTLY one macro instruction - the primitive the instruction oracle uses to
    /// compare one instruction's result against the functional ND-500 CPU. Self-contained
    /// (microword CPU only; no CpuND500 dependency).
    /// </summary>
    [TestFixture]
    public class MacroStepTests
    {
        private const int NoopEntry = 130;   // octal 000202 - the lone G,OOPS prologue word
        private const uint Program = 0x5000;

        private static CpuND5000UC CreateRunner()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(256 * 1024);
            cpu.Regs.P = Program;
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

        /// <summary>
        /// A two-instruction stream - <c>1 CLR</c> (0x84, clears X1) then <c>W2 INV</c> (0x99,
        /// complements X2) - is walked one instruction at a time. After the priming call the
        /// first instruction is only FETCHED (nothing executed); the next call retires 1 CLR
        /// (X1 cleared) while W2 INV is provably NOT yet run (X2 unchanged); the following call
        /// retires W2 INV. This proves the step boundary is exactly one macro instruction.
        /// </summary>
        [Test]
        public void StepOneMacroInstruction_RetiresExactlyOneInstruction()
        {
            CpuND5000UC cpu = CreateRunner();
            cpu.Regs.Wrf[0] = 0xAAAA5555;   // X1 (cleared by 1 CLR)
            cpu.Regs.Wrf[1] = 0x0F0F0F0F;   // X2 (complemented by W2 INV)
            cpu.Memory!.Write(Program + 0, 1, 0x84);   // 1 CLR
            cpu.Memory.Write(Program + 1, 1, 0x99);    // W2 INV
            cpu.Memory.Write(Program + 2, 1, 0x03);    // NOOP terminator

            // Priming call: the NoopEntry G,OOPS only FETCHES the first instruction (0x84).
            cpu.StepOneMacroInstruction();
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0xAAAA5555u), "priming step executes no instruction");
            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(0x0F0F0F0Fu), "priming step executes no instruction");

            // Retire instruction 1 (1 CLR): X1 -> 0, X2 must be untouched (instr 2 not run yet).
            cpu.StepOneMacroInstruction();
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(0u), "1 CLR retired: X1 cleared");
            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(0x0F0F0F0Fu),
                "exactly ONE instruction retired: W2 INV has NOT run yet");

            // Retire instruction 2 (W2 INV): X2 -> ~X2.
            cpu.StepOneMacroInstruction();
            Assert.That(cpu.Regs.Wrf[1], Is.EqualTo(0xF0F0F0F0u), "W2 INV retired: X2 complemented");
        }

        /// <summary>
        /// A macro CALL that carries arguments must (1) jump to the subroutine entry point, and
        /// (2) capture each argument's EFFECTIVE ADDRESS (the ND-500 passes addresses, not values)
        /// so the following ENTER writes the count to the frame's N field ([B+16]) and copies the
        /// argument EAs to [B+20 + i*4]. This drives a hand-built
        /// <c>CALL 0x00005040, 2, [abs:W 0x00001111], [abs:W 0x00002222]</c> into an ENTS entry
        /// point and verifies the built frame - the argument-passing path the swapper reaches at
        /// its 4-arg CALL (though there it targets segment 31 = a MON call, handled separately).
        /// Mirrors functional CpuND500 Call.cs (arg EA capture) + Ents.cs steps 8-9. [CALL args 2026-07-24]
        /// </summary>
        [Test]
        public void CallWithArguments_CopiesArgEffectiveAddressesIntoFrame()
        {
            CpuND5000UC cpu = CreateRunner();
            IMicroMemory mem = cpu.Memory!;

            // Caller frame base and its SP field ([oldB+8]) = the new frame base ENTS will allocate.
            const uint callerB = 0x00008000;
            const uint newB    = 0x00008100;
            const uint entry   = 0x00005040; // ENTS entry point (segment 0, NOT a seg-31 MON target)
            const uint eaArg0  = 0x00001111;
            const uint eaArg1  = 0x00002222;
            cpu.Regs.B = callerB;
            mem.Write(callerB + 8, 4, newB);   // SP field -> new frame base

            // CALL stream at Program: opcode, 4-byte direct target, argcount const:S = 2,
            // then two absolute-word (0xC4) argument operands whose EA is the embedded 4-byte value.
            uint p = Program;
            mem.Write(p, 1, 0xC3); p += 1;      // CALL
            mem.Write(p, 4, entry); p += 4;     // operand[0] = bare 4-byte target (DirectMask allow-list)
            mem.Write(p, 1, 0x02); p += 1;      // operand[1] = argcount 2 (const:S, < 0x40)
            mem.Write(p, 1, 0xC4); p += 1;      // arg0 specifier: absolute :W
            mem.Write(p, 4, eaArg0); p += 4;    // arg0 EA
            mem.Write(p, 1, 0xC4); p += 1;      // arg1 specifier: absolute :W
            mem.Write(p, 4, eaArg1); p += 4;    // arg1 EA
            uint returnAddr = p;                // return address = byte after the CALL's arguments
            mem.Write(p, 1, 0x03); p += 1;      // NOOP at the return address (unused by this test)

            // ENTS entry point: ENTS opcode + stack-demand operand (const:S 16), then NOOP.
            mem.Write(entry + 0, 1, 0xB8);      // ENTS
            mem.Write(entry + 1, 1, 0x10);      // stack demand = 16 (const:S)
            mem.Write(entry + 2, 1, 0x03);      // NOOP terminator

            // Prime (fetch CALL), then step until ENTS has built the new frame (B advanced) or a
            // bounded number of steps elapse. ENTS is handled in the fetch phase of a step, so a
            // few steps cover CALL-transfer + ENTS-frame-build; the NOOPs keep the stream valid.
            cpu.StepOneMacroInstruction(); // prime
            for (int i = 0; i < 6 && cpu.Regs.B != newB; i++)
            {
                try { cpu.StepOneMacroInstruction(); }
                catch { break; } // running off the tiny program is fine once the frame is built
            }

            // CALL transferred control and armed the return address in L.
            Assert.That(cpu.Regs.L, Is.EqualTo(returnAddr), "CALL sets L = return address (past the arguments)");
            // ENTS advanced the frame base and consumed the pending-call state.
            Assert.That(cpu.Regs.B, Is.EqualTo(newB), "ENTS advanced B to the new frame");
            Assert.That(cpu.Regs.PendingCallArgCount, Is.EqualTo(0u), "ENTS consumed the pending arg count");
            // The frame carries the argument count and the two argument effective addresses.
            Assert.That(mem.Read(newB + 0, 4), Is.EqualTo(callerB), "PREVB = old base");
            Assert.That(mem.Read(newB + 4, 4), Is.EqualTo(returnAddr), "RETA = return address");
            Assert.That(mem.Read(newB + 16, 4), Is.EqualTo(2u), "N = argument count");
            Assert.That(mem.Read(newB + 20, 4), Is.EqualTo(eaArg0), "arg0 EA copied to [B+20]");
            Assert.That(mem.Read(newB + 24, 4), Is.EqualTo(eaArg1), "arg1 EA copied to [B+24]");
        }

        /// <summary>Recording MonitorCallSink: captures the last MON call and returns a configurable verdict.</summary>
        private sealed class RecordingMonSink : IMonitorCallSink
        {
            public int Calls;
            public ushort MonNumber;
            public uint ArgCount;
            public uint[] ArgAddresses = System.Array.Empty<uint>();
            public uint ReturnAddress;
            public bool Verdict = true; // true = taken to the ND-100 (park)

            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
            {
                Calls++;
                MonNumber = monNumber;
                ArgCount = argCount;
                ArgAddresses = new uint[argCount];
                for (uint i = 0; i < argCount; i++) { ArgAddresses[i] = argAddresses[i]; }
                ReturnAddress = returnAddress;
                return Verdict;
            }
        }

        // Builds a CALL to a segment-31 (SINTRAN MON) target with two arguments at Program.
        private static uint BuildMonCall(IMicroMemory mem, uint monTarget, uint eaArg0, uint eaArg1)
        {
            uint p = Program;
            mem.Write(p, 1, 0xC3); p += 1;      // CALL
            mem.Write(p, 4, monTarget); p += 4; // operand[0] = segment-31 MON target
            mem.Write(p, 1, 0x02); p += 1;      // argcount 2
            mem.Write(p, 1, 0xC4); p += 1; mem.Write(p, 4, eaArg0); p += 4; // arg0 abs:W
            mem.Write(p, 1, 0xC4); p += 1; mem.Write(p, 4, eaArg1); p += 4; // arg1 abs:W
            return p;                            // return address (past the arguments)
        }

        /// <summary>
        /// A macro CALL into segment 31 is a SINTRAN MON call: it must NOT jump but route out through
        /// the MonitorCallSink with the MON number, argument count and argument effective addresses,
        /// set P := L (the resume point past the arguments), and - when the sink takes the call - park
        /// the CPU (State.Stopped). Models the swapper's CALL 0xF80000FF = MON 377B, the swapper
        /// self-announce (0xFF = 255 decimal = 377 OCTAL; it is NOT PIOCM - that is the ND-100's
        /// MON 255B, an unrelated call). [MON label corrected 2026-07-25] The actual
        /// mailbox/ND-100 servicing is the octobus lane's; this asserts the CPU-side seam. [MON seam 2026-07-24]
        /// </summary>
        [Test]
        public void MonCall_RoutesThroughSinkAndParks()
        {
            CpuND5000UC cpu = CreateRunner();
            IMicroMemory mem = cpu.Memory!;
            var sink = new RecordingMonSink();
            cpu.MonitorCallSink = sink;

            const uint monTarget = 0xF80000FF; // segment 31, MON 377B (0xFF = 255 dec = 377 oct)
            const uint eaArg0 = 0x00001111, eaArg1 = 0x00002222;
            uint returnAddr = BuildMonCall(mem, monTarget, eaArg0, eaArg1);

            cpu.StepOneMacroInstruction(); // prime (fetch CALL)
            for (int i = 0; i < 4 && sink.Calls == 0; i++)
            {
                try { cpu.StepOneMacroInstruction(); } catch { break; }
            }

            Assert.That(sink.Calls, Is.EqualTo(1), "MON call routed through the sink exactly once");
            Assert.That(sink.MonNumber, Is.EqualTo((ushort)0xFF), "MON number = low bits of target (255 = 377B)");
            Assert.That(sink.ArgCount, Is.EqualTo(2u), "sink sees the argument count");
            Assert.That(sink.ArgAddresses[0], Is.EqualTo(eaArg0), "sink sees arg0 EA");
            Assert.That(sink.ArgAddresses[1], Is.EqualTo(eaArg1), "sink sees arg1 EA");
            Assert.That(sink.ReturnAddress, Is.EqualTo(returnAddr), "resume point = past the arguments");
            Assert.That(cpu.Regs.P, Is.EqualTo(returnAddr), "P := L (resume point), NOT the seg-31 target");
            Assert.That(cpu.Regs.L, Is.EqualTo(returnAddr), "L = resume point");
            Assert.That(cpu.State.Stopped, Is.Not.EqualTo(0), "a taken MON call parks the CPU");
        }

        /// <summary>
        /// With no MonitorCallSink attached (a standalone run - no ND-100 to service the call), a
        /// segment-31 CALL is an honest halt: it throws rather than silently mis-executing. [MON seam 2026-07-24]
        /// </summary>
        [Test]
        public void MonCall_WithoutSink_Throws()
        {
            CpuND5000UC cpu = CreateRunner();
            IMicroMemory mem = cpu.Memory!;
            // No sink attached.
            BuildMonCall(mem, 0xF80000FF, 0x00001111, 0x00002222);

            cpu.StepOneMacroInstruction(); // prime
            Assert.That(() =>
            {
                for (int i = 0; i < 4; i++) { cpu.StepOneMacroInstruction(); }
            },
            Throws.InvalidOperationException.With.Message.Contains("MonitorCallSink"));
        }

        /// <summary>
        /// The runaway guard fires: an instruction that never reaches a boundary fetch within
        /// the microword budget throws rather than spinning forever (a hung instruction is a
        /// finding for the oracle, not a silent hang).
        /// </summary>
        [Test]
        public void StepOneMacroInstruction_ThrowsOnRunaway()
        {
            CpuND5000UC cpu = CreateRunner();
            cpu.Regs.Wrf[0] = 100;                      // X1 dividend
            cpu.Memory!.Write(Program + 0, 1, 0xE8);    // W1 / n:S -> the non-restoring DIV loop
            cpu.Memory.Write(Program + 1, 1, 0x07);     // divisor 7:S
            cpu.Memory.Write(Program + 2, 1, 0x03);     // NOOP

            cpu.StepOneMacroInstruction();   // prime (fetch the DIV opcode)

            // DIV runs a multi-microword non-restoring loop, so a 1-microword budget cannot
            // retire it -> the runaway guard throws rather than spinning.
            Assert.That(() => cpu.StepOneMacroInstruction(1),
                Throws.InvalidOperationException.With.Message.Contains("did not retire"));
        }
    }
}
