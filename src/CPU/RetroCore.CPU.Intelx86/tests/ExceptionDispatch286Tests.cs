//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// Minimal, BIOS-free validation of 80286 REAL-MODE exception / interrupt dispatch —
    /// the exact bug-classes an Award/AMI 286 BIOS "PROCESSOR EXCEPTION INTERRUPTS" POST step
    /// probes. Each test isolates ONE behaviour so a failure points straight at the defect:
    ///  - the interrupt stack frame order (FLAGS, CS, IP — high to low; IP ends up at SP).
    ///  - the fault-vs-trap return address (a FAULT saves the FAULTING instruction's CS:IP;
    ///    a software INT / trap saves the address AFTER the instruction).
    ///  - IF / TF cleared on entry.
    ///  - INTO honouring OF; the 386-only opcode raising #UD on a 286.
    ///  - IRET popping IP, CS, FLAGS (NOT a far RET) and restoring the flags.
    /// All run in real mode (CR0.PE = 0) so dispatch uses the IVT at physical vector*4.
    /// </summary>
    [TestFixture]
    public class ExceptionDispatch286Tests
    {
        // Fixed, non-overlapping layout used by every test.
        private const ushort CodeSeg = 0x1000;   // phys 0x10000
        private const ushort CodeIp = 0x0100;    // instruction at phys 0x10100
        private const ushort StackSeg = 0x2000;  // phys 0x20000
        private const ushort StackTop = 0x0200;  // top of stack at phys 0x20200
        private const ushort HandlerSeg = 0x3000;

        private static (Cpu8086 cpu, TestBus bus) Make286()
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();   // real mode, deterministic register state (all GPRs 0)
            ref CpuState8086 s = ref cpu.Registers.State;
            s.CS = CodeSeg;
            s.IP = CodeIp;
            s.SS = StackSeg;
            s.SP = StackTop;
            return (cpu, bus);
        }

        /// <summary>Install a real-mode IVT entry (IP at vector*4, CS at vector*4+2).</summary>
        private static void SetIvt(TestBus bus, int vector, ushort cs, ushort ip)
        {
            bus.WriteMemory16((uint)(vector * 4), ip);
            bus.WriteMemory16((uint)(vector * 4 + 2), cs);
        }

        /// <summary>Read a 16-bit word off the test stack at SS:offset.</summary>
        private static ushort StackWord(TestBus bus, ushort ss, int offset)
            => bus.ReadMemory16((uint)(ss * 16 + offset));

        // ── INT 3 — software interrupt (trap): stack order + resume point + IF/TF clear ──

        /// <summary>
        /// INT 3 (0xCC) pushes FLAGS, then CS, then IP (so IP is at the lowest address = SP),
        /// vectors through IVT[3], saves the address AFTER the INT 3 (the resume point), and
        /// clears IF + TF. Catches the "pushed IP, CS, FLAGS instead of FLAGS, CS, IP" bug.
        /// </summary>
        [Test]
        public void Int3_realmode_pushes_flags_cs_ip_and_clears_if_tf()
        {
            var (cpu, bus) = Make286();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.IF = true;
            // TF starts clear: with TF set the 486 takes a single-step trap after this instruction
            // (i486 PRM 1992, section 11.3.1.4), and this test is not about that. TF itself is
            // covered by SingleStepTrapTests.
            s.TF = false;
            SetIvt(bus, 3, HandlerSeg, 0x0040);
            bus.Memory[0x10100] = 0xCC;   // INT 3

            cpu.ExecuteOne();

            Assert.That(s.CS, Is.EqualTo(HandlerSeg), "vectored to IVT[3] CS");
            Assert.That(s.IP, Is.EqualTo((ushort)0x0040), "vectored to IVT[3] IP");

            ushort sp = s.SP;
            Assert.That(sp, Is.EqualTo((ushort)(StackTop - 6)), "three 16-bit words pushed");
            Assert.That(StackWord(bus, StackSeg, sp + 0), Is.EqualTo((ushort)0x0101),
                "IP is at SP and equals the address AFTER INT 3 (resume point)");
            Assert.That(StackWord(bus, StackSeg, sp + 2), Is.EqualTo(CodeSeg), "CS is at SP+2");
            ushort savedFlags = StackWord(bus, StackSeg, sp + 4);
            Assert.That(savedFlags & 0x0200, Is.EqualTo(0x0200), "saved FLAGS (SP+4) preserves the pre-interrupt IF=1");
            Assert.That(savedFlags & 0x0100, Is.EqualTo(0), "saved FLAGS preserves the pre-interrupt TF=0");

            Assert.That(s.IF, Is.False, "IF cleared on interrupt entry");
            Assert.That(s.TF, Is.False, "TF cleared on interrupt entry");
        }

        // ── Divide error (#DE) — a FAULT: saved IP must point AT the DIV ──

        /// <summary>
        /// On the 80286, divide-by-zero is a FAULT (INT 0): the saved CS:IP points at the DIV
        /// instruction itself, not the byte after it, so an IRET would retry it. (The 8086 quirk
        /// — saving the post-instruction address — must NOT apply on the 286.)
        /// </summary>
        [Test]
        public void DivideError_286_is_a_fault_saving_the_faulting_instruction_ip()
        {
            var (cpu, bus) = Make286();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.AX = 0;   // DX:AX = 0
            s.DX = 0;
            SetIvt(bus, 0, HandlerSeg, 0x0050);
            bus.Memory[0x10100] = 0xF7;   // DIV r/m16, /6
            bus.Memory[0x10101] = 0xF0;   // ModRM F0 = DIV AX  (divisor AX = 0 → #DE)

            cpu.ExecuteOne();

            Assert.That(s.CS, Is.EqualTo(HandlerSeg), "vectored to IVT[0]");
            Assert.That(s.IP, Is.EqualTo((ushort)0x0050));
            Assert.That(StackWord(bus, StackSeg, s.SP), Is.EqualTo(CodeIp),
                "#DE is a fault: saved IP = the DIV (0x0100), NOT the next instruction (0x0102)");
        }

        // ── INTO — vectors to 4 only when OF = 1 ──

        /// <summary>INTO (0xCE) with OF=1 raises INT 4 (overflow).</summary>
        [Test]
        public void Into_286_with_overflow_set_vectors_to_4()
        {
            var (cpu, bus) = Make286();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.OF = true;
            SetIvt(bus, 4, HandlerSeg, 0x0060);
            bus.Memory[0x10100] = 0xCE;   // INTO

            cpu.ExecuteOne();

            Assert.That(s.CS, Is.EqualTo(HandlerSeg), "INTO with OF=1 vectors to INT 4");
            Assert.That(s.IP, Is.EqualTo((ushort)0x0060));
        }

        /// <summary>INTO with OF=0 is a no-op — execution falls through past it.</summary>
        [Test]
        public void Into_286_with_overflow_clear_does_not_interrupt()
        {
            var (cpu, bus) = Make286();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.OF = false;
            SetIvt(bus, 4, HandlerSeg, 0x0060);
            bus.Memory[0x10100] = 0xCE;   // INTO

            cpu.ExecuteOne();

            Assert.That(s.CS, Is.EqualTo(CodeSeg), "no vector taken when OF=0");
            Assert.That(s.IP, Is.EqualTo((ushort)0x0101), "INTO falls through to the next instruction");
        }

        // ── Invalid opcode (#UD) — a 386 instruction faults on a 286 ──

        /// <summary>
        /// 0F 20 C0 is MOV EAX, CR0 — a 386 instruction that does NOT exist on the 80286, so it
        /// must raise #UD (INT 6) as a FAULT (saved IP = the instruction start). This is exactly
        /// the kind of illegal opcode an Award/286 BIOS executes to verify vector 6.
        /// </summary>
        [Test]
        public void InvalidOpcode_286_0F20_raises_ud_vector6_as_fault()
        {
            var (cpu, bus) = Make286();
            ref CpuState8086 s = ref cpu.Registers.State;
            SetIvt(bus, 6, HandlerSeg, 0x0070);
            bus.Memory[0x10100] = 0x0F;   // two-byte escape
            bus.Memory[0x10101] = 0x20;   // MOV r32, CR (386+)
            bus.Memory[0x10102] = 0xC0;   // ModRM

            cpu.ExecuteOne();

            Assert.That(s.CS, Is.EqualTo(HandlerSeg), "0F 20 is #UD on a 286 → vector 6");
            Assert.That(s.IP, Is.EqualTo((ushort)0x0070));
            Assert.That(StackWord(bus, StackSeg, s.SP), Is.EqualTo(CodeIp),
                "#UD is a fault: saved IP = the invalid instruction start");
        }

        // ── BOUND (#BR) — the actual Award failure, in real mode ──

        /// <summary>
        /// BOUND (0x62) with an index outside [lower, upper] raises #BR (INT 5) as a FAULT — the
        /// same exception the Award POST triggers (it fails in protected mode, but the real-mode
        /// path must be correct first). Saved IP must be the BOUND instruction.
        /// </summary>
        [Test]
        public void Bound_286_out_of_range_raises_br_vector5_as_fault()
        {
            var (cpu, bus) = Make286();
            ref CpuState8086 s = ref cpu.Registers.State;
            // AX = 100; bounds at DS:0x0200 = [10, 20] → 100 is out of range → #BR.
            s.AX = 100;
            s.DS = CodeSeg;                       // DS = 0x1000 → phys 0x10000
            bus.WriteMemory16(0x10200, 10);       // lower bound
            bus.WriteMemory16(0x10202, 20);       // upper bound
            SetIvt(bus, 5, HandlerSeg, 0x0080);
            // BOUND AX, [0x0200] : 62 /r with ModRM 06 (disp16) = 62 06 00 02
            bus.Memory[0x10100] = 0x62;
            bus.Memory[0x10101] = 0x06;           // mod=00 reg=AX(000) r/m=110 (disp16)
            bus.Memory[0x10102] = 0x00;
            bus.Memory[0x10103] = 0x02;

            cpu.ExecuteOne();

            Assert.That(s.CS, Is.EqualTo(HandlerSeg), "BOUND out-of-range → vector 5 (#BR)");
            Assert.That(s.IP, Is.EqualTo((ushort)0x0080));
            Assert.That(StackWord(bus, StackSeg, s.SP), Is.EqualTo(CodeIp),
                "#BR is a fault: saved IP = the BOUND instruction (so IRET retries it)");
        }

        // ── IRET — pops IP, CS, FLAGS (not a far RET) and restores the flags ──

        /// <summary>
        /// IRET (0xCF) in real mode pops IP, then CS, then FLAGS (the reverse of the interrupt
        /// push), advances SP by 6, and RESTORES the flags (including IF/CF) — it is NOT a far RET.
        /// </summary>
        [Test]
        public void Iret_286_realmode_pops_ip_cs_flags_and_restores_them()
        {
            var (cpu, bus) = Make286();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.CS = HandlerSeg;
            s.IP = 0x0000;
            s.IF = false;
            s.CF = false;
            // Frame the interrupt push would have left: IP@SP, CS@SP+2, FLAGS@SP+4.
            bus.WriteMemory16((uint)(StackSeg * 16 + StackTop + 0), 0x1234);   // return IP
            bus.WriteMemory16((uint)(StackSeg * 16 + StackTop + 2), 0x5678);   // return CS
            bus.WriteMemory16((uint)(StackSeg * 16 + StackTop + 4), 0x0203);   // FLAGS: IF(0x200)+bit1(0x2)+CF(0x1)
            bus.Memory[0x30000] = 0xCF;   // IRET at HandlerSeg:0

            cpu.ExecuteOne();

            Assert.That(s.IP, Is.EqualTo((ushort)0x1234), "IRET pops IP first");
            Assert.That(s.CS, Is.EqualTo((ushort)0x5678), "then CS");
            Assert.That(s.SP, Is.EqualTo((ushort)(StackTop + 6)), "SP advanced by 6 (three words)");
            Assert.That(s.IF, Is.True, "FLAGS restored — IF came back set");
            Assert.That(s.CF, Is.True, "FLAGS restored — CF came back set");
        }
    }
}
