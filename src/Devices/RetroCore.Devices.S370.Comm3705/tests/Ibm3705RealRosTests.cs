//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.CPU.Base;
using NUnit.Framework;
using RetroCore.CPU.IBM3705;
using static RetroCore.Devices.S370.Comm3705.Tests.Comm3705TestRig;

namespace RetroCore.Devices.S370.Comm3705.Tests
{
    /// <summary>
    /// IBM's own bootstrap read-only storage for channel adapter types 2 and 3, run on our 3705
    /// through the real channel subsystem. The file is the user's (package README, "The
    /// read-only storage file"); without it the tests fail and say where they looked.
    /// </summary>
    /// <remarks>
    /// Every expected value comes from SY27-0107-6 volume 1, pages 2-040 to 2-070 (the type 2 and
    /// 3 ROS test): the words at X'0000', X'0032', X'0056' and X'01FE', registers 5 and 7 at the
    /// four continuity check addresses, the display B loop codes and the status bytes. Each test
    /// writes, in order, every adapter register access of the program and what the host saw.
    /// </remarks>
    [TestFixture]
    [Explicit("Needs the user's 3705 read-only storage file in the S370 ROMs folder")]
    public sealed class Ibm3705RealRosTests
    {
        /// <summary>Folder and name of the type 2/3 image under the machine's ROMs folder.</summary>
        public const string Type23File = "3705-ROS-CA23/3705-ros-ca23.bin";

        /// <summary>Write IPL.</summary>
        private const byte WriteIpl = 0x05;

        /// <summary>Sense.</summary>
        private const byte Sense = 0x04;

        /// <summary>
        /// The read-only storage program tests the processor, presents device end and unit check,
        /// takes a Write IPL, checks the byte count and continuity, ends the not-initialized state
        /// and enters the loaded module at X'0404'.
        /// </summary>
        [Test]
        public void Type_2_3_read_only_storage_loads_the_first_module_and_enters_it()
        {
            Run run = Start();
            Comm3705TestRig rig = run.Rig;

            // Page 2-050, ROS address generation and data transfer test: the words in storage after phase 2.
            Assert.That(Half(rig.Controller.Storage, 0x0000), Is.EqualTo(0x7004), "X'0000'");
            Assert.That(Half(rig.Controller.Storage, 0x0032), Is.EqualTo(0x0000), "X'0032'");
            Assert.That(Half(rig.Controller.Storage, 0x0056), Is.EqualTo(0xFFFF), "X'0056'");
            Assert.That(Half(rig.Controller.Storage, 0x01FE), Is.EqualTo(0x0404), "X'01FE'");

            // Page 2-060: display B X'0008', looping for the Write IPL; status X'06' (DE, UC) with
            // the not-initialized sense (byte 0 bit 6, GC30-3004-6 page B-30).
            Assert.That(rig.Controller.Cpu.Registers.State.Display2, Is.EqualTo(0x0008u));
            Assert.That(run.Host("interruption"), Is.EqualTo(DE | UC));
            Assert.That(rig.Start(Sense, 0x300, Sli, 1), Is.Zero);
            Assert.That(run.Host("sense"), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory[0x300], Is.EqualTo(0x02));

            // The first module: source ID, byte count, then the program for X'0404': load light
            // off, X'0BEE' in the display, exit. Device end is the loaded program's (SY27-0107-6
            // page 9-380: "loaded into the CASTR by the level 3 interrupt program that was just
            // loaded"); this one gives none, so the host sees channel end only.
            int[] module = { 0x0001, 18, 0xB920, 0x0440, Out(0x79), 0xB920, 0x0BEE, Out(0x72), 0xB840 };
            Put(rig.Memory, 0x400, module);
            Assert.That(rig.Start(WriteIpl, 0x400, 0, 18), Is.Zero);
            byte channelEnd = run.Host("write IPL");
            bool quiet = rig.NoInterruption();
            RunFor(rig, 1_000_000);
            run.Report("after the load");
            Assert.That(channelEnd, Is.EqualTo(CE));
            Assert.That(quiet, Is.True);

            // Page 2-050: registers 5 and 7 after the instructions at the four continuity addresses.
            Assert.That(run.Checkpoints.Seen, Is.EqualTo(new[]
            {
                "00EE R5=FFFF R7=FFFF",
                "00F0 R5=FF37 R7=FFFF",
                "01D8 R5=FF2F R7=0018",
                "01DA R5=FF2F R7=0018",
            }));

            // The program loads INCWAR with X'01FA' and never sets the valid bit (SY27-0107-6 page 9-340).
            Assert.That(run.Recorder.Lines, Has.Some.EndsWith("OUT 50 <- 01FA"));
            Assert.That(run.Recorder.Lines, Has.None.Contains("OUT 55"));
            Assert.That(run.Recorder.Lines, Has.Some.EndsWith("reset not initialized (Output X'77' 0.0)"));
            Assert.That(rig.Controller.Cpu.Registers.State.Display2, Is.EqualTo(0x0BEEu), "the module ran");
            Assert.That(rig.Controller.Cpu.IplPhase, Is.Zero);
            Assert.That(rig.Controller.LoadLight, Is.False);
            Assert.That(rig.Adapter.NotInitialized, Is.False);
            Assert.That(rig.Controller.HardStopLight, Is.False, rig.Controller.LastProblem);
        }

