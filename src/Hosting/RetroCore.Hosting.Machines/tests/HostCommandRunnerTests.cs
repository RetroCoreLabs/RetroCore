//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;
using RetroCore.CPU.S370;
using RetroCore.Machines.S370;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// A guest asking the host to run one of its commands (<see cref="IHostCommandMachine"/>), through
    /// the command stack retrocore-cli builds (the shared bootstrap with no machine-thread probe, so
    /// commands run on the caller's thread, the one that runs the CPU). The guest is a small S/370
    /// program that issues DIAGNOSE 8 and gets the answer in its own buffer.
    /// </summary>
    [TestFixture]
    public sealed class HostCommandRunnerTests
    {
        /// <summary>Where the guest's answer buffer is.</summary>
        private const int AnswerArea = 0x500;

        /// <summary>
        /// Put a program at 0x200 that runs DIAGNOSE 8 with <paramref name="command"/> and wants the
        /// answer (flag 40) in 255 bytes at 0x500, then loops on itself.
        /// </summary>
        /// <param name="storage">Main storage.</param>
        /// <param name="command">The command line, in ASCII (stored as EBCDIC).</param>
        public static void LoadDiagnoseProgram(byte[] storage, string command)
        {
            byte[] code =
            {
                0x41, 0x20, 0x04, 0x00,     // LA 2,X'400'   command line
                0x41, 0x30, 0x05, 0x00,     // LA 3,X'500'   answer buffer (R1+1)
                0x58, 0x60, 0x03, 0xF0,     // L  6,X'3F0'   flags 40 + command length
                0x41, 0x70, 0x00, 0xFF,     // LA 7,255      answer room (R3+1)
                0x83, 0x26, 0x00, 0x08,     // DIAGNOSE R1=2,R3=6, code 8
                0x47, 0xF0, 0x02, 0x14,     // BC 15,X'214'  stay here
            };
            code.CopyTo(storage, 0x200);
            storage[0x3F0] = 0x40;
            storage[0x3F1] = 0;
            storage[0x3F2] = 0;
            storage[0x3F3] = (byte)command.Length;
            for (int k = 0; k < command.Length; k++) storage[0x400 + k] = S370HostTcpIp.AsciiToEbcdic((byte)command[k]);
            for (int k = 0; k < 256; k++) storage[AnswerArea + k] = 0;
        }

        /// <summary>Read the guest's answer: R7 bytes of EBCDIC at 0x500, as ASCII.</summary>
        /// <param name="m">The machine.</param>
        /// <returns>The answer.</returns>
        public static string ReadAnswer(S370MachineBase m)
        {
            uint length = m.S370.Registers.GetGeneral(7);
            StringBuilder text = new StringBuilder();
            for (int k = 0; k < (int)length; k++) text.Append((char)S370HostTcpIp.EbcdicToAscii(m.MainStorage[AnswerArea + k]));
            return text.ToString();
        }

        /// <summary>
        /// diagnose8 on, list echo + machine.current: the guest's echo and machine.current come back
        /// in its buffer as the commands printed them; version (not on the list) is refused and not
        /// run; after the machine is detached it has no runner.
        /// </summary>
        [Test]
        public void Diagnose8_runs_allowed_commands_through_the_cli_stack_and_refuses_others()
        {
            List<System370Machine> built = new List<System370Machine>();
            MachineSession session = new MachineSession(factory: _ =>
            {
                System370Machine made = new System370Machine();
                built.Add(made);
                return made;
            });
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = new TestSink(),
                Prompter = new TestPrompter(),
                Session = session,
            });
            session.Attach(new MachineCatalogueEntry
            {
                Id = "s370-test",
                DisplayName = "S/370 for the DIAGNOSE 8 test",
                AssemblyPath = "test.dll",
                MachineTypeFullName = typeof(System370Machine).FullName!,
            });
            System370Machine m = built[0];
            try
            {
                Assert.That(m.HostCommandRunner, Is.Not.Null, "attaching gives the machine the host's runner");
                m.ConfigureFromArgs(new[] { "--diagnose8=true", "--diagnose8-command=echo", "--diagnose8-command=machine.current" });

                Assert.That(RunGuest(m, "echo HELLO"), Is.EqualTo("HELLO"));
                Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(0), "the answer fits");

                string current = RunGuest(m, "machine.current");
                TestContext.Out.WriteLine("machine.current answered: " + current);
                Assert.That(current, Does.Contain("s370-test"), "the command ran on the attached machine and printed its id");

                string refused = RunGuest(m, "version");
                Assert.That(refused, Does.Contain("is not allowed"), "a command not on the list is refused");
                Assert.That(refused, Does.Not.Contain("RetroCore.Cli"), "and not run");

                session.Detach();
                Assert.That(m.HostCommandRunner, Is.Null, "detaching takes the runner away");
            }
            finally
            {
                for (int k = 0; k < built.Count; k++) built[k].Dispose();
            }
        }

        /// <summary>Load the program, run its six instructions, read the answer.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="command">The command line.</param>
        /// <returns>The answer.</returns>
        private static string RunGuest(S370MachineBase m, string command)
        {
            LoadDiagnoseProgram(m.MainStorage, command);
            m.S370.Registers.PC = 0x200;

            // Power-on leaves the CPU in the stopped state (GA22-7000-4 page 52); START makes it run.
            m.PressStartKey();
            for (int k = 0; k < 5; k++) m.S370.ExecuteOne();
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x214u), "the program got past DIAGNOSE 8");
            return ReadAnswer(m);
        }

        /// <summary>Takes what the commands write.</summary>
        internal sealed class TestSink : ICommandOutputSink
        {
            public void WriteText(string text) { }
            public void WriteLine(string line) { }
            public void WriteError(string message) { }
            public void WriteTable(ITableModel table) { }
            public void WriteTree(ITreeModel tree) { }
            public void WriteProgress(IProgressModel progress) { }
        }

        /// <summary>Answers every question with its default.</summary>
        internal sealed class TestPrompter : ICommandPrompter
        {
            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;
            public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
        }
    }
}
