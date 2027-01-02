//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared checks for the quick load of .cas tapes on the Dragon and the Color Computer. A test project takes it in
// with a Compile line in its project file.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Motorola.PIA.MC6821;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC6809;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Cassette;

namespace RetroCore.Testing
{
    /// <summary>
    /// Makes a new machine for a quick load check: switched on, run to the BASIC prompt, quick load off.
    /// </summary>
    /// <returns>
    /// The machine with its tape recorder and quick loader.
    /// </returns>
    internal delegate QuickLoadMachine QuickLoadMachineMaker();

    /// <summary>
    /// One machine of a quick load check: a Dragon or a Color Computer.
    /// </summary>
    internal sealed class QuickLoadMachine
    {
        /// <summary>
        /// Takes the parts of a machine the checks use.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="cassette">
        /// Its tape recorder.
        /// </param>
        /// <param name="loader">
        /// Its quick loader.
        /// </param>
        public QuickLoadMachine(MachineBase machine, CasTape cassette, CasRomQuickLoader loader)
        {
            Machine = machine;
            Cpu = (CpuMC6809)machine.Cpu;
            Cassette = cassette;
            Loader = loader;
        }

        /// <summary>
        /// The machine.
        /// </summary>
        public MachineBase Machine { get; }

        /// <summary>
        /// Its CPU.
        /// </summary>
        public CpuMC6809 Cpu { get; }

        /// <summary>
        /// Its tape recorder.
        /// </summary>
        public CasTape Cassette { get; }

        /// <summary>
        /// Its quick loader.
        /// </summary>
        public CasRomQuickLoader Loader { get; }

        /// <summary>
        /// Switches the quick-load machine option, the way the program does.
        /// </summary>
        /// <param name="on">
        /// The setting.
        /// </param>
        public void SetQuickLoad(bool on)
            => ((IConfigurableMachine)Machine).ConfigureFromArgs(new[] { "--quick-load=" + (on ? "true" : "false") });
    }

    /// <summary>
    /// The checks of quick load that are the same for every machine with the Dragon or the Color BASIC tape routines.
    /// </summary>
    /// <remarks>
    /// Tapes are built from the tape format of both machines (Tandy, "TRS-80 Color Computer Technical Reference
    /// Manual", 1981, page 32): a leader of $55 bytes, then blocks of $55, $3C, block type, length, data, checksum (the
    /// byte sum of type, length and data) and $55. A file is a name block (type 0: eight name characters, file type,
    /// ASCII flag, gap flag, start address, load address), data blocks (type 1) and an end block (type $FF, length 0).
    /// </remarks>
    internal static class CasQuickLoadCheck
    {
        /// <summary>
        /// One video field of MC6809 instructions, the step the other tests of these machines run in.
        /// </summary>
        public const int FrameInstructions = 17_000;

        /// <summary>
        /// The phase byte of the tape routines, $84 on the Dragon (CasPhaseFlag) and on the Color Computer (CBTPHA).
        /// </summary>
        public const uint PhaseAddress = 0x84;

        /// <summary>
        /// The error byte of the block read, $81 on the Dragon (CasIOErrorCode) and on the Color Computer (CSRERR).
        /// </summary>
        public const uint ErrorAddress = 0x81;

        // Where the checks that call a routine by hand put the stack, a loop that waits, and the address the routine
        // returns to. All below $4000, so that a machine with 16 KB of RAM has them too.
        private const ushort HandStack = 0x3E00;
        private const ushort WaitLoop = 0x3000;
        private const ushort ReturnTo = 0x3010;

        // RAM that is compared between two machines: the 32 KB every one of these machines maps from address 0
        // (on a machine with less, the rest reads the same on both).
        private const uint ComparedRam = 0x8000;

        // ---- Tapes -----------------------------------------------------------------------------------

