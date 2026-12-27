//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using System.Threading;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.CPU.S370;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// DIAGNOSE 8 in the window app: a running S/370 guest asks the host to run one of its
    /// commands, on the emulation thread (which holds the machine lock), through the window app's
    /// command stack, and gets the answer in its buffer. A command not on the list is refused.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class S370HostCommandTests
    {
        /// <summary>Where the guest's answer buffer is.</summary>
        private const int AnswerArea = 0x500;

        /// <summary>Its size: the most a LOAD ADDRESS can put in a register from its displacement alone.</summary>
        private const int AnswerRoom = 0xFFF;

        // Keep the machine assembly loaded so the catalogue scan finds s370-generic.
        private static readonly Type _pin = typeof(System370Machine);

        /// <summary>
        /// diagnose8 on, list echo + machine.current: the running guest's echo and machine.current
        /// come back in its buffer; version is refused.
        /// </summary>
        [AvaloniaTest]
        public void Running_guest_runs_allowed_commands_through_the_window_app_and_others_are_refused()
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("s370-diagnose8");
            MainWindow window = new MainWindow("s370-generic");
            try
            {
                window.Show();
                Assert.That(PumpUntil(() => window.HostForTests.Engine.CurrentMachine is S370MachineBase, 10000), Is.True, "--machine attaches the S/370");
                S370MachineBase m = (S370MachineBase)window.HostForTests.Engine.CurrentMachine!;
                Assert.That(S370UiSession.WaitRuns(m, 5000), Is.True, "the machine runs");
                Assert.That(m.HostCommandRunner, Is.Not.Null, "the window app gave the machine its runner on attach");
                window.HostForTests.Engine.Invoke(() =>
                    m.ConfigureFromArgs(new[] { "--diagnose8=true", "--diagnose8-command=echo", "--diagnose8-command=machine.current" }));

                Assert.That(RunGuest(window, m, "echo HELLO"), Is.EqualTo("HELLO"));

                string current = RunGuest(window, m, "machine.current");
                TestContext.Out.WriteLine("machine.current answered: " + current);
                Assert.That(current, Does.Contain("s370-generic"), "the command ran on the attached machine and printed its id");

                string refused = RunGuest(window, m, "version");
                Assert.That(refused, Does.Contain("is not allowed"), "a command not on the list is refused");
                Assert.That(refused, Does.Not.Contain("RetroCore.Cli"), "and not run");
            }
            finally
            {
                window.Close();
            }
        }

        private static bool PumpUntil(Func<bool> condition, int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                if (condition()) return true;
                Thread.Sleep(20);
            }

            Dispatcher.UIThread.RunJobs();
            return condition();
        }

        /// <summary>
        /// Under the machine lock, put a program at 0x200 that runs DIAGNOSE 8 with
        /// <paramref name="command"/> (answer wanted in <see cref="AnswerRoom"/> bytes at 0x500) and point the running CPU
        /// at it; wait until the emulation thread has run it; read the answer.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <param name="m">The machine.</param>
        /// <param name="command">The command line, in ASCII.</param>
        /// <returns>The answer.</returns>
        private static string RunGuest(MainWindow window, S370MachineBase m, string command)
        {
            byte[] code =
            {
                0x41, 0x20, 0x04, 0x00,     // LA 2,X'400'   command line
                0x41, 0x30, 0x05, 0x00,     // LA 3,X'500'   answer buffer (R1+1)
                0x58, 0x60, 0x03, 0xF0,     // L  6,X'3F0'   flags 40 + command length
                0x41, 0x70, AnswerRoom >> 8, AnswerRoom & 0xFF,     // LA 7,4095  answer room (R3+1)
                0x83, 0x26, 0x00, 0x08,     // DIAGNOSE R1=2,R3=6, code 8
                0x47, 0xF0, 0x02, 0x14,     // BC 15,X'214'  stay here
            };
            window.HostForTests.Engine.Invoke(() =>
            {
                byte[] s = m.MainStorage;
                code.CopyTo(s, 0x200);
                s[0x3F0] = 0x40;
                s[0x3F1] = 0;
                s[0x3F2] = 0;
                s[0x3F3] = (byte)command.Length;
                for (int k = 0; k < command.Length; k++) s[0x400 + k] = S370HostTcpIp.AsciiToEbcdic((byte)command[k]);
                for (int k = 0; k < AnswerRoom; k++) s[AnswerArea + k] = 0;
                m.S370.Registers.SetGeneral(7, 0);
                m.S370.Registers.PC = 0x200;

                // Power-on leaves the CPU in the stopped state until LOAD or START (GA22-7000-4
                // page 52, "CPU Power-On Reset"; pages 31 and 50); the test expected a running CPU.
                if (m.S370.Stopped) m.PressStartKey();
            });

            string answer = string.Empty;
            int conditionCode = -1;
            bool done = PumpUntil(() =>
            {
                bool there = false;
                window.HostForTests.Engine.Invoke(() =>
                {
                    // Past the DIAGNOSE once the loop is reached and R7 now holds the answer length.
                    if (m.S370.Registers.PC != 0x214 || m.S370.Registers.GetGeneral(7) == 0) return;
                    conditionCode = m.S370.Registers.ConditionCode;
                    uint length = m.S370.Registers.GetGeneral(7);
                    StringBuilder text = new StringBuilder();
                    for (int k = 0; k < (int)length; k++) text.Append((char)S370HostTcpIp.EbcdicToAscii(m.MainStorage[AnswerArea + k]));
                    answer = text.ToString();
                    there = true;
                });
                return there;
            }, 10000);
            Assert.That(done, Is.True, "the emulation thread ran the program past DIAGNOSE 8 (" + command + "); PSW " + m.S370.Registers.Psw.ToString("X16") + ", CPU " + m.S370.StopMode + ", machine " + m.RunState);
            Assert.That(conditionCode, Is.Zero, "the answer did not fit in the buffer; R7 is then the bytes left out, not the length");
            return answer;
        }
    }
}