        /// <summary>Page 2-060: "0F ... A byte count error occurred during the initial test (or first program) module transfer."</summary>
        [Test]
        public void Type_2_3_read_only_storage_refuses_a_module_whose_byte_count_is_wrong()
        {
            Run run = Start();
            Comm3705TestRig rig = run.Rig;
            Assert.That(run.Host("interruption"), Is.EqualTo(DE | UC));
            Put(rig.Memory, 0x400, 0x0001, 20, 0xB840, 0xB840, 0xB840, 0xB840, 0xB840, 0xB840, 0xB840);
            Assert.That(rig.Start(WriteIpl, 0x400, 0, 18), Is.Zero);
            byte status = run.Host("write IPL");
            if ((status & DE) == 0) status |= run.Host("write IPL");
            RunFor(rig, 1_000_000);
            run.Report("after the refused load");
            Assert.That(status, Is.EqualTo(CE | DE | UC | UE));
            Assert.That(rig.Controller.Cpu.IplPhase, Is.EqualTo(3), "still in the read-only storage program");
            Assert.That(rig.Adapter.NotInitialized, Is.True);
        }

        /// <summary>The user's file, or a plain failure that says where it was looked for.</summary>
        /// <param name="name">Folder and file under the S370 ROMs folder.</param>
        /// <returns>The 512 bytes.</returns>
        internal static byte[] Load(string name)
        {
            string path = Path.Combine(RetroCorePaths.GetMachineRomsRoot("S370"), name);
            if (!File.Exists(path)) Assert.Fail("The 3705 read-only storage file " + path + " is missing. The README of RetroCore.Devices.S370.Comm3705 says where it comes from.");
            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes, Has.Length.EqualTo(Ibm3705Cpu.BootstrapSize), path);
            return bytes;
        }

        /// <summary>A rig with the real file, its listing in the output, run until the program waits for the Write IPL.</summary>
        private static Run Start()
        {
            byte[] ros = Load(Type23File);
            Comm3705TestRig rig = new Comm3705TestRig(ros);
            Run run = new Run(rig);
            run.Text.Append(Listing(rig, ros));
            RunFor(rig, 4_000_000);
            run.Report("after 4 ms");
            return run;
        }

        private static string Listing(Comm3705TestRig rig, byte[] ros)
        {
            StringBuilder text = new StringBuilder();
            Ibm3705Disassembler disassembler = (Ibm3705Disassembler)rig.Controller.Cpu.DebuggerDisassembler;
            for (int a = 0; a < ros.Length;)
            {
                uint first = (uint)Half(ros, a);
                uint second = a + 3 < ros.Length ? (uint)Half(ros, a + 2) : 0;
                int length = rig.Controller.Cpu.Instructionset.Lookup(first).Length;
                if (length < 2) length = 2;
                text.Append(a.ToString("X4", CultureInfo.InvariantCulture)).Append("  ")
                    .Append(first.ToString("X4", CultureInfo.InvariantCulture))
                    .Append(length == 4 ? " " + second.ToString("X4", CultureInfo.InvariantCulture) : "     ")
                    .Append("  ").AppendLine(disassembler.Format((uint)a, first, second));
                a += length;
            }

            return text.ToString();
        }

        private static int Half(byte[] bytes, int address) => (bytes[address] << 8) | bytes[address + 1];

        private static void RunFor(Comm3705TestRig rig, long nanoseconds)
        {
            for (long t = 0; t < nanoseconds; t += 10_000)
            {
                rig.Tick(10_000);
                if (rig.Controller.HardStopLight) return;
            }
        }

