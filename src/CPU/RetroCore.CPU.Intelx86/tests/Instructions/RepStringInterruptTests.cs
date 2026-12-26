//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// An interrupt that arrives while a REP string instruction is running is taken between two
    /// repetitions, and the string finishes after the handler's IRET.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986), REP (386INTEL.PT2 lines 8311-8331):
    /// each iteration checks the count, then "Acknowledge any pending interrupts", then does
    /// the string operation once and decrements the count. Section 9.2 (386INTEL.PT1 lines
    /// 7808-7812): "When the repeat prefix is used to repeat a string instruction, interrupts
    /// and exceptions may occur between repetitions." i486 PRM (1992), section 9.2: the
    /// transfer "takes place at the end of the current iteration with the registers set to
    /// execute the next iteration", and the return address is the REP instruction itself.</para>
    /// <para>The machine moves its chips on between two <see cref="Cpu8086.ExecuteOne"/>
    /// calls, so these tests raise the interrupt line between two calls, as a timer would.
    /// Until 2026-11-20 the whole string ran inside the first call and the interrupt waited
    /// for its end (BUGS.md row "x86 CPU: REP string instructions take no interrupt between
    /// repetitions").</para>
    /// </remarks>
    [TestFixture]
    public class RepStringInterruptTests
    {
        // Real mode: code at 1000:0000, data DS = 2000, ES = 4000, stack 3000:1000, the
        // handler for vector 0x20 at 0000:0600 (an IRET).
        private const uint RealCode = 0x10000u;
        private const uint RealDs = 0x20000u;
        private const uint RealEs = 0x40000u;
        private const byte Vector = 0x20;
        private const uint RealHandler = 0x0600u;

        // Protected mode: flat 32-bit segments, code at 0x1000, the handler at 0x2000 (an
        // IRETD), IDT at 0x28000, stack top 0x8000.
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00028000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelData32 = 0x0010;
        private const uint PmCode = 0x00001000u;
        private const uint PmHandler = 0x00002000u;
        private const uint PmStack = 0x00008000u;

        // ── Real mode ──────────────────────────────────────────────────────

        [Test]
        public void Real_rep_movsb_df0_a16_takes_the_interrupt_mid_string_and_finishes_after_iret()
        {
            var (cpu, bus) = MakeReal(0xF3, 0xA4);   // REP MOVSB
            FillSource(bus, RealDs + 0x0100, 40);
            cpu.Registers.State.CX = 40;
            cpu.Registers.State.SI = 0x0100;
            cpu.Registers.State.DI = 0x0200;
            cpu.Registers.State.DF = false;

            RunRepetitionsThenInterrupt(cpu, 7);
            AssertRealHandlerEntered(cpu, bus, instructionIp: 0x0000);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)33), "CX after 7 of 40 repetitions");
            Assert.That(cpu.Registers.State.SI, Is.EqualTo((ushort)0x0107), "SI after 7 bytes");
            Assert.That(cpu.Registers.State.DI, Is.EqualTo((ushort)0x0207), "DI after 7 bytes");
            Assert.That(bus.Memory[RealEs + 0x0206], Is.EqualTo(SourceByte(6)), "7th byte copied");
            Assert.That(bus.Memory[RealEs + 0x0207], Is.EqualTo((byte)0), "8th byte not yet copied");

            RunToEnd(cpu, endIp: 0x0002, real: true);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.State.SI, Is.EqualTo((ushort)0x0128));
            Assert.That(cpu.Registers.State.DI, Is.EqualTo((ushort)0x0228));
            AssertCopied(bus, RealEs + 0x0200, 40);
        }

        [Test]
        public void Real_rep_movsd_df1_a32_takes_the_interrupt_mid_string_and_finishes_after_iret()
        {
            // 66 67 F3 A5: REP MOVSD with 32-bit addressing (ESI / EDI / ECX) in real mode.
            var (cpu, bus) = MakeReal(0x66, 0x67, 0xF3, 0xA5);
            FillSource(bus, RealDs + 0x0100, 64);
            cpu.Registers.State.ECX = 16;
            cpu.Registers.State.ESI = 0x013C;   // last dword of the source
            cpu.Registers.State.EDI = 0x023C;
            cpu.Registers.State.DF = true;

            RunRepetitionsThenInterrupt(cpu, 5);
            AssertRealHandlerEntered(cpu, bus, instructionIp: 0x0000);
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(11u), "ECX after 5 of 16 repetitions");
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x0128u), "ESI 5 dwords down");
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x0228u), "EDI 5 dwords down");

            RunToEnd(cpu, endIp: 0x0004, real: true);
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x00FCu));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x01FCu));
            AssertCopied(bus, RealEs + 0x0200, 64);
        }

        [Test]
        public void Real_rep_stosw_df0_a16_takes_the_interrupt_mid_string_and_finishes_after_iret()
        {
            var (cpu, bus) = MakeReal(0xF3, 0xAB);   // REP STOSW
            cpu.Registers.State.AX = 0xBEEF;
            cpu.Registers.State.CX = 20;
            cpu.Registers.State.DI = 0x0300;
            cpu.Registers.State.DF = false;

            RunRepetitionsThenInterrupt(cpu, 3);
            AssertRealHandlerEntered(cpu, bus, instructionIp: 0x0000);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)17), "CX after 3 of 20 repetitions");
            Assert.That(cpu.Registers.State.DI, Is.EqualTo((ushort)0x0306), "DI 3 words up");

            RunToEnd(cpu, endIp: 0x0002, real: true);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.State.DI, Is.EqualTo((ushort)0x0328));
            for (int i = 0; i < 20; i++)
            {
                Assert.That(bus.Memory[RealEs + 0x0300 + (uint)(i * 2)], Is.EqualTo((byte)0xEF), $"word {i} low");
                Assert.That(bus.Memory[RealEs + 0x0301 + (uint)(i * 2)], Is.EqualTo((byte)0xBE), $"word {i} high");
            }
        }

        [Test]
        public void Real_repe_cmpsb_df1_a16_takes_the_interrupt_mid_string_and_finishes_after_iret()
        {
            // Two equal 30-byte strings except the first byte: REPE CMPSB from the top down
            // compares 29 equal bytes and stops on the 30th.
            var (cpu, bus) = MakeReal(0xF3, 0xA6);   // REPE CMPSB
            FillSource(bus, RealDs + 0x0100, 30);
            FillSource(bus, RealEs + 0x0200, 30);
            bus.Memory[RealEs + 0x0200] = 0xEE;
            cpu.Registers.State.CX = 50;
            cpu.Registers.State.SI = 0x011D;
            cpu.Registers.State.DI = 0x021D;
            cpu.Registers.State.DF = true;

            RunRepetitionsThenInterrupt(cpu, 10);
            AssertRealHandlerEntered(cpu, bus, instructionIp: 0x0000);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)40), "CX after 10 repetitions");
            Assert.That(cpu.Registers.State.SI, Is.EqualTo((ushort)0x0113));
            Assert.That(cpu.Registers.State.DI, Is.EqualTo((ushort)0x0213));
            Assert.That(PushedRealFlagsZf(bus), Is.True, "ZF pushed by the interrupt: the bytes so far were equal");

            RunToEnd(cpu, endIp: 0x0002, real: true);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)20), "stopped after 30 repetitions");
            Assert.That(cpu.Registers.State.ZF, Is.False, "the 30th pair differed");
            Assert.That(cpu.Registers.State.SI, Is.EqualTo((ushort)0x00FF));
            Assert.That(cpu.Registers.State.DI, Is.EqualTo((ushort)0x01FF));
        }

        [Test]
        public void Real_rep_movsb_with_if_clear_is_not_interrupted()
        {
            var (cpu, bus) = MakeReal(0xF3, 0xA4);   // REP MOVSB
            FillSource(bus, RealDs + 0x0100, 40);
            cpu.Registers.State.CX = 40;
            cpu.Registers.State.SI = 0x0100;
            cpu.Registers.State.DI = 0x0200;
            cpu.Registers.State.IF = false;
            cpu.SetInterruptLine(true);

            RunToEnd(cpu, endIp: 0x0002, real: true);
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "never left the program");
            Assert.That(cpu.Registers.State.SP, Is.EqualTo((ushort)0x1000), "nothing pushed");
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)0));
            AssertCopied(bus, RealEs + 0x0200, 40);
        }

        [Test]
        public void Real_rep_movsb_with_if_clear_takes_an_nmi_mid_string()
        {
            var (cpu, bus) = MakeReal(0xF3, 0xA4);   // REP MOVSB
            // NMI is vector 2: handler at 0000:0600 too.
            bus.Memory[2 * 4 + 0] = (byte)(RealHandler & 0xFF);
            bus.Memory[2 * 4 + 1] = (byte)(RealHandler >> 8);
            FillSource(bus, RealDs + 0x0100, 40);
            cpu.Registers.State.CX = 40;
            cpu.Registers.State.SI = 0x0100;
            cpu.Registers.State.DI = 0x0200;
            cpu.Registers.State.IF = false;

            for (int i = 0; i < 4; i++)
            {
                cpu.ExecuteOne();
            }
            cpu.SetNmiLine(true);
            cpu.ExecuteOne();

            AssertRealHandlerEntered(cpu, bus, instructionIp: 0x0000);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)36), "CX after 4 of 40 repetitions");

            RunToEnd(cpu, endIp: 0x0002, real: true);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)0));
            AssertCopied(bus, RealEs + 0x0200, 40);
        }

        [Test]
        public void Real_rep_movsb_without_an_interrupt_gives_the_same_result_and_the_manual_clock_count()
        {
            // 80386 REP MOVS: 5+4*(E)CX (386INTEL.PT2 line 8217). A string done in several calls
            // pays the start cost once, so 40 repetitions cost 4 * 30 more than 10 do.
            long cycles10 = RunWholeStringCycles(10, out _);
            long cycles40 = RunWholeStringCycles(40, out TestBus bus40);
            Assert.That(cycles40 - cycles10, Is.EqualTo(4L * 30L), "4 clocks per extra repetition, no second start cost");
            AssertCopied(bus40, RealEs + 0x0200, 40);
        }

        // ── 32-bit protected mode ──────────────────────────────────────────

        [Test]
        public void Pm32_rep_movsd_df0_a32_takes_the_interrupt_mid_string_and_finishes_after_iretd()
        {
            var (cpu, bus) = MakeFlat32(0xF3, 0xA5);   // REP MOVSD, 32-bit addressing by default
            FillSource(bus, 0x00030000u, 128);
            cpu.Registers.State.ECX = 32;
            cpu.Registers.State.ESI = 0x00030000u;
            cpu.Registers.State.EDI = 0x00050000u;
            cpu.Registers.State.DF = false;

            RunRepetitionsThenInterrupt(cpu, 12);
            AssertPmHandlerEntered(cpu, bus);
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(20u), "ECX after 12 of 32 repetitions");
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x00030030u));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x00050030u));

            RunToEnd(cpu, endIp: PmCode + 2, real: false);
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x00030080u));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x00050080u));
            AssertCopied(bus, 0x00050000u, 128);
        }

        [Test]
        public void Pm32_rep_stosb_df1_a32_takes_the_interrupt_mid_string_and_finishes_after_iretd()
        {
            var (cpu, bus) = MakeFlat32(0xF3, 0xAA);   // REP STOSB
            cpu.Registers.State.EAX = 0x77u;
            cpu.Registers.State.ECX = 50;
            cpu.Registers.State.EDI = 0x00060031u;   // the top byte of 50
            cpu.Registers.State.DF = true;

            RunRepetitionsThenInterrupt(cpu, 9);
            AssertPmHandlerEntered(cpu, bus);
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(41u), "ECX after 9 of 50 repetitions");
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x00060028u));

            RunToEnd(cpu, endIp: PmCode + 2, real: false);
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x0005FFFFu));
            for (uint i = 0; i < 50; i++)
            {
                Assert.That(bus.Memory[0x00060000u + i], Is.EqualTo((byte)0x77), $"byte {i}");
            }
        }

        [Test]
        public void Pm32_repe_cmpsd_df0_a16_takes_the_interrupt_mid_string_and_finishes_after_iretd()
        {
            // 67 F3 A7: REPE CMPSD with 16-bit addressing (SI / DI / CX) in a 32-bit segment.
            var (cpu, bus) = MakeFlat32(0x67, 0xF3, 0xA7);
            FillSource(bus, 0x00001100u, 64);
            FillSource(bus, 0x00001200u, 64);
            cpu.Registers.State.ECX = 0xABCD0010u;   // CX = 16; the high half is not the count
            cpu.Registers.State.ESI = 0x00001100u;
            cpu.Registers.State.EDI = 0x00001200u;
            cpu.Registers.State.DF = false;

            RunRepetitionsThenInterrupt(cpu, 6);
            AssertPmHandlerEntered(cpu, bus);
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0xABCD000Au), "CX after 6 of 16 repetitions");
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x00001118u));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x00001218u));

            RunToEnd(cpu, endIp: PmCode + 3, real: false);
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0xABCD0000u));
            Assert.That(cpu.Registers.State.ZF, Is.True, "all 16 dwords equal");
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x00001140u));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x00001240u));
        }

        [Test]
        public void Pm32_rep_movsd_with_if_clear_is_not_interrupted()
        {
            var (cpu, bus) = MakeFlat32(0xF3, 0xA5);   // REP MOVSD
            FillSource(bus, 0x00030000u, 128);
            cpu.Registers.State.ECX = 32;
            cpu.Registers.State.ESI = 0x00030000u;
            cpu.Registers.State.EDI = 0x00050000u;
            cpu.Registers.State.IF = false;
            cpu.SetInterruptLine(true);

            RunToEnd(cpu, endIp: PmCode + 2, real: false);
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(PmStack), "nothing pushed");
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0u));
            AssertCopied(bus, 0x00050000u, 128);
        }

        [Test]
        public void Real_repne_scasb_that_finds_its_byte_stops_there_and_does_not_run_on()
        {
            // REPNE SCASB looking for 0x2B in 0x10, 0x13, ...: SourceByte(9) = 0x2B, so the scan
            // ends after 10 repetitions with ZF = 1 and CX = 90, and must not go on past it.
            var (cpu, bus) = MakeReal(0xF2, 0xAE);   // REPNE SCASB
            FillSource(bus, RealEs + 0x0200, 100);
            cpu.Registers.State.AX = SourceByte(9);
            cpu.Registers.State.CX = 100;
            cpu.Registers.State.DI = 0x0200;

            RunToEnd(cpu, endIp: 0x0002, real: true);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)90), "stopped on the 10th byte");
            Assert.That(cpu.Registers.State.ZF, Is.True, "found");
            Assert.That(cpu.Registers.State.DI, Is.EqualTo((ushort)0x020A));
        }

        [Test]
        public void Real_rep_stosb_that_writes_over_its_own_bytes_runs_to_the_end_as_decoded()
        {
            // REP STOSB with ES:DI on its own two bytes (1000:0000). The processor does not
            // fetch the instruction again between repetitions, so writing NOPs over it does not
            // stop the string. SingleStepTests/80386 has cases like this ('a32 es rep movsw').
            var (cpu, bus) = MakeReal(0xF3, 0xAA);   // REP STOSB
            cpu.Registers.ES = 0x1000;
            cpu.Registers.State.AX = 0x0090;
            cpu.Registers.State.CX = 8;
            cpu.Registers.State.DI = 0x0000;

            RunToEnd(cpu, endIp: 0x0002, real: true);
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)0), "all 8 bytes stored");
            Assert.That(cpu.Registers.State.DI, Is.EqualTo((ushort)0x0008));
            for (uint i = 0; i < 8; i++)
            {
                Assert.That(bus.Memory[RealCode + i], Is.EqualTo((byte)0x90), $"byte {i}");
            }
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        /// <summary>
        /// Run <paramref name="calls"/> instruction-loop calls (one repetition each, with the
        /// fix), then raise the interrupt line and run one more call, which takes it.
        /// </summary>
        private static void RunRepetitionsThenInterrupt(Cpu8086 cpu, int calls)
        {
            for (int i = 0; i < calls; i++)
            {
                cpu.ExecuteOne();
            }
            cpu.SetInterruptLine(true);
            cpu.ExecuteOne();
        }

        /// <summary>Run until EIP reaches <paramref name="endIp"/> in the program's code segment.</summary>
        private static void RunToEnd(Cpu8086 cpu, uint endIp, bool real)
        {
            ushort programCs = real ? (ushort)0x1000 : SelCode32;
            for (int i = 0; i < 10000; i++)
            {
                if (cpu.Registers.State.CS == programCs && cpu.Registers.State.EIP == endIp)
                {
                    return;
                }
                cpu.ExecuteOne();
            }
            Assert.Fail($"the string did not finish: CS={cpu.Registers.State.CS:X4} EIP={cpu.Registers.State.EIP:X8}");
        }

        /// <summary>The handler was entered and the pushed return address is the REP instruction's first byte.</summary>
        private static void AssertRealHandlerEntered(Cpu8086 cpu, TestBus bus, ushort instructionIp)
        {
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0000), "in the handler (CS)");
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)RealHandler), "in the handler (IP)");
            uint sp = 0x30000u + cpu.Registers.State.SP;
            ushort pushedIp = (ushort)(bus.Memory[sp] | (bus.Memory[sp + 1] << 8));
            ushort pushedCs = (ushort)(bus.Memory[sp + 2] | (bus.Memory[sp + 3] << 8));
            Assert.That(pushedCs, Is.EqualTo((ushort)0x1000), "pushed CS");
            Assert.That(pushedIp, Is.EqualTo(instructionIp), "pushed IP = the REP instruction, prefixes included");
        }

        private static bool PushedRealFlagsZf(TestBus bus)
        {
            // The interrupt pushed FLAGS, CS, IP from SP 0x1000: FLAGS at 3000:0FFE.
            return (bus.Memory[0x30000u + 0x0FFE] & 0x40) != 0;
        }

        private static void AssertPmHandlerEntered(Cpu8086 cpu, TestBus bus)
        {
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(PmHandler), "in the handler");
            uint esp = cpu.Registers.State.ESP;
            Assert.That(esp, Is.EqualTo(PmStack - 12u), "EIP, CS, EFLAGS pushed");
            uint pushedEip = (uint)(bus.Memory[esp] | (bus.Memory[esp + 1] << 8) | (bus.Memory[esp + 2] << 16) | (bus.Memory[esp + 3] << 24));
            Assert.That(pushedEip, Is.EqualTo(PmCode), "pushed EIP = the REP instruction, prefixes included");
        }

        private static long RunWholeStringCycles(ushort count, out TestBus bus)
        {
            var (cpu, b) = MakeReal(0xF3, 0xA4);   // REP MOVSB
            FillSource(b, RealDs + 0x0100, count);
            cpu.Registers.State.CX = count;
            cpu.Registers.State.SI = 0x0100;
            cpu.Registers.State.DI = 0x0200;
            long total = 0;
            for (int i = 0; i < 10000 && cpu.Registers.State.IP != 0x0002; i++)
            {
                total += cpu.ExecuteOne();
            }
            Assert.That(cpu.Registers.State.CX, Is.EqualTo((ushort)0));
            bus = b;
            return total;
        }

        private static byte SourceByte(int i) => (byte)(0x10 + i * 3);

        private static void FillSource(TestBus bus, uint at, int length)
        {
            for (int i = 0; i < length; i++)
            {
                bus.Memory[at + (uint)i] = SourceByte(i);
            }
        }

        private static void AssertCopied(TestBus bus, uint at, int length)
        {
            for (int i = 0; i < length; i++)
            {
                Assert.That(bus.Memory[at + (uint)i], Is.EqualTo(SourceByte(i)), $"byte {i} at 0x{at + (uint)i:X}");
            }
        }

        /// <summary>An 80386 in real mode with the vector 0x20 handler (an IRET) at 0000:0600.</summary>
        private static (Cpu8086 cpu, TestBus bus) MakeReal(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.ES = 0x4000;
            cpu.Registers.State.SP = 0x1000;
            cpu.Registers.State.IF = true;
            cpu.Registers.State.InterruptInhibit = false;
            bus.Memory[Vector * 4 + 0] = (byte)(RealHandler & 0xFF);
            bus.Memory[Vector * 4 + 1] = (byte)(RealHandler >> 8);
            bus.Memory[Vector * 4 + 2] = 0x00;
            bus.Memory[Vector * 4 + 3] = 0x00;
            bus.Memory[RealHandler] = 0xCF;   // IRET
            cpu.OnInterruptAcknowledge = () =>
            {
                cpu.SetInterruptLine(false);
                return Vector;
            };
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[RealCode + (uint)i] = code[i];
            }
            bus.Memory[RealCode + (uint)code.Length] = 0xF4;   // HLT after the string
            return (cpu, bus);
        }

        /// <summary>
        /// An 80386 in protected mode, flat 32-bit segments, code at 0x1000, a present 32-bit
        /// interrupt gate for vector 0x20 to an IRETD at 0x2000.
        /// </summary>
        private static (Cpu8086 cpu, TestBus bus) MakeFlat32(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtBase + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtBase + SelData32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            // Gate: offset 15..0, selector, 0, access 0x8E (present, DPL 0, 32-bit interrupt gate), offset 31..16.
            Splat(bus, IdtBase + Vector * 8u,
                (byte)(PmHandler & 0xFF), (byte)(PmHandler >> 8), (byte)SelCode32, 0x00,
                0x00, 0x8E, (byte)(PmHandler >> 16), (byte)(PmHandler >> 24));
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 0, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelCode32);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = PmStack;
            cpu.Registers.State.EIP = PmCode;
            cpu.Registers.State.IF = true;
            bus.Memory[PmHandler] = 0xCF;   // IRETD (32-bit code segment)
            cpu.OnInterruptAcknowledge = () =>
            {
                cpu.SetInterruptLine(false);
                return Vector;
            };
            Splat(bus, PmCode, code);
            bus.Memory[PmCode + (uint)code.Length] = 0xF4;   // HLT after the string
            return (cpu, bus);
        }

        private static void Splat(TestBus bus, uint linear, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[linear + (uint)i] = bytes[i];
            }
        }
    }
}