        /// <summary>
        /// One block as it sits on tape: $55, $3C, type, length, data, checksum, $55.
        /// </summary>
        /// <param name="type">
        /// The block type.
        /// </param>
        /// <param name="data">
        /// The data, 0 to 255 bytes.
        /// </param>
        /// <returns>
        /// The bytes of the block.
        /// </returns>
        public static byte[] Block(byte type, byte[] data)
        {
            byte[] block = new byte[data.Length + 6];
            block[0] = 0x55;
            block[1] = 0x3C;
            block[2] = type;
            block[3] = (byte)data.Length;
            int sum = type + data.Length;
            for (int i = 0; i < data.Length; i++)
            {
                block[4 + i] = data[i];
                sum += data[i];
            }

            block[4 + data.Length] = (byte)sum;
            block[5 + data.Length] = 0x55;
            return block;
        }

        /// <summary>
        /// A machine-code file: leader, name block, leader, data blocks of up to 255 bytes, end block.
        /// </summary>
        /// <param name="name">
        /// The file name, up to eight characters.
        /// </param>
        /// <param name="program">
        /// The bytes of the program.
        /// </param>
        /// <param name="load">
        /// The address it loads to and starts at.
        /// </param>
        /// <param name="leaderLength">
        /// The bytes of $55 in each of the two leaders; the ROM writes 128.
        /// </param>
        /// <returns>
        /// The tape file.
        /// </returns>
        public static byte[] MachineCodeTape(string name, byte[] program, ushort load, int leaderLength = 128)
        {
            MemoryStream tape = new MemoryStream();
            byte[] leader = Leader(leaderLength);
            tape.Write(leader);
            tape.Write(Block(0, NameBlock(name, 2, 0x00, 0x00, load)));
            tape.Write(leader);
            int offset = 0;
            while (offset < program.Length)
            {
                int length = Math.Min(255, program.Length - offset);
                tape.Write(Block(1, program.AsSpan(offset, length).ToArray()));
                offset += length;
            }

            tape.Write(Block(0xFF, Array.Empty<byte>()));
            return tape.ToArray();
        }

        /// <summary>
        /// A BASIC program saved as text with gaps: every block has its own leader, and the computer stops the motor
        /// after each block, so a load starts the motor once for every block.
        /// </summary>
        /// <param name="name">
        /// The file name, up to eight characters.
        /// </param>
        /// <param name="text">
        /// The program as text, each line ended by a carriage return.
        /// </param>
        /// <param name="blockLength">
        /// The bytes of text in each data block.
        /// </param>
        /// <returns>
        /// The tape file.
        /// </returns>
        public static byte[] TextTapeWithGaps(string name, string text, int blockLength)
        {
            MemoryStream tape = new MemoryStream();
            byte[] leader = Leader(128);
            tape.Write(leader);
            tape.Write(Block(0, NameBlock(name, 0, 0xFF, 0xFF, 0)));
            int offset = 0;
            while (offset < text.Length)
            {
                int length = Math.Min(blockLength, text.Length - offset);
                byte[] data = new byte[length];
                for (int i = 0; i < length; i++)
                {
                    data[i] = (byte)text[offset + i];
                }

                tape.Write(leader);
                tape.Write(Block(1, data));
                offset += length;
            }

            tape.Write(leader);
            tape.Write(Block(0xFF, Array.Empty<byte>()));
            return tape.ToArray();
        }

        /// <summary>
        /// A program of bytes that differ from place to place.
        /// </summary>
        /// <param name="length">
        /// The number of bytes.
        /// </param>
        /// <returns>
        /// The bytes.
        /// </returns>
        public static byte[] TestProgram(int length)
        {
            byte[] program = new byte[length];
            for (int i = 0; i < length; i++)
            {
                program[i] = (byte)((i * 7) + (i >> 8) + 3);
            }

            return program;
        }

        /// <summary>
        /// Bytes of the same value: a leader.
        /// </summary>
        /// <param name="length">
        /// The number of bytes.
        /// </param>
        /// <param name="value">
        /// The byte; a leader is $55.
        /// </param>
        /// <returns>
        /// The bytes.
        /// </returns>
        public static byte[] Leader(int length, byte value = 0x55)
        {
            byte[] leader = new byte[length];
            Array.Fill(leader, value);
            return leader;
        }

        // ---- Driving a machine --------------------------------------------------------------------------

        /// <summary>
        /// Runs a machine for a number of video fields.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="frames">
        /// The fields.
        /// </param>
        public static void RunFrames(MachineBase machine, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                machine.Run(FrameInstructions);
            }
        }

