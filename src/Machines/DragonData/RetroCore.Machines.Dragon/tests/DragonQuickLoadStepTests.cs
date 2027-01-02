//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Testing;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Quick load on the Dragon 32 and the Dragon 64: each of the four ROM tape routines done in one step leaves the
    /// machine as the ROM leaves it, and whole loads give the same memory with the setting on and off.
    /// </summary>
    /// <remarks>
    /// The routines and their addresses are from the Dragon ROM disassembly, https://github.com/prime6809/DragonRom
    /// (DragonROM.asm): CasBitIn $BDA5, CasByteIn $BDAD, the LDX of CasMotorOn $BDD7 and the loop of CasReadLeader
    /// $BDED in the Dragon 32 ROM. The checks themselves are shared with the Color Computer
    /// (<see cref="CasQuickLoadCheck"/>).
    /// </remarks>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Cassette")]
    public class DragonQuickLoadStepTests
    {
        private const string Dragon32 = "dragon32";
        private const string Dragon64Map32 = "dragon64, 32K map";
        private const string Dragon64Map64 = "dragon64, 64K map";

        private const ushort LoadAddress = 0x3000;

        // The MC6809 clock of both Dragons: 14.31818 MHz divided by 16.
        private const double ClockHz = 894_886.0;

        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the standard text when
        /// a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            TestRoms.Require(typeof(Dragon32Machine));
            TestRoms.Require(typeof(Dragon64Machine));
        }

        /// <summary>
        /// The four routines are found, through the jump table of each ROM, at the addresses of the listing.
        /// </summary>
        /// <param name="which">
        /// The machine and its map.
        /// </param>
        /// <param name="bitIn">
        /// The address of CasBitIn.
        /// </param>
        /// <param name="byteIn">
        /// The address of CasByteIn.
        /// </param>
        /// <param name="motorDelay">
        /// The address of the LDX in CasMotorOn.
        /// </param>
        /// <param name="leaderSearch">
        /// The address of the loop of CasReadLeader.
        /// </param>
        [TestCase(Dragon32, 0xBDA5, 0xBDAD, 0xBDD7, 0xBDED)]
        [TestCase(Dragon64Map32, 0xBDA5, 0xBDAD, 0xBDD7, 0xBDED)]
        [TestCase(Dragon64Map64, 0xFCAA, 0xFCB2, 0xFCDC, 0xFCF2)]
        public void Routines_AreFoundAtTheAddressesOfTheListing(string which, int bitIn, int byteIn, int motorDelay, int leaderSearch)
        {
            CasRomRoutines? routines = Maker(which)().Loader.Routines;
            Assert.That(routines, Is.Not.Null);
            Assert.That(routines!.BitIn, Is.EqualTo(bitIn), "bit in");
            Assert.That(routines.ByteIn, Is.EqualTo(byteIn), "byte in");
            Assert.That(routines.MotorDelay, Is.EqualTo(motorDelay), "motor delay");
            Assert.That(routines.LeaderSearch, Is.EqualTo(leaderSearch), "leader search");
        }

        /// <summary>
        /// A ROM with one other byte in a tape routine gets no description, so nothing of it is stepped over.
        /// </summary>
        /// <param name="address">
        /// The address of the byte that is changed: inside bit in, byte in, the half cycle timers, CasMotorOn, the
        /// leader search and the delay loop.
        /// </param>
        [TestCase(0xBD90)]
        [TestCase(0xBDB0)]
        [TestCase(0xBDC4)]
        [TestCase(0xBDD8)]
        [TestCase(0xBE00)]
        [TestCase(0xBBC9)]
        public void RomWithOtherBytes_HasNoRoutines(int address)
        {
            byte[] rom = (byte[])TestRoms.Bytes(typeof(Dragon32Machine), "system").Clone();
            Assert.That(CasRomRoutines.ForDragonBasic(rom, 0x8000), Is.Not.Null, "the ROM as it is");
            rom[address - 0x8000] ^= 0x01;
            Assert.That(CasRomRoutines.ForDragonBasic(rom, 0x8000), Is.Null, "the ROM with $" + address.ToString("X4") + " changed");
        }

        /// <summary>
        /// The read of a byte in one step leaves the machine as the ROM's CasByteIn leaves it, for both values of the
        /// phase byte: 100 calls each.
        /// </summary>
        /// <param name="which">
        /// The machine and its map.
        /// </param>
        /// <param name="phase">
        /// The phase byte: 0, or $60 as the Dragon's leader search stores it.
        /// </param>
        [TestCase(Dragon32, 0x00)]
        [TestCase(Dragon32, 0x60)]
        [TestCase(Dragon64Map32, 0x00)]
        [TestCase(Dragon64Map64, 0x60)]
        public void ByteIn_LeavesSameStateAsRom(string which, int phase)
        {
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("BYTES", CasQuickLoadCheck.TestProgram(300), LoadAddress);
            CasQuickLoadCheck.LeavesSameStateAsRom(Maker(which), CasRomSteps.Byte, tape, 100, (byte)phase, true);
        }

        /// <summary>
        /// The read of a bit in one step, checked on the Dragon 64 in both maps as well (the Dragon 32 has
        /// <c>BitIn_LeavesSameStateAsRom</c> of the other fixture).
        /// </summary>
        /// <param name="which">
        /// The machine and its map.
        /// </param>
        /// <param name="phase">
        /// The phase byte.
        /// </param>
        [TestCase(Dragon32, 0x60)]
        [TestCase(Dragon64Map32, 0x00)]
        [TestCase(Dragon64Map64, 0x00)]
        [TestCase(Dragon64Map64, 0x60)]
        public void BitIn_LeavesSameStateAsRom(string which, int phase)
        {
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("BITS", CasQuickLoadCheck.TestProgram(300), LoadAddress);
            CasQuickLoadCheck.LeavesSameStateAsRom(Maker(which), CasRomSteps.Bit, tape, 200, (byte)phase, true);
        }

        /// <summary>
        /// The wait after motor on in one step leaves the machine as the ROM's count-down leaves it: X and the flags,
        /// the count in memory untouched, and the tape as far on as the loop takes, so that the bits read after it are
        /// the same.
        /// </summary>
        /// <param name="which">
        /// The machine and its map.
        /// </param>
        [TestCase(Dragon32)]
        [TestCase(Dragon64Map32)]
        [TestCase(Dragon64Map64)]
        public void MotorDelay_LeavesSameStateAsRom(string which)
        {
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("DELAY", CasQuickLoadCheck.TestProgram(300), LoadAddress);
            QuickLoadMachine quick = CasQuickLoadCheck.LeavesSameStateAsRom(Maker(which), CasRomSteps.MotorDelay, tape, 3, null, false);

            // CasMotorDelay ($95:96) is read, never written: $DA5C, as the ROM sets it at start-up.
            Assert.That(quick.Machine.Bus.ReadMemory(0x95), Is.EqualTo(0xDA));
            Assert.That(quick.Machine.Bus.ReadMemory(0x96), Is.EqualTo(0x5C));
        }

        /// <summary>
        /// The search for the leader in one step leaves the machine as the ROM's loop leaves it, started in the
        /// silence after the motor start and started in the middle of a leader, and with a recorder that turns the
        /// signal over: the search then ends through its other end and stores the other phase byte.
        /// </summary>
        /// <param name="which">
        /// The machine and its map.
        /// </param>
        [TestCase(Dragon32)]
        [TestCase(Dragon64Map32)]
        [TestCase(Dragon64Map64)]
        public void LeaderSearch_LeavesSameStateAsRom(string which)
        {
            byte[] file = CasQuickLoadCheck.MachineCodeTape("LEADER", CasQuickLoadCheck.TestProgram(300), LoadAddress);
            QuickLoadMachine straight = CasQuickLoadCheck.LeavesSameStateAsRom(Maker(which), CasRomSteps.Leader, file, 1, null, false);
            QuickLoadMachine turned = CasQuickLoadCheck.LeavesSameStateAsRom(Maker(which), CasRomSteps.Leader, file, 1, null, false, turnedOver: true);
            CasQuickLoadCheck.LeavesSameStateAsRom(Maker(which), CasRomSteps.Leader, file, 1, null, true);
            CasQuickLoadCheck.LeavesSameStateAsRom(Maker(which), CasRomSteps.Leader, file, 1, null, true, turnedOver: true);

            // The first end of the loop leaves $60 in A (INC, CMPA #$60), the second end 0 (DEC, ADDA #$60).
            Assert.That(straight.Machine.Bus.ReadMemory(CasQuickLoadCheck.PhaseAddress), Is.EqualTo(0x60), "phase of a signal that is not turned over");
            Assert.That(turned.Machine.Bus.ReadMemory(CasQuickLoadCheck.PhaseAddress), Is.EqualTo(0x00), "phase of a signal that is turned over");
        }

        /// <summary>
        /// A tape that ends inside a routine: the step ends, the CPU stands inside the ROM routine in a state the ROM's
        /// own instructions reach, and the ROM goes on from there.
        /// </summary>
        /// <param name="step">
        /// The routine.
        /// </param>
        /// <param name="tapeBytes">
        /// The length of the tape, all leader bytes: too short for the routine to finish.
        /// </param>
        [TestCase(CasRomSteps.Bit, 12)]
        [TestCase(CasRomSteps.Byte, 12)]
        [TestCase(CasRomSteps.Byte, 13)]
        [TestCase(CasRomSteps.Leader, 12)]
        public void TapeEndsInsideRoutine_IsGivenBackToTheRom(CasRomSteps step, int tapeBytes)
        {
            CasQuickLoadCheck.TapeEndInsideIsGivenBackToRom(Maker(Dragon32), step, CasQuickLoadCheck.Leader(tapeBytes));
        }

        /// <summary>
        /// CLOADM gives the same bytes in memory with quick load on and off, on each machine.
        /// </summary>
        /// <remarks>
        /// In the 64K map of the Dragon 64 the BASIC that loads is the copy of the second ROM in RAM.
        /// </remarks>
        /// <param name="which">
        /// The machine and its map.
        /// </param>
        /// <param name="quickLoad">
        /// The quick-load setting.
        /// </param>
        [TestCase(Dragon32, false)]
        [TestCase(Dragon32, true)]
        [TestCase(Dragon64Map32, false)]
        [TestCase(Dragon64Map32, true)]
        [TestCase(Dragon64Map64, false)]
        [TestCase(Dragon64Map64, true)]
        public void Cloadm_LoadsTheProgram(string which, bool quickLoad)
        {
            byte[] program = CasQuickLoadCheck.TestProgram(3000);
            QuickLoadMachine machine = Maker(which)();
            machine.SetQuickLoad(quickLoad);
            CasQuickLoadCheck.LoadMachineCode(machine, CasQuickLoadCheck.MachineCodeTape("WHOLE", program, LoadAddress), program, LoadAddress);
        }

        /// <summary>
        /// In the 64K map the BASIC is in RAM, where a program can change it: a tape routine with one other byte is
        /// not done in one step, the CPU runs what is there.
        /// </summary>
        [Test]
        public void RoutineChangedInRam_IsRunByTheCpu()
        {
            const ushort Stack = 0x3E00;
            const ushort ReturnTo = 0x3010;
            QuickLoadMachine machine = MakeDragon64In64KMode();
            machine.SetQuickLoad(true);
            CasQuickLoadCheck.PutTapeIn(machine, CasQuickLoadCheck.MachineCodeTape("RAM", CasQuickLoadCheck.TestProgram(300), LoadAddress));
            RetroCore.Abstractions.ISystemBus bus = machine.Machine.Bus;
            bus.WriteMemory(0xFF21, (byte)(bus.ReadMemory(0xFF21) | 0x08));   // the motor relay: the tape plays
            Assert.That(machine.Cassette.IsPlaying, Is.True, "the tape plays");
            ushort bitIn = machine.Loader.Routines!.BitIn;

            // The routine as the bootstrap copied it: one step, and the CPU is back at the caller.
            CallBitIn(machine, bitIn, Stack, ReturnTo);
            Assert.That(machine.Machine.Run(1), Is.EqualTo(1));
            Assert.That(machine.Cpu.Registers.PC, Is.EqualTo((uint)ReturnTo), "the unchanged routine is done in one step");

            // DECB ($5A) at the fifth byte of CasBitIn made INCB ($5C): the CPU runs the BSR the routine starts
            // with, and stands inside the read routine in front of CasBitIn.
            Assert.That(bus.ReadMemory((uint)(bitIn + 4)), Is.EqualTo(0x5A), "DECB, as in the listing");
            bus.WriteMemory((uint)(bitIn + 4), 0x5C);
            CallBitIn(machine, bitIn, Stack, ReturnTo);
            Assert.That(machine.Machine.Run(1), Is.EqualTo(1));
            Assert.That(machine.Cpu.Registers.PC, Is.LessThan((uint)bitIn).And.GreaterThanOrEqualTo((uint)(bitIn - 0x1B)),
                "the changed routine is run by the CPU, instruction by instruction");
        }

        /// <summary>
        /// A program saved as text with gaps, where the computer starts the motor once for every block, loads to the
        /// same BASIC program with quick load on and off.
        /// </summary>
        [Test]
        public void Cload_TapeWithGaps_SameProgramBothWays()
        {
            byte[] tape = CasQuickLoadCheck.TextTapeWithGaps("GAPS", GapProgramText(), 200);

            QuickLoadMachine off = Maker(Dragon32)();
            CasQuickLoadCheck.PutTapeIn(off, tape);
            long slow = CasQuickLoadCheck.LoadFromTape(off, "CLOAD\r", false, out int startsOff);

            QuickLoadMachine on = Maker(Dragon32)();
            on.SetQuickLoad(true);
            CasQuickLoadCheck.PutTapeIn(on, tape);
            long quick = CasQuickLoadCheck.LoadFromTape(on, "CLOAD\r", false, out int startsOn);

            TestContext.Out.WriteLine("Dragon 32, text tape with gaps: " + startsOff.ToString() + " motor starts; quick load off "
                + (slow / ClockHz).ToString("F2") + " machine seconds, on " + (quick / ClockHz).ToString("F2"));
            Assert.That(startsOff, Is.GreaterThanOrEqualTo(4), "the motor starts for the name block and for every block");
            Assert.That(startsOn, Is.EqualTo(startsOff), "motor starts with quick load on");
            byte[] program = CasQuickLoadCheck.BasicProgram(off.Machine);
            Assert.That(program.Length, Is.GreaterThan(400), "the whole program came in");
            Assert.That(CasQuickLoadCheck.BasicProgram(on.Machine), Is.EqualTo(program));
            Assert.That(quick, Is.LessThan(slow / 4), "the waits and leaders of every block are done in one step");
        }

        /// <summary>
        /// A tape that is cut off inside a data block does not hang the machine with quick load on.
        /// </summary>
        [Test]
        public void Cloadm_TapeEndsEarly_DoesNotHang()
        {
            byte[] whole = CasQuickLoadCheck.MachineCodeTape("CUT", CasQuickLoadCheck.TestProgram(2000), LoadAddress);
            byte[] cut = whole.AsSpan(0, whole.Length - 700).ToArray();
            CasQuickLoadCheck.LoadOfCutTapeDoesNotHang(Maker(Dragon32), cut);
        }

        /// <summary>
        /// Quick load switched on and off again and again while a load runs: the program still loads.
        /// </summary>
        [Test]
        public void Cloadm_SettingSwitchedWhileLoading_LoadsTheProgram()
        {
            byte[] program = CasQuickLoadCheck.TestProgram(3000);
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("SWITCH", program, LoadAddress);
            CasQuickLoadCheck.LoadMachineCode(Maker(Dragon32)(), tape, program, LoadAddress, toggleQuickLoad: true);
        }

        /// <summary>
        /// With quick load on, a breakpoint inside a ROM tape routine stops the machine: while the debugger has a
        /// breakpoint the ROM runs its routines itself.
        /// </summary>
        [Test]
        public void Breakpoint_InsideStepOverRoutine_StopsTheMachine()
        {
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("BREAK", CasQuickLoadCheck.TestProgram(600), LoadAddress);
            CasQuickLoadCheck.BreakpointInsideRoutineStops(Maker(Dragon32), tape);
        }

        /// <summary>
        /// The gain in machine time, printed and pinned: CLOADM of a 16 KB program with quick load off, with only the
        /// bit read done in one step, and with all four routines.
        /// </summary>
        /// <param name="which">
        /// The machine and its map.
        /// </param>
        [TestCase(Dragon32)]
        [TestCase(Dragon64Map32)]
        [TestCase(Dragon64Map64)]
        public void Cloadm_16KB_MachineSecondsOfTheThreeWays(string which)
        {
            byte[] program = CasQuickLoadCheck.TestProgram(16384);
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("SIXTEEN", program, LoadAddress);
            long off = CasQuickLoadCheck.LoadTimes(Maker(which), tape, program, LoadAddress, out long bitOnly, out long all);
            TestContext.Out.WriteLine(which + ", CLOADM of 16384 bytes, machine seconds at 0.894886 MHz: quick load off "
                + (off / ClockHz).ToString("F2") + ", bit read only " + (bitOnly / ClockHz).ToString("F2") + ", all four "
                + (all / ClockHz).ToString("F2"));
            Assert.That(bitOnly, Is.LessThan(off / 2), "the bit read alone");
            Assert.That(all, Is.LessThan(bitOnly / 2), "all four against the bit read alone");
        }

        // A BASIC program as text, about 600 characters in lines of different length.
        private static string GapProgramText()
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            for (int line = 1; line <= 24; line++)
            {
                text.Append((line * 10).ToString()).Append(" PRINT \"LINE ").Append(line.ToString()).Append("\":A=A+").Append(line.ToString()).Append('\r');
            }

            return text.ToString();
        }

        private static QuickLoadMachineMaker Maker(string which)
        {
            return which switch
            {
                Dragon32 => MakeDragon32,
                Dragon64Map32 => MakeDragon64,
                Dragon64Map64 => MakeDragon64In64KMode,
                _ => throw new ArgumentException(which, nameof(which)),
            };
        }

        // Puts the CPU at the first instruction of CasBitIn, called from returnTo, with IRQ and FIRQ masked as
        // every caller in the ROM has them.
        private static void CallBitIn(QuickLoadMachine machine, ushort bitIn, ushort stack, ushort returnTo)
        {
            machine.Machine.Bus.WriteMemory(stack, (byte)(returnTo >> 8));
            machine.Machine.Bus.WriteMemory((uint)(stack + 1), (byte)(returnTo & 0xFF));
            RetroCore.CPU.MC6809.MC6809Registers regs = machine.Cpu.Registers;
            regs.S = stack;
            regs.SetFlagsFromByte((byte)(regs.CalculateFlagsToByte() | 0x50));
            regs.PC = bitIn;
        }

        private static QuickLoadMachine MakeDragon32()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Cpu6809.TurboMode = true;
            machine.ColdReset();
            CasQuickLoadCheck.RunFrames(machine, 150);
            return new QuickLoadMachine(machine, machine.Cassette, machine.QuickLoader);
        }

        private static QuickLoadMachine MakeDragon64()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Cpu6809.TurboMode = true;
            machine.ColdReset();
            CasQuickLoadCheck.RunFrames(machine, 150);
            return new QuickLoadMachine(machine, machine.Cassette, machine.QuickLoader);
        }

        // The 64K mode as the user starts it: EXEC 48000, which copies the second ROM to RAM at $C000 and runs its
        // BASIC from there in the all-RAM map ("Inside the Dragon", 1983, pages 333 and 334). The bootstrap leaves
        // PB2 of PIA1 an output and low, the second ROM selected.
        private static QuickLoadMachine MakeDragon64In64KMode()
        {
            QuickLoadMachine machine = MakeDragon64();
            Dragon64Machine dragon = (Dragon64Machine)machine.Machine;
            CasQuickLoadCheck.Enter(dragon, "EXEC 48000\r");
            bool started = false;
            for (int wait = 0; wait < 60 && !started; wait++)
            {
                CasQuickLoadCheck.RunFrames(dragon, 10);
                // The start message of the second ROM begins "(C) 1983" (its bytes from offset $3433); the first ROM says 1982.
                started = dragon.ReadScreenText()[0].StartsWith("(C) 1983", StringComparison.Ordinal);
            }

            CasQuickLoadCheck.RunFrames(dragon, 20);
            Assert.That(started, Is.True, "the start message of the second ROM, after EXEC 48000");
            Assert.That(dragon.Rom32KModeActive, Is.False, "the second ROM is selected");
            return machine;
        }
    }
}
