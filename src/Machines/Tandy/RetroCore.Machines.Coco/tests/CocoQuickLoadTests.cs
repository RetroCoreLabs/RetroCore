//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Testing;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Quick load on the three Color Computers: the setting is there and off by default, each of the four ROM tape
    /// routines done in one step leaves the machine as the ROM leaves it, and whole loads give the same memory with
    /// the setting on and off.
    /// </summary>
    /// <remarks>
    /// The routines and their addresses are from "Color BASIC Unravelled II" (Spectral Associates, 1984, revised
    /// 1999), the listing of Color BASIC 1.2, pages B11 to B13: bit in LA755, byte in LA749, the wait after motor on
    /// LA7D1 and the loop of the leader search LA782. The checks themselves are shared with the Dragon
    /// (<see cref="CasQuickLoadCheck"/>).
    /// </remarks>
    [TestFixture]
    [Category("Coco")]
    [Category("Cassette")]
    public sealed class CocoQuickLoadTests
    {
        // Free memory on all three models: the Color Computer 1 has 16 KB.
        private const ushort LoadAddress = 0x2000;

        // The MC6809 clock of the Color Computers: 14.31818 MHz divided by 16.
        private const double ClockHz = 894_886.0;

        /// <summary>
        /// The setting is listed on each model, with the same name and description as on the Dragon, and is off when
        /// nothing is chosen.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(Coco1Machine))]
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void QuickLoadOption_IsListed_AndOffByDefault(Type model)
        {
            System.Collections.Generic.IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(model);
            MachineOptionDescriptor? quick = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == CasRomQuickLoader.OptionName)
                {
                    quick = options[i];
                }
            }

            Assert.That(quick, Is.Not.Null, "the quick-load option is listed");
            Assert.That(quick!.Kind, Is.EqualTo(MachineOptionKind.Bool));
            Assert.That(quick.Default, Is.EqualTo("false"));
            Assert.That(quick.Description, Is.EqualTo(CasRomQuickLoader.OptionDescription));

            CocoMachineBase machine = (CocoMachineBase)Maker(model)().Machine;
            Assert.That(machine.QuickLoad, Is.False, "off when nothing is chosen");
            ((IConfigurableMachine)machine).ConfigureFromArgs(new[] { "--quick-load=true" });
            Assert.That(machine.QuickLoad, Is.True, "switched on by the setting");
        }

        /// <summary>
        /// The four routines are found, through the address of the motor routine in the ROM, at the addresses of the
        /// listing, on each model.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(Coco1Machine))]
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void Routines_AreFoundAtTheAddressesOfTheListing(Type model)
        {
            CasRomRoutines? routines = Maker(model)().Loader.Routines;
            Assert.That(routines, Is.Not.Null);
            Assert.That(routines!.BitIn, Is.EqualTo(0xA755), "bit in");
            Assert.That(routines.ByteIn, Is.EqualTo(0xA749), "byte in");
            Assert.That(routines.MotorDelay, Is.EqualTo(0xA7D1), "motor delay");
            Assert.That(routines.LeaderSearch, Is.EqualTo(0xA782), "leader search");
        }

        /// <summary>
        /// A ROM with one other byte in a tape routine gets no description, so nothing of it is stepped over.
        /// </summary>
        /// <param name="address">
        /// The address of the byte that is changed: inside byte in, bit in, the half cycle timer, the leader search,
        /// the two measuring routines and the wait after motor on.
        /// </param>
        [TestCase(0xA74B)]
        [TestCase(0xA758)]
        [TestCase(0xA770)]
        [TestCase(0xA790)]
        [TestCase(0xA7A9)]
        [TestCase(0xA7B0)]
        [TestCase(0xA7D4)]
        public void RomWithOtherBytes_HasNoRoutines(int address)
        {
            byte[] rom = (byte[])TestRoms.Bytes(typeof(Coco2Machine), "basic").Clone();
            int romBase = 0xC000 - rom.Length;
            Assert.That(CasRomRoutines.ForColorBasic(rom, romBase), Is.Not.Null, "the ROM as it is");
            rom[address - romBase] ^= 0x01;
            Assert.That(CasRomRoutines.ForColorBasic(rom, romBase), Is.Null, "the ROM with $" + address.ToString("X4") + " changed");
        }

        /// <summary>
        /// The read of a bit in one step leaves the machine as the ROM's routine leaves it, for both values of the
        /// phase byte: 200 calls each.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        /// <param name="phase">
        /// The phase byte.
        /// </param>
        [TestCase(typeof(Coco2Machine), 0x00)]
        [TestCase(typeof(Coco2Machine), 0xA0)]
        [TestCase(typeof(Coco1Machine), 0x00)]
        [TestCase(typeof(Coco3Machine), 0x00)]
        [TestCase(typeof(Coco3Machine), 0xA0)]
        public void BitIn_LeavesSameStateAsRom(Type model, int phase)
        {
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("BITS", CasQuickLoadCheck.TestProgram(300), LoadAddress);
            CasQuickLoadCheck.LeavesSameStateAsRom(Maker(model), CasRomSteps.Bit, tape, 200, (byte)phase, true);
        }

        /// <summary>
        /// The read of a byte in one step leaves the machine as the ROM's routine leaves it: 100 calls each.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        /// <param name="phase">
        /// The phase byte.
        /// </param>
        [TestCase(typeof(Coco2Machine), 0x00)]
        [TestCase(typeof(Coco2Machine), 0xA0)]
        [TestCase(typeof(Coco1Machine), 0xA0)]
        [TestCase(typeof(Coco3Machine), 0x00)]
        public void ByteIn_LeavesSameStateAsRom(Type model, int phase)
        {
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("BYTES", CasQuickLoadCheck.TestProgram(300), LoadAddress);
            CasQuickLoadCheck.LeavesSameStateAsRom(Maker(model), CasRomSteps.Byte, tape, 100, (byte)phase, true);
        }

        /// <summary>
        /// The wait after motor on in one step leaves the machine as the ROM's count-down leaves it, and the tape as
        /// far on as the 65536 turns of the loop take.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(Coco1Machine))]
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void MotorDelay_LeavesSameStateAsRom(Type model)
        {
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("DELAY", CasQuickLoadCheck.TestProgram(300), LoadAddress);
            QuickLoadMachine quick = CasQuickLoadCheck.LeavesSameStateAsRom(Maker(model), CasRomSteps.MotorDelay, tape, 3, null, false);

            // ZERO ($8A:8B) is read, never written: it stays 0, which gives 65536 turns.
            Assert.That(quick.Machine.Bus.ReadMemory(0x8A), Is.EqualTo(0x00));
            Assert.That(quick.Machine.Bus.ReadMemory(0x8B), Is.EqualTo(0x00));
        }

        /// <summary>
        /// The search for the leader in one step leaves the machine as the ROM's loop leaves it, started in the
        /// silence after the motor start and started in the middle of a leader, and with a recorder that turns the
        /// signal over: the search then ends through its other end and stores the other phase byte.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(Coco1Machine))]
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void LeaderSearch_LeavesSameStateAsRom(Type model)
        {
            byte[] file = CasQuickLoadCheck.MachineCodeTape("LEADER", CasQuickLoadCheck.TestProgram(300), LoadAddress);

            QuickLoadMachine straight = CasQuickLoadCheck.LeavesSameStateAsRom(Maker(model), CasRomSteps.Leader, file, 1, null, false);
            QuickLoadMachine turned = CasQuickLoadCheck.LeavesSameStateAsRom(Maker(model), CasRomSteps.Leader, file, 1, null, false, turnedOver: true);
            CasQuickLoadCheck.LeavesSameStateAsRom(Maker(model), CasRomSteps.Leader, file, 1, null, true);
            CasQuickLoadCheck.LeavesSameStateAsRom(Maker(model), CasRomSteps.Leader, file, 1, null, true, turnedOver: true);

            // The first end of the loop leaves $A0 in A (DEC, CMPA #$A0), the second end 0 (INC, SUBA #$60).
            Assert.That(straight.Machine.Bus.ReadMemory(CasQuickLoadCheck.PhaseAddress), Is.EqualTo(0xA0), "phase of a signal that is not turned over");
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
            CasQuickLoadCheck.TapeEndInsideIsGivenBackToRom(Maker(typeof(Coco2Machine)), step, CasQuickLoadCheck.Leader(tapeBytes));
        }

        /// <summary>
        /// CLOADM gives the same bytes in memory with quick load on and off, on each model.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        /// <param name="quickLoad">
        /// The quick-load setting.
        /// </param>
        [TestCase(typeof(Coco1Machine), false)]
        [TestCase(typeof(Coco1Machine), true)]
        [TestCase(typeof(Coco2Machine), false)]
        [TestCase(typeof(Coco2Machine), true)]
        [TestCase(typeof(Coco3Machine), false)]
        [TestCase(typeof(Coco3Machine), true)]
        public void Cloadm_LoadsTheProgram(Type model, bool quickLoad)
        {
            byte[] program = CasQuickLoadCheck.TestProgram(3000);
            QuickLoadMachine machine = Maker(model)();
            machine.SetQuickLoad(quickLoad);
            CasQuickLoadCheck.LoadMachineCode(machine, CasQuickLoadCheck.MachineCodeTape("WHOLE", program, LoadAddress), program, LoadAddress);
        }

        /// <summary>
        /// CLOADM of a tape with leaders of 24, 44 and 48 bytes loads with quick load on and off.
        /// </summary>
        /// <remarks>
        /// The search for the leader wants 96 patterns of a 1 and a 0 in a row ("Color BASIC Unravelled II", page
        /// B13, CASON: CMPA #-96), which is 192 bits, 24 bytes of $55. The ROM's wait after motor on is 65536 turns
        /// of 8 cycles, 0.586 second, and the tape gives no signal for that same time, so the ROM hears a leader
        /// from its first bit: 24 bytes are enough.
        /// </remarks>
        /// <param name="leaderLength">
        /// The number of leader bytes before each part of the tape.
        /// </param>
        /// <param name="quickLoad">
        /// The quick-load setting.
        /// </param>
        [TestCase(24, false)]
        [TestCase(24, true)]
        [TestCase(44, false)]
        [TestCase(44, true)]
        [TestCase(48, false)]
        [TestCase(48, true)]
        public void Cloadm_ShortLeaders_Loads(int leaderLength, bool quickLoad)
        {
            byte[] program = CasQuickLoadCheck.TestProgram(600);
            QuickLoadMachine machine = Maker(typeof(Coco2Machine))();
            machine.SetQuickLoad(quickLoad);
            CasQuickLoadCheck.LoadMachineCode(machine, CasQuickLoadCheck.MachineCodeTape("SHORT", program, LoadAddress, leaderLength), program, LoadAddress);
        }

        /// <summary>
        /// A program saved as text with gaps, where the computer starts the motor once for every block, loads to the
        /// same BASIC program with quick load on and off.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void Cload_TapeWithGaps_SameProgramBothWays(Type model)
        {
            byte[] tape = CasQuickLoadCheck.TextTapeWithGaps("GAPS", GapProgramText(), 200);

            QuickLoadMachine off = Maker(model)();
            CasQuickLoadCheck.PutTapeIn(off, tape);
            long slow = CasQuickLoadCheck.LoadFromTape(off, "CLOAD\r", false, out int startsOff);

            QuickLoadMachine on = Maker(model)();
            on.SetQuickLoad(true);
            CasQuickLoadCheck.PutTapeIn(on, tape);
            long quick = CasQuickLoadCheck.LoadFromTape(on, "CLOAD\r", false, out int startsOn);

            TestContext.Out.WriteLine(model.Name + ", text tape with gaps: " + startsOff.ToString() + " motor starts; quick load off "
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
            CasQuickLoadCheck.LoadOfCutTapeDoesNotHang(Maker(typeof(Coco2Machine)), cut);
        }

        /// <summary>
        /// Quick load switched on and off again and again while a load runs: the program still loads.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void Cloadm_SettingSwitchedWhileLoading_LoadsTheProgram(Type model)
        {
            byte[] program = CasQuickLoadCheck.TestProgram(3000);
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("SWITCH", program, LoadAddress);
            CasQuickLoadCheck.LoadMachineCode(Maker(model)(), tape, program, LoadAddress, toggleQuickLoad: true);
        }

        /// <summary>
        /// With quick load on, a breakpoint inside a ROM tape routine stops the machine: while the debugger has a
        /// breakpoint the ROM runs its routines itself.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void Breakpoint_InsideStepOverRoutine_StopsTheMachine(Type model)
        {
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("BREAK", CasQuickLoadCheck.TestProgram(600), LoadAddress);
            CasQuickLoadCheck.BreakpointInsideRoutineStops(Maker(model), tape);
        }

        /// <summary>
        /// The gain in machine time, printed and pinned: CLOADM of a 16 KB program with quick load off, with only the
        /// bit read done in one step, and with all four routines.
        /// </summary>
        /// <param name="model">
        /// The machine class.
        /// </param>
        [TestCase(typeof(Coco2Machine))]
        [TestCase(typeof(Coco3Machine))]
        public void Cloadm_16KB_MachineSecondsOfTheThreeWays(Type model)
        {
            const ushort Load = 0x3000;
            byte[] program = CasQuickLoadCheck.TestProgram(16384);
            byte[] tape = CasQuickLoadCheck.MachineCodeTape("SIXTEEN", program, Load);
            long off = CasQuickLoadCheck.LoadTimes(Maker(model), tape, program, Load, out long bitOnly, out long all);
            TestContext.Out.WriteLine(model.Name + ", CLOADM of 16384 bytes, machine seconds at 0.894886 MHz: quick load off "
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

        private static QuickLoadMachineMaker Maker(Type model)
        {
            return () =>
            {
                TestRoms.Require(model);
                CocoMachineBase machine = (CocoMachineBase)Activator.CreateInstance(model)!;
                machine.Cpu6809.TurboMode = true;
                CasQuickLoadCheck.RunFrames(machine, 150);
                return new QuickLoadMachine(machine, machine.Cassette, machine.QuickLoader);
            };
        }
    }
}
