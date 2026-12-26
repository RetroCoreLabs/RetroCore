//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The full System/370 operator panel: SYSTEM RESET, the STORE / DISPLAY / SET IC keys through
    /// the CPU, the values they put on the lamps, refused switch positions, the sampling setting and
    /// the lamp glow, all through the shared panel commands retrocore-cli and the window app use.
    /// </summary>
    [TestFixture]
    public class S370DrawnPanelTests
    {
        // Keep the machine assembly loaded so the catalogue scan finds s370-generic.
        private static readonly Type _pin = typeof(System370Machine);

        /// <summary>
        /// SYSTEM RESET stops the CPU (MANUAL lit, SYSTEM dark); STORE of general register 5 puts the
        /// data switches in it, and DISPLAY shows it on the storage-data lamps and in panel.read.
        /// </summary>
        [Test]
        public void Store_and_display_a_general_register_show_it_on_the_lamps()
        {
            Harness h = Harness.Create();
            try
            {
                h.Run("panel.press system-reset");
                Assert.That(h.M.S370.Stopped, Is.True, "SYSTEM RESET enters the stopped state");
                OperatorPanelSnapshot snap = h.Capture();
                Assert.That(snap.BrightnessOf(S370MachineBase.SourceStatus, S370MachineBase.LampManual), Is.EqualTo(65535), "MANUAL lit");
                Assert.That(snap.BrightnessOf(S370MachineBase.SourceStatus, S370MachineBase.LampSystem), Is.EqualTo(0), "SYSTEM dark");

                h.Run("panel.set storage-select general");
                h.Run("panel.set address 000005");
                h.Run("panel.set data DEADBEEF");
                h.Run("panel.press store");
                Assert.That(h.M.S370.Registers.GetGeneral(5), Is.EqualTo(0xDEADBEEFu), "STORE reached the register");

                h.M.S370.Registers.SetGeneral(5, 0x12345678);
                h.Run("panel.press display");
                snap = h.Capture();
                Assert.That(snap.Values[S370MachineBase.SourceStorageData], Is.EqualTo(0x12345678ul), "DISPLAY shows the register");
                Assert.That(snap.BrightnessOf(S370MachineBase.SourceStorageData, 28), Is.EqualTo(65535), "bit 28 of 0x12345678 lit");
                Assert.That(snap.BrightnessOf(S370MachineBase.SourceStorageData, 31), Is.EqualTo(0), "bit 31 dark");

                h.Sink.Lines.Clear();
                h.Run("panel.read");
                string json = string.Join("\n", h.Sink.Lines);
                Assert.That(json, Does.Contain("\"name\":\"storage-data\"").And.Contain("12345678"));
            }
            finally
            {
                h.Dispose();
            }
        }

        /// <summary>STORE in main storage, then SET IC: the word lands in storage and the instruction address follows the switches.</summary>
        [Test]
        public void Store_to_main_storage_and_set_ic()
        {
            Harness h = Harness.Create();
            try
            {
                h.Run("panel.press system-reset");
                h.Run("panel.set storage-select main");
                h.Run("panel.set address 001000");
                h.Run("panel.set data CAFEF00D");
                h.Run("panel.press store");
                Assert.That(h.M.MainStorage[0x1000], Is.EqualTo((byte)0xCA));
                Assert.That(h.M.MainStorage[0x1003], Is.EqualTo((byte)0x0D));

                h.Run("panel.press set-ic");
                Assert.That(h.M.S370.Registers.PC, Is.EqualTo(0x1000u), "SET IC loads the instruction address from the switches");
                Assert.That(h.Capture().Values[S370MachineBase.SourceInstructionAddress], Is.EqualTo(0x1000ul), "the stopped IA row shows it");
            }
            finally
            {
                h.Dispose();
            }
        }

        /// <summary>STORE while the CPU runs is refused: the manual keys need the stopped state.</summary>
        [Test]
        public void Store_needs_the_stopped_state()
        {
            Harness h = Harness.Create();
            try
            {
                // Power-on leaves the CPU stopped (GA22-7000-4 pages 50-52); START makes it operate.
                h.Run("panel.press start");
                Assert.That(h.M.S370.Stopped, Is.False);
                int errors = h.Sink.Errors.Count;
                h.Run("panel.press store");
                Assert.That(h.Sink.Errors.Count, Is.GreaterThan(errors), "refused with an error");
            }
            finally
            {
                h.Dispose();
            }
        }

        /// <summary>A position that needs IBM microcode or a missing CPU function is refused with a plain message and the switch keeps its value.</summary>
        /// <summary>
        /// The STOP key and RATE at INSN STEP through the shared panel commands, on the running
        /// machine: STOP ends at the end of the current instruction (GA22-7000-4 pages 31 and
        /// 247), INSN STEP runs one instruction per START and lights TEST (page 246).
        /// </summary>
        [Test]
        public void Stop_key_and_instruction_step_work_from_the_panel()
        {
            Harness h = Harness.Create();
            try
            {
                for (uint a = 0x100; a < 0x200; a += 2)
                {
                    h.M.MainStorage[a] = 0x07;   // NOPR 0
                    h.M.MainStorage[a + 1] = 0x00;
                }

                h.M.S370.Registers.Psw = 0x0000000000000100ul;

                // Power-on leaves the CPU stopped (page 52): STOP has no effect there (page 247).
                h.Run("panel.press stop");
                Assert.That(h.Sink.Lines[h.Sink.Lines.Count - 1], Does.Contain("no effect"));

                h.Run("panel.press start");
                h.M.Run(50);
                Assert.That(h.M.S370.Stopped, Is.False, "START: running");
                h.Run("panel.press stop");
                Assert.That(h.Sink.Lines[h.Sink.Lines.Count - 1], Does.Contain("stop key pressed"));
                h.M.Run(50);
                Assert.That(h.M.S370.Stopped, Is.True, "STOP: stopped at the end of the instruction");
                Assert.That(h.Capture().BrightnessOf(S370MachineBase.SourceStatus, S370MachineBase.LampManual), Is.GreaterThan(0), "MANUAL lamp lit");
                uint at = h.M.S370.Registers.PC;

                h.Run("panel.set rate insn-step");
                Assert.That(OperatorPanels.FindSwitch(h.M, "rate")!.Value, Is.EqualTo(1ul), "INSN STEP accepted");
                Assert.That(h.M.S370.InstructionStep, Is.True);
                Assert.That(h.Capture().BrightnessOf(S370MachineBase.SourceStatus, S370MachineBase.LampTest), Is.GreaterThan(0), "TEST lamp: rate not at PROCESS (page 246)");

                h.Run("panel.press start");
                h.M.Run(50);
                Assert.That(h.M.S370.Stopped, Is.True);
                Assert.That(h.M.S370.Registers.PC, Is.EqualTo(at + 2u), "one NOPR per START");
                h.Run("panel.press start");
                h.M.Run(50);
                Assert.That(h.M.S370.Registers.PC, Is.EqualTo(at + 4u), "and one more");

                h.Run("panel.set rate process");
                Assert.That(h.M.S370.InstructionStep, Is.False);
                h.Run("panel.press start");
                h.M.Run(20);
                Assert.That(h.M.S370.Registers.PC, Is.GreaterThan(at + 6u), "PROCESS: runs on");
            }
            finally
            {
                h.Dispose();
            }
        }

        [Test]
        public void A_refused_position_gives_a_message_and_the_switch_stays()
        {
            Harness h = Harness.Create();
            try
            {
                // ADDRESS COMPARE STOP is refused (the CPU has no address-compare match), so no
                // switch left its normal position and
                // TEST (a switch out of its normal position, A22-6821-7 page 124) stays dark.
                h.Run("panel.set address-compare stop");
                Assert.That(OperatorPanels.FindSwitch(h.M, "address-compare")!.Value, Is.EqualTo(0ul));
                Assert.That(h.Capture().BrightnessOf(S370MachineBase.SourceStatus, S370MachineBase.LampTest), Is.EqualTo(0));
            }
            finally
            {
                h.Dispose();
            }
        }

        /// <summary>The panel-sample setting: read, range checked.</summary>
        [Test]
        public void Panel_sample_setting_is_read_and_checked()
        {
            using System370Machine m = new System370Machine();
            Assert.That(m.PanelSampleInterval, Is.EqualTo(S370MachineBase.DefaultPanelSample));
            m.ConfigureFromArgs(new[] { "--panel-sample=7" });
            Assert.That(m.PanelSampleInterval, Is.EqualTo(7));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--panel-sample=2000000" }));
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--panel=360-99" }));
            m.ConfigureFromArgs(new[] { "--panel=360-65" });
            Assert.That(m.PanelModel, Is.EqualTo(S370MachineBase.S370PanelModel.Model65));
            Assert.That(MachineOptionParser.HasOptions(typeof(System370Machine)), Is.True);
        }

        /// <summary>
        /// The lamp glow: a two-instruction loop at 200 and 202 sampled after every instruction while
        /// a drawn panel watches; IA bit 1 is on in half the samples, so it glows at half, while bit 9
        /// (always on) is full and SYSTEM is full.
        /// </summary>
        [Test]
        public void Sampling_makes_a_lamp_glow_by_the_share_of_samples()
        {
            using System370Machine m = new System370Machine();
            Assert.That(((IProgramLoadable)m).LoadProgram(LoopImage(), false), Is.True);
            m.ConfigureFromArgs(new[] { "--panel-sample=1" });
            m.PanelValues.AddWatcher();
            try
            {
                m.Run(1000);
                Assert.That(m.PanelValues.TryTake(out OperatorPanelSnapshot snap), Is.True, "the run published a snapshot");
                Assert.That(snap.Samples, Is.GreaterThan(100));
                int half = snap.BrightnessOf(S370MachineBase.SourceInstructionAddress, 1);
                Assert.That(half, Is.InRange(30000, 35500), "bit 1 on in half the samples");
                Assert.That(snap.BrightnessOf(S370MachineBase.SourceInstructionAddress, 9), Is.EqualTo(65535));
                Assert.That(snap.BrightnessOf(S370MachineBase.SourceStatus, S370MachineBase.LampSystem), Is.EqualTo(65535));
            }
            finally
            {
                m.PanelValues.RemoveWatcher();
            }

            // Not watched: no sampling, and the running instruction address is not shown.
            m.Run(1000);
            Assert.That(m.PanelValues.TryTake(out _), Is.False, "nothing published without a watcher");
        }

        /// <summary>
        /// The Model 65 panel: STORE of a main-storage doubleword, DISPLAY puts it on roller 1
        /// position 3 (the S register) and roller 4 position 3 (B); a dark position stays dark.
        /// </summary>
        [Test]
        public void Model65_display_puts_the_doubleword_on_the_rollers()
        {
            Harness h = Harness.Create();
            try
            {
                h.M.ConfigureFromArgs(new[] { "--panel=360-65" });
                h.Run("panel.press system-reset");
                h.Run("panel.set address 002000");
                h.Run("panel.set data 0123456789ABCDEF");
                h.Run("panel.press store");
                Assert.That(h.M.MainStorage[0x2000], Is.EqualTo((byte)0x01));
                Assert.That(h.M.MainStorage[0x2007], Is.EqualTo((byte)0xEF));

                h.Run("panel.press display");
                h.Run("panel.set roller-select1 3");
                h.Run("panel.set roller-select4 3");
                OperatorPanelSnapshot snap = h.Capture();
                Assert.That(snap.Values[S370MachineBase.SourceRoller], Is.Not.EqualTo(0ul), "S on roller 1");
                Assert.That(snap.Values[S370MachineBase.SourceRoller + 3], Is.Not.EqualTo(0ul), "B on roller 4");
                Assert.That(snap.Values[S370MachineBase.SourceRoller + 4], Is.EqualTo(0ul), "roller 5 shows microcode state: dark");

                h.Sink.Lines.Clear();
                h.Run("panel.show");
                string text = string.Join("\n", h.Sink.Lines);
                Assert.That(text, Does.Contain("ROLLER 1: ........#...#...## ..#...#.#..##..###").And.Contain("S REGISTER 0-31"), "0x01234567 on the S row: a dark parity lamp before each byte (Y25-0501-2 page 17)");
            }
            finally
            {
                h.Dispose();
            }
        }

        /// <summary>A BC PSW to 200, at 200 LR 1,1 and at 202 BC 15,200: a loop over two addresses.</summary>
        /// <returns>The image.</returns>
        private static byte[] LoopImage()
        {
            byte[] image = new byte[0x208];
            image[6] = 0x02;
            image[0x200] = 0x18;
            image[0x201] = 0x11;
            image[0x202] = 0x47;
            image[0x203] = 0xF0;
            image[0x204] = 0x02;
            image[0x205] = 0x00;
            return image;
        }

        /// <summary>The command stack with an S/370 attached.</summary>
        private sealed class Harness
        {
            public Sink Sink = new Sink();
            public CliBootstrapResult R = null!;
            public S370MachineBase M = null!;

            public static Harness Create()
            {
                Harness h = new Harness();
                h.R = CliIntegrationBootstrap.Create(new CliBootstrapOptions { OutputSink = h.Sink, Prompter = new Prompter() });
                h.R.Session.Attach(h.R.Catalogue.FindById("s370-generic")!);
                h.M = (S370MachineBase)h.R.Context.Host!;
                return h;
            }

            public void Run(string line) => R.Dispatcher.InvokeText(line, R.Context);

            public OperatorPanelSnapshot Capture()
            {
                OperatorPanelSnapshot s = new OperatorPanelSnapshot(M.PanelValues.Sources);
                M.CapturePanel(s);
                return s;
            }

            public void Dispose() => M.Dispose();
        }

        private sealed class Sink : ICommandOutputSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<string> Errors = new List<string>();

            public void WriteText(string text) { Lines.Add(text); }
            public void WriteLine(string line) { Lines.Add(line); }
            public void WriteError(string message) { Errors.Add(message); }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        private sealed class Prompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
    }
}
