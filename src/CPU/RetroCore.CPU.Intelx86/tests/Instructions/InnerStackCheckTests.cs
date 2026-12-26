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
    /// The checks the 80386 makes on the more privileged stack named by the TSS before it
    /// switches to it, on an interrupt and on a far CALL through a call gate.
    /// </summary>
    /// <remarks>
    /// <para>The 80386 Programmer's Reference Manual (chapter 17), INT
    /// "INTERRUPT-TO-INNER-PRIVILEGE" and CALL "MORE-PRIVILEGE", checks the new SS
    /// selector, its descriptor and the room on the new stack, and only after that does
    /// "Load new SS and eSP value from TSS". A failing check is therefore reported with the
    /// interrupted program's SS:SP still in place, and the fault handler's frame shows
    /// them.</para>
    /// <para>The fixture runs user code at level 3 and enters level 1 through the gates, so
    /// the #SS and #TS handlers at level 0 have a good stack of their own.</para>
    /// </remarks>
    [TestFixture]
    public class InnerStackCheckTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00080000u;
        private const uint TssBase = 0x000C0000u;
        private const uint Ring0StackBase = 0x000B0000u;
        private const ushort UserSs = 0x0023;
        private const ushort UserSp = 0x0F00;
        private const ushort StackFaultHandler = 0x0C0C;
        private const ushort InvalidTssHandler = 0x0A0A;
        private const ushort GeneralProtectionHandler = 0x0D0D;
        private const ushort InterruptTarget = 0x1234;
        private const ushort CallGateTarget = 0x5678;

        /// <summary>
        /// A level-1 stack whose top lies above its limit fails the room check: the
        /// interrupt is #SS(0), and the #SS frame holds the user's SS:SP, not the level-1
        /// ones.
        /// </summary>
        [Test]
        public void Interrupt_NewStackWithoutRoom_RaisesStackFault_WithTheOldStack()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0039, level1Esp: 0x1004);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            Assert.That(cpu.Registers.IP, Is.EqualTo(StackFaultHandler), "the #SS handler runs");
            AssertFaultFrame(cpu, expectedError: 0);
        }

        /// <summary>
        /// A level-1 stack with exactly the ten bytes a 16-bit gate pushes passes: the
        /// handler runs on it.
        /// </summary>
        [Test]
        public void Interrupt_NewStackWithExactRoom_SwitchesToIt()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0039, level1Esp: 0x1000);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            Assert.That(cpu.Registers.IP, Is.EqualTo(InterruptTarget), "the interrupt is delivered");
            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0039), "SS comes from the TSS");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x0FF6), "five words are pushed");
        }

        /// <summary>
        /// A stack selector whose RPL is not the new level is #TS with that selector as the
        /// error code, raised before SS changes.
        /// </summary>
        [Test]
        public void Interrupt_NewStackSelectorWithWrongRpl_RaisesInvalidTss_WithTheOldStack()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0038, level1Esp: 0x0800);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            Assert.That(cpu.Registers.IP, Is.EqualTo(InvalidTssHandler), "the #TS handler runs");
            AssertFaultFrame(cpu, expectedError: 0x0038);
        }

        /// <summary>
        /// On the 80386 an empty stack selector in the TSS is #GP(EXT): "Selector must be
        /// non-null, else #GP(EXT)" (80386 Programmer's Reference Manual, INT,
        /// INTERRUPT-TO-INNER-PRIVILEGE). EXT is 0 for INT n.
        /// </summary>
        [Test]
        public void Interrupt_NullNewStackSelector_On80386_RaisesGeneralProtection()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0000, level1Esp: 0x0800);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            Assert.That(cpu.Registers.IP, Is.EqualTo(GeneralProtectionHandler), "the #GP handler runs");
            AssertFaultFrame(cpu, expectedError: 0);
        }

        /// <summary>
        /// On the i486 the same case is #TS(EXT): "Selector must be non-nUll, else #TS(EXT)"
        /// (i486 Programmer's Reference Manual (1992), INT, 486prm.txt line 29033; the scan
        /// misprints "null").
        /// </summary>
        [Test]
        public void Interrupt_NullNewStackSelector_On80486_RaisesInvalidTss()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0000, level1Esp: 0x0800, CpuLevel.Intel80486);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            Assert.That(cpu.Registers.IP, Is.EqualTo(InvalidTssHandler), "the #TS handler runs");
            AssertFaultFrame(cpu, expectedError: 0);
        }

        /// <summary>
        /// A stack segment that is not present is #SS with the selector as the error code.
        /// </summary>
        [Test]
        public void Interrupt_NewStackNotPresent_RaisesStackFault_WithTheSelector()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0041, level1Esp: 0x0800);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            Assert.That(cpu.Registers.IP, Is.EqualTo(StackFaultHandler), "the #SS handler runs");
            AssertFaultFrame(cpu, expectedError: 0x0040);
        }

        /// <summary>
        /// A far CALL through a 16-bit gate copying two parameters needs 4 + 8 bytes. On an
        /// expand-down level-1 stack (offsets above its limit 0x0FFF are valid) with SP at
        /// 0x100A only ten bytes are valid below SP: without the parameters it would fit, with
        /// them it is #SS(0), with the caller's stack kept.
        /// </summary>
        [Test]
        public void CallGate_NewStackWithoutRoomForParameters_RaisesStackFault_WithTheOldStack()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0051, level1Esp: 0x100A);

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x004B,
                callerOffset: cpu.Registers.IP);

            Assert.That(ok, Is.True, "the selector is a call gate");
            Assert.That(cpu.Registers.IP, Is.EqualTo(StackFaultHandler), "the #SS handler runs");
            AssertFaultFrame(cpu, expectedError: 0);
        }

        /// <summary>
        /// On the i486 the same call is #SS with the stack selector as the error code: "New
        /// stack must have room for parameters plus 8 bytes ELSE #SS(SS selector)" (i486
        /// Programmer's Reference Manual (1992), CALL, 486prm.txt lines 24770-24772), where
        /// the 80386 manual says #SS(0).
        /// </summary>
        [Test]
        public void CallGate_NewStackWithoutRoomForParameters_On80486_RaisesStackFault_WithTheSelector()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0051, level1Esp: 0x100A, CpuLevel.Intel80486);

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x004B,
                callerOffset: cpu.Registers.IP);

            Assert.That(ok, Is.True, "the selector is a call gate");
            Assert.That(cpu.Registers.IP, Is.EqualTo(StackFaultHandler), "the #SS handler runs");
            AssertFaultFrame(cpu, expectedError: 0x0050);
        }

        /// <summary>
        /// The same call with room for the parameters switches to the level-1 stack.
        /// </summary>
        [Test]
        public void CallGate_NewStackWithRoomForParameters_SwitchesToIt()
        {
            Cpu8086 cpu = MakeCpu(level1Ss: 0x0039, level1Esp: 0x1000);

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x004B,
                callerOffset: cpu.Registers.IP);

            Assert.That(ok, Is.True, "the selector is a call gate");
            Assert.That(cpu.Registers.IP, Is.EqualTo(CallGateTarget), "the call reaches its target");
            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0039), "SS comes from the TSS");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0x1000 - 12)), "SS, SP, two parameters, CS and IP are pushed");
        }

        // The #SS / #TS handler runs at level 0 through a 16-bit gate, so its stack holds,
        // from 0x1000 down: the old SS, the old SP, FLAGS, CS, IP and the error code.
        private static void AssertFaultFrame(Cpu8086 cpu, ushort expectedError)
        {
            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0010), "the handler runs on the level-0 stack");
            TestBus bus = (TestBus)cpu.Registers.State.Bus;
            Assert.That(ReadWord(bus, Ring0StackBase + 0x0FFE), Is.EqualTo(UserSs),
                "the frame holds the user's SS: the level-1 SS was never loaded");
            Assert.That(ReadWord(bus, Ring0StackBase + 0x0FFC), Is.EqualTo(UserSp),
                "the frame holds the user's SP");
            Assert.That(ReadWord(bus, Ring0StackBase + 0x0FF4), Is.EqualTo(expectedError),
                "the error code");
        }

        private static ushort ReadWord(TestBus bus, uint address)
        {
            return (ushort)(bus.Memory[address] | (bus.Memory[address + 1] << 8));
        }

        // GDT:
        //   0x08 level-0 code, base 0xA0000.
        //   0x10 level-0 data, base 0xB0000, limit 0xFFFF (the fault handlers' stack).
        //   0x18 level-3 code, base 0xE0000.
        //   0x20 level-3 data, base 0xF0000 (the user stack).
        //   0x28 a 386 TSS.
        //   0x30 level-1 code, base 0xA0000.
        //   0x38 level-1 data, base 0xC8000, limit 0x0FFF (the small level-1 stack).
        //   0x40 level-1 data, not present.
        //   0x48 a 16-bit call gate, DPL 3, to 0x30:0x5678, copying two words.
        //   0x50 level-1 expand-down data, base 0xC8000, limit 0x0FFF (offsets above it valid).
        // IDT: 0x80 a 16-bit interrupt gate, DPL 3, to 0x30:0x1234; #TS (10), #SS (12) and
        // #GP (13) to level-0 code.
        private static Cpu8086 MakeCpu(ushort level1Ss, uint level1Esp, CpuLevel level = CpuLevel.Intel80386)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0x000A0000, 0x9A);
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, Ring0StackBase, 0x92);
            SeedSeg(bus, GdtBase + 0x18, 0xFFFF, 0x000E0000, 0xFA);
            SeedSeg(bus, GdtBase + 0x20, 0xFFFF, 0x000F0000, 0xF2);
            SeedSeg(bus, GdtBase + 0x28, 0x0067, TssBase, 0x89);
            SeedSeg(bus, GdtBase + 0x30, 0xFFFF, 0x000A0000, 0xBA);
            SeedSeg(bus, GdtBase + 0x38, 0x0FFF, 0x000C8000, 0xB2);
            SeedSeg(bus, GdtBase + 0x40, 0x0FFF, 0x000C8000, 0x32);
            SeedSeg(bus, GdtBase + 0x50, 0x0FFF, 0x000C8000, 0xB6);
            SeedGate(bus, GdtBase + 0x48, CallGateTarget, 0x0030, 0xE4, paramCount: 2);

            SeedGate(bus, IdtBase + 0x80 * 8, InterruptTarget, 0x0030, 0xE6, paramCount: 0);
            SeedGate(bus, IdtBase + 10 * 8, InvalidTssHandler, 0x0008, 0x86, paramCount: 0);
            SeedGate(bus, IdtBase + 12 * 8, StackFaultHandler, 0x0008, 0x86, paramCount: 0);
            SeedGate(bus, IdtBase + 13 * 8, GeneralProtectionHandler, 0x0008, 0x86, paramCount: 0);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            cpu.Registers.State.TrSelector = 0x0028;
            cpu.Registers.State.TrBase = TssBase;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x89;

            WriteTssStack(cpu, level: 0, ss: 0x0010, esp: 0x1000);
            WriteTssStack(cpu, level: 1, ss: level1Ss, esp: level1Esp);

            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, UserSs);
            cpu.Registers.SP = UserSp;
            // The two words a call gate copies, on the user stack.
            bus.Memory[0x000F0000 + UserSp] = 0x11;
            bus.Memory[0x000F0000 + UserSp + 2] = 0x22;
            return cpu;
        }

        // A 386 TSS keeps ESPn at 4 + 8n and SSn at 8 + 8n (80386 Programmer's Reference
        // Manual, Figure 7-1).
        private static void WriteTssStack(Cpu8086 cpu, int level, ushort ss, uint esp)
        {
            TestBus bus = (TestBus)cpu.Registers.State.Bus;
            uint espAt = TssBase + 4u + (uint)(8 * level);
            uint ssAt = TssBase + 8u + (uint)(8 * level);
            bus.Memory[espAt] = (byte)esp;
            bus.Memory[espAt + 1] = (byte)(esp >> 8);
            bus.Memory[espAt + 2] = (byte)(esp >> 16);
            bus.Memory[espAt + 3] = (byte)(esp >> 24);
            bus.Memory[ssAt] = (byte)ss;
            bus.Memory[ssAt + 1] = (byte)(ss >> 8);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)((limit >> 16) & 0x0F);
            bus.Memory[addr + 7] = (byte)(baseAddr >> 24);
        }

        private static void SeedGate(TestBus bus, uint addr, uint offset, ushort selector, byte access, byte paramCount)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = paramCount;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(offset >> 16);
            bus.Memory[addr + 7] = (byte)(offset >> 24);
        }
    }
}