        /// <summary>
        /// Types text on the keyboard; a carriage return in it is the ENTER key.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="text">
        /// The text.
        /// </param>
        public static void Enter(MachineBase machine, string text)
        {
            IMatrixKeyboardMachine queue = (IMatrixKeyboardMachine)machine;
            IInputMachine keys = (IInputMachine)machine;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '\r')
                {
                    queue.QueueChar(text[i]);
                    RunFrames(machine, 6);
                    continue;
                }

                RunFrames(machine, 6);
                keys.KeyDown(HostKey.Return);
                RunFrames(machine, 5);
                keys.KeyUp(HostKey.Return);
            }
        }

        /// <summary>
        /// Puts a tape in the recorder.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="tape">
        /// The tape file.
        /// </param>
        public static void PutTapeIn(QuickLoadMachine machine, byte[] tape)
        {
            Assert.That(machine.Machine.Mount("tape", 0, new MemoryStream(tape), "check.cas", true), Is.True, "the tape goes in");
        }

        /// <summary>
        /// Types a load command and runs the machine until the motor has stopped for good, at most a number of fields.
        /// </summary>
        /// <param name="machine">
        /// The machine, with the tape in.
        /// </param>
        /// <param name="command">
        /// The command, with its carriage return.
        /// </param>
        /// <param name="toggleQuickLoad">
        /// True to switch quick load on and off again and again while the load runs.
        /// </param>
        /// <param name="motorStarts">
        /// Receives how many times the computer started the motor.
        /// </param>
        /// <returns>
        /// The machine cycles from the ENTER key to the last stop of the motor.
        /// </returns>
        public static long LoadFromTape(QuickLoadMachine machine, string command, bool toggleQuickLoad, out int motorStarts)
        {
            MachineBase m = machine.Machine;
            Enter(m, command.TrimEnd('\r'));
            RunFrames(m, 6);
            long start = m.DeviceScheduler!.CurrentTick;
            ((IInputMachine)m).KeyDown(HostKey.Return);

            // In steps of 500 instructions: short enough to see every start of the motor, and the ENTER key is let
            // go after five fields' worth of them.
            const int Step = 500;
            const int FieldsOfSteps = FrameInstructions / Step;
            motorStarts = 0;
            bool wasOn = false;
            bool quick = false;
            long lastStop = start;
            int stoppedFor = 0;
            for (int step = 0; step < 4000 * FieldsOfSteps; step++)
            {
                if (step == 5 * FieldsOfSteps)
                {
                    ((IInputMachine)m).KeyUp(HostKey.Return);
                }

                if (toggleQuickLoad && step % 7 == 0)
                {
                    quick = !quick;
                    machine.SetQuickLoad(quick);
                }

                m.Run(Step);
                bool on = machine.Cassette.MotorRunning;
                if (on && !wasOn)
                {
                    motorStarts++;
                }
                else if (!on && wasOn)
                {
                    lastStop = m.DeviceScheduler.CurrentTick;
                }

                wasOn = on;
                stoppedFor = on ? 0 : stoppedFor + 1;
                if (motorStarts > 0 && stoppedFor == 150 * FieldsOfSteps)
                {
                    return lastStop - start;
                }
            }

            Assert.Fail("the load did not come to an end: motor starts " + motorStarts.ToString() + ", tape at byte "
                + machine.Cassette.Position.ToString());
            return 0;
        }

        /// <summary>
        /// Loads a machine-code tape with CLOADM and checks that the program is in memory with no error.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="tape">
        /// The tape file.
        /// </param>
        /// <param name="program">
        /// The program on the tape.
        /// </param>
        /// <param name="load">
        /// Its load address.
        /// </param>
        /// <param name="toggleQuickLoad">
        /// True to switch quick load on and off again and again while the load runs.
        /// </param>
        /// <returns>
        /// The machine cycles from the ENTER key to the stop of the motor.
        /// </returns>
        public static long LoadMachineCode(QuickLoadMachine machine, byte[] tape, byte[] program, ushort load, bool toggleQuickLoad = false)
        {
            PutTapeIn(machine, tape);
            long cycles = LoadFromTape(machine, "CLOADM\r", toggleQuickLoad, out _);
            for (int i = 0; i < program.Length; i++)
            {
                byte inMemory = machine.Machine.Bus.ReadMemory((uint)(load + i));
                if (inMemory != program[i])
                {
                    Assert.Fail("byte " + i.ToString() + " of the program is $" + inMemory.ToString("X2") + " in memory, $"
                        + program[i].ToString("X2") + " on the tape");
                }
            }

            Assert.That(machine.Machine.Bus.ReadMemory(ErrorAddress), Is.EqualTo(0), "the error byte of the block read");
            return cycles;
        }

        /// <summary>
        /// The BASIC program in memory, from the address in $19 to the address in $1B.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <returns>
        /// The bytes of the program.
        /// </returns>
        public static byte[] BasicProgram(MachineBase machine)
        {
            int start = (machine.Bus.ReadMemory(0x19) << 8) | machine.Bus.ReadMemory(0x1A);
            int end = (machine.Bus.ReadMemory(0x1B) << 8) | machine.Bus.ReadMemory(0x1C);
            Assert.That(end, Is.GreaterThan(start + 2), "a program is in memory");
            byte[] bytes = new byte[end - start];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = machine.Bus.ReadMemory((uint)(start + i));
            }

            return bytes;
        }

        // ---- The checks -----------------------------------------------------------------------------------

        /// <summary>
        /// A routine done in one step leaves the machine exactly as the ROM's instructions leave it: the registers,
        /// the condition codes, 32 KB of memory (the bytes of the direct page and the return addresses below the
        /// stack pointer) and the tape. Two machines with the same tape are called again and again; one lets the ROM
        /// run, the other takes the step.
        /// </summary>
        /// <param name="maker">
        /// Makes a machine.
        /// </param>
        /// <param name="step">
        /// The routine: exactly one of <see cref="CasRomSteps"/>.
        /// </param>
        /// <param name="tape">
        /// The tape file.
        /// </param>
        /// <param name="calls">
        /// How many times the routine is called.
        /// </param>
        /// <param name="phase">
        /// The value of the phase byte before the first call, or null to leave it.
        /// </param>
        /// <param name="pastStartSilence">
        /// True to let the time pass that a tape gives no signal after its start, before the first call.
        /// </param>
        /// <param name="turnedOver">
        /// True for a recorder that turns the signal over: the tape input of both machines is inverted. The manual
        /// draws this case (page 32, figure 12, "possible phase inversion by the tape recorder"); the leader search
        /// then ends through its other end and stores the other phase.
        /// </param>
        /// <returns>
        /// The machine that took the steps, for more checks on what the routine left.
        /// </returns>
        public static QuickLoadMachine LeavesSameStateAsRom(
            QuickLoadMachineMaker maker, CasRomSteps step, byte[] tape, int calls, byte? phase, bool pastStartSilence,
            bool turnedOver = false)
        {
            QuickLoadMachine rom = maker();
            QuickLoadMachine quick = maker();
            quick.SetQuickLoad(true);
            if (turnedOver)
            {
                TurnTapeInputOver(rom);
                TurnTapeInputOver(quick);
            }

            StartTapeByHand(rom, tape, pastStartSilence);
            StartTapeByHand(quick, tape, pastStartSilence);
            if (phase != null)
            {
                rom.Machine.Bus.WriteMemory(PhaseAddress, phase.Value);
                quick.Machine.Bus.WriteMemory(PhaseAddress, phase.Value);
            }

            ushort entry = Entry(quick, step);
            for (int call = 0; call < calls; call++)
            {
                string where = step.ToString() + " call " + call.ToString() + ": ";
                CallByHand(rom, entry);
                int romSteps = RunToReturn(rom, 2_000_000);
                Assert.That(rom.Cpu.Registers.PC, Is.EqualTo((uint)ReturnTo), where + "the ROM routine came back");
                CallByHand(quick, entry);
                Assert.That(quick.Machine.Run(1), Is.EqualTo(1), where + "one step");
                Assert.That(quick.Cpu.Registers.PC, Is.EqualTo((uint)ReturnTo), where + "done in one step (the ROM took "
                    + romSteps.ToString() + " instructions)");
                AssertSameState(rom, quick, where);
            }

            // What comes after is read the same by both, which a tape that is off by even one cycle would not give.
            ushort bitIn = Entry(quick, CasRomSteps.Bit);
            for (int call = 0; call < 40 && rom.Cassette.IsPlaying; call++)
            {
                CallByHand(rom, bitIn);
                RunToReturn(rom, 100_000);
                CallByHand(quick, bitIn);
                quick.Machine.Run(1);
                AssertSameState(rom, quick, step.ToString() + ", bit " + call.ToString() + " after it: ");
            }

            return quick;
        }

        /// <summary>
        /// A tape that ends inside a routine does not hang the step: the step ends with the CPU inside the ROM routine,
        /// in the state the ROM's own instructions reach, and the ROM goes on from there.
        /// </summary>
        /// <param name="maker">
        /// Makes a machine.
        /// </param>
        /// <param name="step">
        /// The routine: exactly one of <see cref="CasRomSteps"/>.
        /// </param>
        /// <param name="tape">
        /// A tape file that ends before the routine is done with it.
        /// </param>
        public static void TapeEndInsideIsGivenBackToRom(QuickLoadMachineMaker maker, CasRomSteps step, byte[] tape)
        {
            QuickLoadMachine rom = maker();
            QuickLoadMachine quick = maker();
            quick.SetQuickLoad(true);
            StartTapeByHand(rom, tape, true);
            StartTapeByHand(quick, tape, true);
            ushort entry = Entry(quick, step);

            for (int call = 0; call < 5000; call++)
            {
                string where = step.ToString() + " call " + call.ToString() + ": ";
                CallByHand(quick, entry);

                // On a thread of its own, so that a step that never ends fails the test and does not hang the run.
                Task<long> one = Task.Run(() => quick.Machine.Run(1));
                Assert.That(one.Wait(TimeSpan.FromSeconds(60)), Is.True, where + "the step never ends: it waits for a signal of a tape that has ended");
                CallByHand(rom, entry);
                if (quick.Cpu.Registers.PC == ReturnTo)
                {
                    RunToReturn(rom, 2_000_000);
                    AssertSameState(rom, quick, where);
                    continue;
                }

                // The tape ended inside this call. The ROM machine goes round its wait loop for ever; on one of
                // its rounds it stands exactly where the step left the other machine.
                Assert.That(quick.Cassette.IsPlaying, Is.False, where + "the step ended early although the tape plays");
                for (int instruction = 0; instruction < 3_000_000; instruction++)
                {
                    if (!rom.Cassette.IsPlaying && SameRegisters(rom, quick) && FirstRamDifference(rom, quick) < 0)
                    {
                        AssertSameState(rom, quick, where);

                        // And the ROM goes on by itself from there, on both machines alike.
                        quick.Machine.Run(50);
                        rom.Machine.Run(50);
                        AssertSameState(rom, quick, where + "50 instructions later: ");
                        return;
                    }

                    rom.Machine.Run(1);
                }

                Assert.Fail(where + "the ROM never reaches the state the step left: PC $" + quick.Cpu.Registers.PC.ToString("X4")
                    + " S $" + quick.Cpu.Registers.S.ToString("X4") + " B $" + quick.Cpu.Registers.B.ToString("X2"));
            }

            Assert.Fail("the tape never ended inside the routine");
        }

        /// <summary>
        /// With quick load on, a breakpoint on an instruction inside a ROM tape routine still stops the machine there.
        /// </summary>
        /// <param name="maker">
        /// Makes a machine.
        /// </param>
        /// <param name="tape">
        /// A machine-code tape.
        /// </param>
        public static void BreakpointInsideRoutineStops(QuickLoadMachineMaker maker, byte[] tape)
        {
            QuickLoadMachine machine = maker();
            machine.SetQuickLoad(true);
            PutTapeIn(machine, tape);

            // The instruction after the BSR at the start of bit in: it runs once for every bit, and only when the
            // ROM runs the routine itself.
            uint inside = (uint)(machine.Loader.Routines!.BitIn + 2);
            machine.Cpu.Debugger = new BreakAt(inside);
            Enter(machine.Machine, "CLOADM\r");
            for (int frame = 0; frame < 600 && machine.Cpu.StopMode == StopMode.NONE; frame++)
            {
                RunFrames(machine.Machine, 1);
            }

            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "the breakpoint inside bit in was passed over");
            Assert.That(machine.Cpu.Registers.PC, Is.EqualTo(inside));
            Assert.That(machine.Machine.RunState, Is.EqualTo(MachineRunState.Paused));

            // With the breakpoint taken away the load goes on, quick again.
            machine.Cpu.Debugger = null;
            machine.Cpu.ClearStopMode();
            long position = machine.Cassette.Position;
            RunFrames(machine.Machine, 20);
            Assert.That(machine.Cassette.Position, Is.GreaterThan(position), "the load goes on after the breakpoint");
        }

        /// <summary>
        /// A tape that is cut off in the middle of a block does not hang the machine: with quick load on, the load
        /// ends up in the same loop of the ROM as with quick load off, waiting for a signal, and the machine runs on.
        /// </summary>
        /// <param name="maker">
        /// Makes a machine.
        /// </param>
        /// <param name="cutTape">
        /// A machine-code tape that ends inside a data block.
        /// </param>
        public static void LoadOfCutTapeDoesNotHang(QuickLoadMachineMaker maker, byte[] cutTape)
        {
            QuickLoadMachine off = maker();
            QuickLoadMachine on = maker();
            on.SetQuickLoad(true);
            HashSet<uint> loopOfTheRom = new HashSet<uint>();
            for (int which = 0; which < 2; which++)
            {
                QuickLoadMachine machine = which == 0 ? off : on;
                PutTapeIn(machine, cutTape);
                Enter(machine.Machine, "CLOADM\r");

                // On a thread of its own, so that a step that never ends fails the test and does not hang the run.
                Task run = Task.Run(() => RunFrames(machine.Machine, 900));
                Assert.That(run.Wait(TimeSpan.FromSeconds(300)), Is.True, "the machine hangs on a tape that ended (quick load "
                    + (which == 1).ToString() + ")");
                Assert.That(machine.Cassette.Position, Is.EqualTo((long)cutTape.Length), "the tape was played to its end");
                Assert.That(machine.Cassette.IsPlaying, Is.False, "the tape has ended");
                Assert.That(machine.Cassette.MotorRunning, Is.True, "the ROM still waits for the tape");
                for (int i = 0; i < 64; i++)
                {
                    uint pc = machine.Cpu.Registers.PC;
                    if (which == 0)
                    {
                        loopOfTheRom.Add(pc);
                    }
                    else
                    {
                        Assert.That(loopOfTheRom.Contains(pc), Is.True, "with quick load on the CPU is at $" + pc.ToString("X4")
                            + ", which is not in the loop the ROM waits in with quick load off");
                    }

                    Assert.That(machine.Machine.Run(1), Is.EqualTo(1), "the machine runs on");
                }
            }
        }

        /// <summary>
        /// Loads the same machine-code tape three times on new machines and gives the machine cycles each load took:
        /// with quick load off, with only the read of a bit done in one step, and with all four routines.
        /// </summary>
        /// <param name="maker">
        /// Makes a machine.
        /// </param>
        /// <param name="tape">
        /// The tape file.
        /// </param>
        /// <param name="program">
        /// The program on the tape.
        /// </param>
        /// <param name="load">
        /// Its load address.
        /// </param>
        /// <param name="bitOnly">
        /// Receives the cycles with only the bit step.
        /// </param>
        /// <param name="all">
        /// Receives the cycles with all four steps.
        /// </param>
        /// <returns>
        /// The cycles with quick load off.
        /// </returns>
        public static long LoadTimes(QuickLoadMachineMaker maker, byte[] tape, byte[] program, ushort load, out long bitOnly, out long all)
        {
            long off = LoadMachineCode(maker(), tape, program, load);

            QuickLoadMachine bit = maker();
            bit.SetQuickLoad(true);
            bit.Loader.Steps = CasRomSteps.Bit;
            bitOnly = LoadMachineCode(bit, tape, program, load);

            QuickLoadMachine four = maker();
            four.SetQuickLoad(true);
            all = LoadMachineCode(four, tape, program, load);
            return off;
        }

        // ---- Calling a routine by hand -------------------------------------------------------------------------

        /// <summary>
        /// The address of the first instruction of a routine, from the machine's own description of its ROM.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="step">
        /// The routine: exactly one of <see cref="CasRomSteps"/>.
        /// </param>
        /// <returns>
        /// The address.
        /// </returns>
        public static ushort Entry(QuickLoadMachine machine, CasRomSteps step)
        {
            CasRomRoutines? routines = machine.Loader.Routines;
            Assert.That(routines, Is.Not.Null, "the tape routines of the ROM are known");
            return step switch
            {
                CasRomSteps.Bit => routines!.BitIn,
                CasRomSteps.Byte => routines!.ByteIn,
                CasRomSteps.MotorDelay => routines!.MotorDelay,
                _ => routines!.LeaderSearch,
            };
        }

        // Inverts bit 0 of PIA1 port A, the tape input, after the machine has put the level of the tape there.
        private static void TurnTapeInputOver(QuickLoadMachine machine)
        {
            IReadOnlyList<IMemoryDevice> devices = machine.Machine.Bus.GetMemoryDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is MC6821PIA pia && pia.Name == "PIA1")
                {
                    pia.OnPortRead += (PortType port, ref byte value) =>
                    {
                        if (port == PortType.PORT_A)
                        {
                            value ^= 0x01;
                        }
                    };
                    return;
                }
            }

            Assert.Fail("the machine has no PIA1 on its bus");
        }

        // Puts the tape in and switches the motor on through PIA1 (control register A bit 3), with interrupts masked.
        private static void StartTapeByHand(QuickLoadMachine machine, byte[] tape, bool pastStartSilence)
        {
            PutTapeIn(machine, tape);
            MachineBase m = machine.Machine;
            m.Bus.WriteMemory(0xFF21, (byte)(m.Bus.ReadMemory(0xFF21) | 0x08));
            Assert.That(machine.Cassette.MotorRunning, Is.True, "motor relay");
            Assert.That(machine.Cassette.IsPlaying, Is.True, "the tape plays");
            MaskInterrupts(machine);
            if (!pastStartSilence)
            {
                return;
            }

            // BRA to itself, 3 cycles each: more than the half second without signal after a start.
            m.Bus.WriteMemory(WaitLoop, 0x20);
            m.Bus.WriteMemory(WaitLoop + 1, 0xFE);
            machine.Cpu.Registers.PC = WaitLoop;
            m.Run(150_000);

            // A tape is only moved on when it is read: bring it to the time of the machine.
            machine.Cassette.MoveTo(m.DeviceScheduler!.CurrentTick);

            // A machine whose tape is silent for longer (the Color Computer: the 0.586 second its ROM waits) goes
            // on in steps of 3000 cycles, less than one byte of tape, until the signal is there.
            for (int more = 0; more < 100 && machine.Cassette.Position == 0; more++)
            {
                m.Run(1000);
                machine.Cassette.MoveTo(m.DeviceScheduler.CurrentTick);
            }

            Assert.That(machine.Cassette.Position, Is.GreaterThan(0), "the tape gives its signal");
        }

        private static void MaskInterrupts(QuickLoadMachine machine)
        {
            MC6809Registers regs = machine.Cpu.Registers;
            regs.SetFlagsFromByte((byte)(regs.CalculateFlagsToByte() | 0x50));
        }

        // Puts the CPU at the first instruction of a routine, called from ReturnTo with the stack at HandStack.
        private static void CallByHand(QuickLoadMachine machine, ushort entry)
        {
            machine.Machine.Bus.WriteMemory(HandStack, (byte)(ReturnTo >> 8));
            machine.Machine.Bus.WriteMemory(HandStack + 1, (byte)(ReturnTo & 0xFF));
            machine.Cpu.Registers.S = HandStack;
            MaskInterrupts(machine);
            machine.Cpu.Registers.PC = entry;
        }

        // Runs instruction by instruction until the routine has returned. Gives the instructions run.
        private static int RunToReturn(QuickLoadMachine machine, int most)
        {
            int steps = 0;
            while (machine.Cpu.Registers.PC != ReturnTo && steps < most)
            {
                machine.Machine.Run(1);
                steps++;
            }

            return steps;
        }

        private static bool SameRegisters(QuickLoadMachine rom, QuickLoadMachine quick)
        {
            MC6809Registers a = rom.Cpu.Registers;
            MC6809Registers b = quick.Cpu.Registers;
            return a.PC == b.PC && a.S == b.S && a.A == b.A && a.B == b.B && a.X == b.X && a.Y == b.Y && a.U == b.U
                && a.DP == b.DP && a.CalculateFlagsToByte() == b.CalculateFlagsToByte();
        }

        private static int FirstRamDifference(QuickLoadMachine rom, QuickLoadMachine quick)
        {
            for (uint address = 0; address < ComparedRam; address++)
            {
                if (rom.Machine.Bus.ReadMemory(address) != quick.Machine.Bus.ReadMemory(address))
                {
                    return (int)address;
                }
            }

            return -1;
        }

        private static void AssertSameState(QuickLoadMachine rom, QuickLoadMachine quick, string where)
        {
            MC6809Registers a = rom.Cpu.Registers;
            MC6809Registers b = quick.Cpu.Registers;
            Assert.That(b.PC, Is.EqualTo(a.PC), where + "PC");
            Assert.That(b.S, Is.EqualTo(a.S), where + "S");
            Assert.That(b.A, Is.EqualTo(a.A), where + "A");
            Assert.That(b.B, Is.EqualTo(a.B), where + "B");
            Assert.That(b.X, Is.EqualTo(a.X), where + "X");
            Assert.That(b.Y, Is.EqualTo(a.Y), where + "Y");
            Assert.That(b.U, Is.EqualTo(a.U), where + "U");
            Assert.That(b.DP, Is.EqualTo(a.DP), where + "DP");
            Assert.That(b.CalculateFlagsToByte().ToString("X2"), Is.EqualTo(a.CalculateFlagsToByte().ToString("X2")), where + "CC");

            // A tape is only moved on when it is read, so both are brought to the time of their machine first.
            rom.Cassette.MoveTo(rom.Machine.DeviceScheduler!.CurrentTick);
            quick.Cassette.MoveTo(quick.Machine.DeviceScheduler!.CurrentTick);
            Assert.That(quick.Cassette.Position, Is.EqualTo(rom.Cassette.Position), where + "tape position");
            Assert.That(quick.Cassette.PositionSeconds, Is.EqualTo(rom.Cassette.PositionSeconds), where + "tape time");
            Assert.That(quick.Cassette.IsPlaying, Is.EqualTo(rom.Cassette.IsPlaying), where + "tape plays");
            Assert.That(quick.Cassette.InputLevel, Is.EqualTo(rom.Cassette.InputLevel), where + "level of the tape input");
            int differs = FirstRamDifference(rom, quick);
            if (differs >= 0)
            {
                Assert.Fail(where + "RAM $" + differs.ToString("X4") + " is $" + quick.Machine.Bus.ReadMemory((uint)differs).ToString("X2")
                    + ", the ROM left $" + rom.Machine.Bus.ReadMemory((uint)differs).ToString("X2"));
            }
        }

        private static byte[] NameBlock(string name, byte fileType, byte asciiFlag, byte gapFlag, ushort load)
        {
            byte[] block = new byte[15];
            for (int i = 0; i < 8; i++)
            {
                block[i] = i < name.Length ? (byte)name[i] : (byte)' ';
            }

            block[8] = fileType;
            block[9] = asciiFlag;
            block[10] = gapFlag;
            block[11] = (byte)(load >> 8);
            block[12] = (byte)load;
            block[13] = (byte)(load >> 8);
            block[14] = (byte)load;
            return block;
        }

        // A debugger with one breakpoint.
        private sealed class BreakAt : IDebuggerHost
        {
            private readonly uint _address;

            public BreakAt(uint address)
            {
                _address = address;
            }

            public bool ShouldBreak(uint pc) => pc == _address;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
