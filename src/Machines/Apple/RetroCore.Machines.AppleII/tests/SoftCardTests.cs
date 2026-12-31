//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The SoftCard, a Z80 on the bus of the Apple II. Source: SoftCard manual, volume 2, part 2, chapter 3, and the drawing
    /// of the card by P. Schaefer.
    /// </summary>
    [TestFixture]
    public class SoftCardTests
    {
        private const uint Switch6502 = 0xC400;     // the card is in slot 4
        private const uint SwitchZ80 = 0xE400;
        private const uint Program6502 = 0x0300;
        private const uint ProgramZ80 = 0x0100;     // $1100 of the Apple

        /// <summary>The table of page 2-32.</summary>
        /// <param name="z80">The address of the Z80.</param>
        /// <param name="apple">The address of the Apple.</param>
        [TestCase(0x0000u, 0x1000u)]
        [TestCase(0x7FFFu, 0x8FFFu)]
        [TestCase(0x8000u, 0x9000u)]
        [TestCase(0xAFFFu, 0xBFFFu)]
        [TestCase(0xB000u, 0xD000u)]
        [TestCase(0xCABCu, 0xEABCu)]
        [TestCase(0xDFFFu, 0xFFFFu)]
        [TestCase(0xE123u, 0xC123u)]
        [TestCase(0xF000u, 0x0000u)]
        [TestCase(0xFFFFu, 0x0FFFu)]
        public void TheZ80_SeesEachAddressMoved(uint z80, uint apple)
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            List<uint> seen = new List<uint>();
            machine.Bus.MemoryAccessed += (address, _, _, _, _, _) => seen.Add(address);
            card.Z80.Bus.ReadMemory(z80);
            Assert.That(seen, Is.EqualTo(new[] { apple }));
        }

        /// <summary>A 16-bit access over the edge of a 4 KB block is two bytes, each moved by itself.</summary>
        [Test]
        public void AWord_CanLieInTwoPlaces()
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            card.Z80.Bus.WriteMemory16(0xEFFF, 0x1234);     // $CFFF and $0000
            Assert.That(machine.Bus.ReadMemory(0x0000), Is.EqualTo(0x12));
            card.Z80.Bus.WriteMemory16(0x0FFF, 0x5678);     // $1FFF and $2000
            Assert.That(machine.Bus.ReadMemory(0x1FFF), Is.EqualTo(0x78));
            Assert.That(machine.Bus.ReadMemory(0x2000), Is.EqualTo(0x56));
            Assert.That(card.Z80.Bus.ReadMemory16(0x0FFF), Is.EqualTo(0x5678));
        }

        /// <summary>
        /// The 6502 starts the Z80 and stands still. The Z80 gives the bus back, and the 6502 goes on with its next
        /// instruction. The second time the Z80 goes on too, where it stopped.
        /// </summary>
        [Test]
        public void AWriteToTheSlot_ChangesTheProcessor()
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            Load(machine, Program6502,
                0x78,                       // SEI
                0x8D, 0x00, 0xC4,           // STA $C400
                0xEE, 0x00, 0x20,           // INC $2000
                0x8D, 0xFF, 0xC4,           // STA $C4FF : any address of the page
                0x4C, 0x0A, 0x03);          // JMP to itself
            LoadZ80(card, 0,
                0x21, 0x01, 0x10,           // LD HL,1001H : $2001
                0x36, 0x55,                 // LD (HL),55H
                0x32, 0x00, 0xE4,           // LD (0E400H),A
                0x36, 0x66,                 // LD (HL),66H
                0x18, 0xFE);                // JR to itself

            Go(machine, Program6502);
            machine.Run(2);
            Assert.That(card.IsOn, Is.True);
            Assert.That(machine.MOS6502.Registers.State.PC, Is.EqualTo(0x0304));

            long clocks6502 = machine.MOS6502.TotalCycles;
            machine.Run(3);
            Assert.That(card.IsOn, Is.False, "the Z80 has given the bus back");
            Assert.That(machine.Bus.ReadMemory(0x2001), Is.EqualTo(0x55));
            Assert.That(machine.Bus.ReadMemory(0x2000), Is.Zero);
            Assert.That(machine.MOS6502.TotalCycles, Is.EqualTo(clocks6502), "the 6502 stood still");

            machine.Run(1);
            Assert.That(machine.Bus.ReadMemory(0x2000), Is.EqualTo(1));
            Assert.That(machine.Bus.ReadMemory(0x2001), Is.EqualTo(0x55), "the Z80 stands still");

            machine.Run(100);
            Assert.That(card.IsOn, Is.True);
            Assert.That(machine.Bus.ReadMemory(0x2001), Is.EqualTo(0x66), "the Z80 went on where it stopped");
            Assert.That(machine.MOS6502.Registers.State.PC, Is.EqualTo(0x030A));
        }

        /// <summary>The Z80 has two clocks in each one of the 6502, and the chips of the machine get theirs.</summary>
        [Test]
        public void TheChips_GoOn_WhileTheZ80Runs()
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            LoadZ80(card, 0, 0x7F, 0x03, 0x18, 0xFC);       // LD A,A (4), INC BC (6), JR (12): 22 clocks
            machine.Bus.WriteMemory(Switch6502, 0);
            long tick = machine.DeviceScheduler!.CurrentTick;
            long clocks = card.Z80.TotalCycles;
            machine.Run(3 * 1000);
            Assert.That(card.Z80.TotalCycles - clocks, Is.EqualTo(22 * 1000));
            Assert.That(machine.DeviceScheduler.CurrentTick - tick, Is.EqualTo(11 * 1000));

            // An odd number of clocks is not lost: LD A,(HL) has 7.
            LoadZ80(card, 0, 0x7E, 0x18, 0xFD);
            card.Z80.Registers.State.PC = 0;
            tick = machine.DeviceScheduler.CurrentTick;
            machine.Run(2 * 1000);
            Assert.That(machine.DeviceScheduler.CurrentTick - tick, Is.EqualTo(19 * 1000 / 2));
        }

        /// <summary>RESET gives the bus to the 6502, and the Z80 begins at 0 the next time.</summary>
        [Test]
        public void Reset_GivesTheBusToThe6502()
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            LoadZ80(card, 0, 0, 0, 0, 0x18, 0xFE);
            machine.Bus.WriteMemory(Switch6502, 0);
            machine.Run(10);
            Assert.That(card.Z80.Registers.State.PC, Is.EqualTo(3));

            machine.Reset();
            Assert.That(card.IsOn, Is.False);
            Assert.That(card.Z80.Registers.State.PC, Is.Zero);
            long clocks = card.Z80.TotalCycles;
            Load(machine, Program6502, 0x4C, 0x00, 0x03);
            Go(machine, Program6502);
            machine.Run(10);
            Assert.That(card.Z80.TotalCycles, Is.EqualTo(clocks));
        }

        /// <summary>A card that is taken out while its Z80 has the bus gives it back.</summary>
        [Test]
        public void TakenOut_The6502HasTheBus()
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            machine.Bus.WriteMemory(Switch6502, 0);
            Assert.That(machine.GetDebuggableCpus(), Has.Count.EqualTo(2));
            machine.InstallCard(4, new MockingboardCard());
            Assert.That(card.IsOn, Is.False);
            Assert.That(machine.GetDebuggableCpus(), Has.Count.EqualTo(1));
            Load(machine, Program6502, 0xEE, 0x00, 0x20);
            Go(machine, Program6502);
            machine.Run(1);
            Assert.That(machine.Bus.ReadMemory(0x2000), Is.EqualTo(1));
        }

        /// <summary>The Z80 does not see an interrupt (its switches are off). The 6502 takes it when it has the bus.</summary>
        [Test]
        public void AnInterrupt_WaitsForThe6502()
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            MockingboardCard sound = new MockingboardCard();
            machine.InstallCard(5, sound);
            Load(machine, Program6502, 0x58, 0x8D, 0x00, 0xC4, 0xEA, 0xEA);     // CLI, STA $C400, NOP
            LoadZ80(card, 0, 0xFB, 0x04, 0x10, 0xFE, 0x32, 0x00, 0xE4);         // EI, INC B, DJNZ to itself, LD (0E400H),A
            card.Z80.Registers.State.B = 0xFE;
            Go(machine, Program6502);
            machine.Run(2);
            Assert.That(card.IsOn, Is.True);

            // Timer 1 of the first 6522 runs out while the Z80 counts.
            machine.Bus.WriteMemory(0xC50E, 0xC0);
            machine.Bus.WriteMemory(0xC504, 0x20);
            machine.Bus.WriteMemory(0xC505, 0x00);
            machine.Run(200);
            Assert.That(machine.MOS6502.Registers.ReadIrqFlag(IrqType.IRQ), Is.True, "the line is pulled");
            Assert.That(card.IsOn, Is.True);
            Assert.That(card.Z80.Registers.State.PC, Is.EqualTo(2));

            while (card.IsOn) machine.Run(1);
            byte stack = (byte)machine.MOS6502.Registers.State.SP;
            machine.Run(1);
            Assert.That((byte)machine.MOS6502.Registers.State.SP, Is.EqualTo((byte)(stack - 3)), "the 6502 has taken it");
        }

        /// <summary>IN and OUT reach memory: the card does not look at the line that tells them apart.</summary>
        [Test]
        public void InAndOut_ReachMemory()
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            LoadZ80(card, 0, 0x01, 0x00, 0x10, 0x3E, 0x77, 0xED, 0x79, 0x3C, 0xED, 0x78);   // LD BC,1000H; LD A,77H; OUT (C),A; INC A; IN A,(C)
            machine.Bus.WriteMemory(Switch6502, 0);
            machine.Run(5);
            Assert.That(machine.Bus.ReadMemory(0x2000), Is.EqualTo(0x77));
            Assert.That(card.Z80.Registers.State.A, Is.EqualTo(0x77));
        }

        /// <summary>Breakpoints on the address the program uses, and on an instruction, while each processor has the bus.</summary>
        /// <param name="z80">True for the Z80, false for the 6502.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void ALogicalBreakpoint_StopsTheMachine(bool z80)
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            if (z80)
            {
                machine.Bus.WriteMemory(Switch6502, 0);
                LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, card.Z80, LogicalAccessProgram.For8080(ProgramZ80, 0x1000));
                Assert.That(card.IsOn, Is.True);
            }
            else
            {
                LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For6502(Program6502, 0x2000));
                Assert.That(card.IsOn, Is.False);
            }
        }

        /// <summary>A stop of the card's Z80 holds everything in the Apple, whatever break point it was.</summary>
        [Test]
        public void ABreakpointOfTheZ80_StopsTheWholeMachine()
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            machine.Bus.WriteMemory(Switch6502, 0);
            WholeMachineStopsCheck.Run(machine, card.Z80, AccessLoop.For8080(ProgramZ80, 0x1000), address => address + 0x1000);
        }

        /// <summary>
        /// A physical address is one on the bus of the Apple, whichever processor uses it: a breakpoint there stops the
        /// machine for the debugger of either one.
        /// </summary>
        /// <param name="z80Runs">True when the Z80 has the bus, false when the 6502 has it.</param>
        /// <param name="z80Debugged">True when the breakpoint is set in the debugger of the Z80.</param>
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void APhysicalBreakpoint_StopsTheMachine(bool z80Runs, bool z80Debugged)
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            LogicalAccessProgram program = z80Runs ? LogicalAccessProgram.For8080(ProgramZ80, 0x1000) : LogicalAccessProgram.For6502(Program6502, 0x2000);
            CpuBase runs = z80Runs ? card.Z80 : machine.Cpu;
            CpuBase debugged = z80Debugged ? card.Z80 : machine.Cpu;
            for (int i = 0; i < program.Bytes.Length; i++) runs.WriteByteForDebugger(program.Code + (uint)i, program.Bytes[i]);
            if (z80Runs) machine.Bus.WriteMemory(Switch6502, 0);
            Assert.That(runs.TryGotoAddress(program.Code, out string? error), Is.True, error);

            using DapDebugSession session = new DapDebugSession();
            if (z80Debugged) session.AttachToCpu(machine, card.Z80);
            else session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            List<string?> stops = new List<string?>();
            client.Stopped += body => { if (body.Reason == DapStopReason.DataBreakpoint) stops.Add(body.Description); };

            // The address the Z80 uses is not the one on the bus.
            client.SetDataBreakpoints(At(z80Runs ? 0x1000u : 0x3000u), At(0x2000));
            machine.Run(50);
            Assert.That(stops, Has.Count.EqualTo(1));
            Assert.That(stops[0], Does.Contain("0x2000"));
            Assert.That(debugged.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(machine.IsCpuAtDebugStop, Is.True);
            Assert.That(runs.CpuRegisters!.PC, Is.EqualTo(program.AfterWrite), "nothing ran after the write");

            client.SetDataBreakpoints();
            debugged.ClearStopMode();
            Assert.That(machine.IsCpuAtDebugStop, Is.False);
            Assert.That(machine.Run(50), Is.EqualTo(50));
            Assert.That(runs.CpuRegisters.PC, Is.EqualTo(program.End));
        }

        /// <summary>
        /// One connection for both processors. A break point on an instruction of the Z80 stops the Z80; its physical
        /// address is the one on the bus of the Apple.
        /// </summary>
        /// <param name="reference">The break point.</param>
        /// <param name="stops">False for the Z80's own address given as a physical one.</param>
        [TestCase("z80/0x0106", true)]
        [TestCase("z80/phys:0x1106", true)]
        [TestCase("z80/phys:0x0106", false)]
        public void OneConnection_AnInstructionOfTheZ80(string reference, bool stops)
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            LogicalAccessProgram program = LogicalAccessProgram.For8080(ProgramZ80, 0x1000);
            LoadZ80(card, program.Code, program.Bytes);
            Assert.That(card.Z80.TryGotoAddress(program.Code, out string? error), Is.True, error);
            machine.Bus.WriteMemory(Switch6502, 0);

            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            Breakpoint set = client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = reference }).Breakpoints[0];
            Assert.That(set.Verified, Is.True, set.Message);
            Assert.That(set.Processor, Is.EqualTo("z80"));

            machine.Run(50);
            Assert.That(card.Z80.StopMode, Is.EqualTo(stops ? StopMode.PAUSED : StopMode.NONE));
            Assert.That(card.Z80.CpuRegisters!.PC, Is.EqualTo(stops ? program.AfterWrite : program.End));

            client.Continue();
            Assert.That(machine.Run(50), Is.EqualTo(50));
            Assert.That(card.Z80.CpuRegisters.PC, Is.EqualTo(program.End));
        }

        /// <summary>
        /// A physical data break point that names a processor stops only for that one. Both write to 2000 of the Apple.
        /// </summary>
        /// <param name="processor">The processor in the break point.</param>
        /// <param name="z80Runs">True when the Z80 has the bus.</param>
        [TestCase("6502", false)]
        [TestCase("6502", true)]
        [TestCase("z80", false)]
        [TestCase("z80", true)]
        public void OneConnection_DataOfOneProcessor(string processor, bool z80Runs)
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            LogicalAccessProgram program = z80Runs ? LogicalAccessProgram.For8080(ProgramZ80, 0x1000) : LogicalAccessProgram.For6502(Program6502, 0x2000);
            CpuBase runs = z80Runs ? card.Z80 : machine.Cpu;
            for (int i = 0; i < program.Bytes.Length; i++) runs.WriteByteForDebugger(program.Code + (uint)i, program.Bytes[i]);
            if (z80Runs) machine.Bus.WriteMemory(Switch6502, 0);
            Assert.That(runs.TryGotoAddress(program.Code, out string? error), Is.True, error);

            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            DataBreakpoint data = At(0x2000);
            data.Processor = processor;
            Breakpoint set = client.SetDataBreakpoints(data).Breakpoints[0];
            Assert.That(set.Verified, Is.True, set.Message);

            machine.Run(50);
            bool stops = processor == (z80Runs ? "z80" : "6502");
            Assert.That(machine.IsCpuAtDebugStop, Is.EqualTo(stops));
            Assert.That(runs.CpuRegisters!.PC, Is.EqualTo(stops ? program.AfterWrite : program.End));
        }

        /// <summary>A pause asked for on the processor that waits stops the machine too.</summary>
        /// <param name="z80Runs">True when the Z80 has the bus.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void APause_OfTheOtherProcessor_StopsTheMachine(bool z80Runs)
        {
            AppleIIPlusMachine machine = PlugIn(out SoftCard card);
            Load(machine, Program6502, 0x4C, 0x00, 0x03);
            LoadZ80(card, 0, 0x18, 0xFE);
            Go(machine, Program6502);
            if (z80Runs) machine.Bus.WriteMemory(Switch6502, 0);
            CpuBase other = z80Runs ? machine.Cpu : card.Z80;
            other.EnterStopMode(StopMode.PAUSED, "user pause");
            Assert.That(machine.IsCpuAtDebugStop, Is.True);
            Assert.That(machine.Run(100), Is.Zero);
            WholeMachineStopsCheck.StandsStill(machine);
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            other.ClearStopMode();
            Assert.That(machine.Run(100), Is.EqualTo(100));
        }

        /// <summary>The setting puts the card in the slot, and the debugger finds both processors.</summary>
        [Test]
        public void TheSetting_PutsTheCardIn()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            machine.ConfigureFromArgs(new[] { "--slot4=softcard" });
            Assert.That(machine.Slots.CardInSlot(4), Is.InstanceOf<SoftCard>());
            IReadOnlyList<DebuggableCpu> cpus = machine.GetDebuggableCpus();
            Assert.That(cpus, Has.Count.EqualTo(2));
            Assert.That(cpus[0].Cpu, Is.SameAs(machine.Cpu));
            Assert.That(cpus[0].IsPrimary, Is.True);
            Assert.That(cpus[1].Name, Is.EqualTo("z80"));
            Assert.That(cpus[1].Cpu, Is.SameAs(((SoftCard)machine.Slots.CardInSlot(4)!).Z80));
            Assert.That(cpus[1].ClockHz, Is.EqualTo(2_041_000).Within(1_000));
        }

        /// <summary>CP/M starts from the disk of the card, lists it and runs a program from it.</summary>
        /// <param name="model">The model.</param>
        /// <param name="slot">The slot of the card.</param>
        [TestCase(AppleIIModel.AppleII, 4)]
        [TestCase(AppleIIModel.AppleIIPlus, 4)]
        [TestCase(AppleIIModel.AppleIIPlus, 7)]
        [TestCase(AppleIIModel.AppleIIJPlus, 4)]
        [TestCase(AppleIIModel.AppleIIe, 4)]
        [TestCase(AppleIIModel.AppleIIeEnhanced, 4)]
        public void Cpm_Starts_AndRunsAProgram(AppleIIModel model, int slot)
        {
            if (!File.Exists(AppleIIFiles.CpmDisk)) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.CpmDisk));
            AppleIIMachine machine = AppleIIBasic.Start(AppleIIBasic.Create(model).GetType());
            machine.InstallCard(slot, new SoftCard());
            Assert.That(machine.LoadDisk(File.ReadAllBytes(AppleIIFiles.CpmDisk), prodosOrder: false), Is.True);
            machine.ColdReset();
            machine.Run(3_000_000);
            if (model == AppleIIModel.AppleII) AppleIIBasic.Type(machine, "C600G\r");
            machine.Run(20_000_000);
            Assert.That(Screen(machine), Does.Contain("44K").And.Contain("A>"));

            AppleIIBasic.Type(machine, "DIR\r");
            Assert.That(Screen(machine), Does.Contain("MBASIC").And.Contain("STAT"));

            AppleIIBasic.Type(machine, "STAT\r");
            Assert.That(Screen(machine), Does.Match("(?i)A: R/W, SPACE: +[0-9]+K"));
        }

        /// <summary>CP/M finds the Videoterm by itself and shows its text in 80 columns.</summary>
        [Test]
        public void Cpm_UsesTheVideoterm()
        {
            if (!File.Exists(AppleIIFiles.CpmDisk)) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.CpmDisk));
            string rom = AppleIIFiles.Rom("Videx Videoterm ROM 2.4.bin");
            string characters = AppleIIFiles.Rom("Videx Videoterm Character ROM Normal.bin");
            if (!File.Exists(rom) || !File.Exists(characters)) Assert.Ignore(AppleIIFiles.Missing(rom));
            AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIPlusMachine));
            machine.InstallCard(3, new VideotermCard(File.ReadAllBytes(rom), File.ReadAllBytes(characters), null));
            machine.InstallCard(4, new SoftCard());
            Assert.That(machine.LoadDisk(File.ReadAllBytes(AppleIIFiles.CpmDisk), prodosOrder: false), Is.True);
            machine.ColdReset();
            machine.Run(23_000_000);
            AppleIIBasic.Type(machine, "DIR\r");
            Assert.That(machine.ReadScreenText()[0], Has.Length.EqualTo(80));
            Assert.That(Screen(machine), Does.Contain("A: FORMAT   COM : COPY     COM : MBASIC   COM : GBASIC   COM"));
        }

        private static string Screen(AppleIIMachine machine) => string.Join("\n", machine.ReadScreenText());

        private static AppleIIPlusMachine PlugIn(out SoftCard card)
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            card = new SoftCard();
            machine.InstallCard(4, card);
            machine.Cpu.TurboMode = true;
            card.Z80.Reset();
            return machine;
        }

        private static void Load(AppleIIMachine machine, uint address, params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) machine.Bus.WriteMemory(address + (uint)i, program[i]);
        }

        private static void LoadZ80(SoftCard card, uint address, params byte[] program)
        {
            for (int i = 0; i < program.Length; i++) card.Z80.Bus.WriteMemory(address + (uint)i, program[i]);
        }

        private static void Go(AppleIIMachine machine, uint address) => machine.MOS6502.Registers.State.PC = (ushort)address;

        private static DataBreakpoint At(uint address)
            => new DataBreakpoint { DataId = "phys:0x" + address.ToString("X"), AccessType = DapDataAccessType.Write };
    }
}