        /// <summary>One run: the rig, the recorders and the text written to the test output.</summary>
        private sealed class Run
        {
            public Run(Comm3705TestRig rig)
            {
                Rig = rig;
                Recorder = new Recorder(rig.Controller.Cpu, rig.Controller.Cpu.Adapters!);
                rig.Controller.Cpu.Adapters = Recorder;
                Checkpoints = new Checkpoints(rig.Controller.Cpu, 0x00EE, 0x00F0, 0x01D8, 0x01DA);
                rig.Controller.Cpu.Tracer = Checkpoints;
                rig.Controller.Cpu.TracingEnabled = true;
            }

            public Comm3705TestRig Rig { get; }

            public Recorder Recorder { get; }

            public Checkpoints Checkpoints { get; }

            public StringBuilder Text { get; } = new StringBuilder();

            /// <summary>The next interruption's unit status, written into the order of events.</summary>
            public byte Host(string what)
            {
                byte unit = Unit(Rig.Interruption());
                Recorder.Lines.Add("--- host: " + what + ", unit status " + unit.ToString("X2", CultureInfo.InvariantCulture));
                return unit;
            }

            /// <summary>The controller's state, then everything recorded so far, into the test output.</summary>
            public void Report(string when)
            {
                Ibm3705Controller c = Rig.Controller;
                Text.AppendLine("--- " + when + ": phase " + c.Cpu.IplPhase + ", level " + c.Cpu.Registers.State.Level
                    + ", PC " + c.Cpu.Registers.PC.ToString("X4", CultureInfo.InvariantCulture)
                    + ", display " + c.Cpu.Registers.State.Display2.ToString("X4", CultureInfo.InvariantCulture)
                    + ", load light " + c.LoadLight + ", hard stop " + c.HardStopLight + ", problem '" + c.LastProblem + "'");
                for (int i = 0; i < Checkpoints.Seen.Count; i++) Text.AppendLine("checkpoint " + Checkpoints.Seen[i]);
                for (int i = 0; i < Recorder.Lines.Count; i++) Text.AppendLine(Recorder.Lines[i]);
                TestContext.Out.WriteLine(Text.ToString());
                Text.Clear();
            }
        }

        /// <summary>Registers 5 and 7 after the instruction at each address the manual gives values for.</summary>
        private sealed class Checkpoints : ICpuTracer
        {
            private readonly Ibm3705Cpu _cpu;
            private readonly uint[] _addresses;

            public Checkpoints(Ibm3705Cpu cpu, params uint[] addresses)
            {
                _cpu = cpu;
                _addresses = addresses;
            }

            public List<string> Seen { get; } = new List<string>();

            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
            {
                if (stage != CpuTraceStage.AfterExecution) return;
                for (int i = 0; i < _addresses.Length; i++)
                {
                    if (evt.Pc != _addresses[i]) continue;
                    ref Ibm3705State s = ref _cpu.Registers.State;
                    Seen.Add(evt.Pc.ToString("X4", CultureInfo.InvariantCulture)
                        + " R5=" + (s.General[s.GroupBase + 5] & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture)
                        + " R7=" + (s.General[s.GroupBase + 7] & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture));
                }
            }
        }

        /// <summary>Sits between the processor and the adapter and writes down, in order, every register access.</summary>
        private sealed class Recorder : IIbm3705Adapters
        {
            private readonly Ibm3705Cpu _cpu;
            private readonly IIbm3705Adapters _inner;

            public Recorder(Ibm3705Cpu cpu, IIbm3705Adapters inner)
            {
                _cpu = cpu;
                _inner = inner;
            }

            public List<string> Lines { get; } = new List<string>();

            public bool TryInput(int externalRegister, out ushort value)
            {
                bool known = _inner.TryInput(externalRegister, out value);
                Note("IN  " + externalRegister.ToString("X2", CultureInfo.InvariantCulture) + " -> " + (known ? value.ToString("X4", CultureInfo.InvariantCulture) : "not recognized"));
                return known;
            }

            public bool TryOutput(int externalRegister, ushort value)
            {
                bool known = _inner.TryOutput(externalRegister, value);
                Note("OUT " + externalRegister.ToString("X2", CultureInfo.InvariantCulture) + " <- " + value.ToString("X4", CultureInfo.InvariantCulture) + (known ? string.Empty : " not recognized"));
                return known;
            }

            public void ResetNotInitialized()
            {
                Note("reset not initialized (Output X'77' 0.0)");
                _inner.ResetNotInitialized();
            }

            public void GeneralReset()
            {
                Note("general reset");
                _inner.GeneralReset();
            }

            private void Note(string what)
            {
                Lines.Add("L" + _cpu.Registers.State.Level.ToString(CultureInfo.InvariantCulture)
                    + " next " + _cpu.Registers.PC.ToString("X4", CultureInfo.InvariantCulture) + "  " + what);
            }
        }
    }
}
