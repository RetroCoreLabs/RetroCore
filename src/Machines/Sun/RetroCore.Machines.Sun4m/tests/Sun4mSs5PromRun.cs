//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Runs a SPARCstation 5 or 4 from power-on on its own PROM until the <c>ok</c> prompt on ttya.
    /// </summary>
    /// <remarks>
    /// A fresh NVRAM fails its checksum, so the PROM sets its defaults (auto-boot? true,
    /// diag-switch? true) and boots from the network, which retries for ever with no network
    /// attached ("Timeout waiting for ARP/RARP packet"). The run then does what an owner does:
    /// presses Stop-A (L1-A) on the Sun keyboard, and the PROM must come to ok on ttya.
    /// </remarks>
    internal sealed class Sun4mSs5PromRun
    {
        private const long InstructionBudget = 3_000_000_000;

        // Instructions a key is held, and the gap after it.
        private const int InstructionsPerKey = 1 << 19;

        private readonly Sun4mMicroSparc2Machine _machine;
        private readonly string _model;
        private readonly StringBuilder _ttya = new StringBuilder();

        /// <summary>
        /// Loads the model's PROM from the data folder and resets the machine; a missing PROM
        /// fails the test.
        /// </summary>
        /// <param name="machine">The machine to run.</param>
        /// <param name="model">The model's name for messages: ss5 or ss4.</param>
        public Sun4mSs5PromRun(Sun4mMicroSparc2Machine machine, string model)
        {
            _machine = machine;
            _model = model;
            // The boot PROM only: an SS5 whose card has its PROM too puts its console on the screen.
            using Sun4mMediaFolder media = new Sun4mMediaFolder(model + ".bin");
            Assert.That(machine.TryLoadRomFromDirectory(media.Path), Is.True, $"{model} PROM not loaded");
            machine.Reset();
            IConsoleHost host = machine;
            host.PrimaryConsole.OnByteOutput += b => _ttya.Append((char)b);
        }

        /// <summary>
        /// Runs to the prompt, writes how the run ended to the test's output, and fails the test
        /// when it ended anywhere else.
        /// </summary>
        public void RunToOk()
        {
            long executed = 0;
            bool atOk = false;
            bool stopAPressed = false;
            string stop = "budget";
            try
            {
                while (executed < InstructionBudget && _machine.Sparc.State.HaltedFlag == 0)
                {
                    executed += _machine.Run(1_000_000);
                    if (!stopAPressed && _ttya.ToString().Contains("Timeout waiting for ARP/RARP packet", StringComparison.Ordinal))
                    {
                        TestContext.Out.WriteLine($"[{_model}] network boot retrying after {executed:N0} instructions: Stop-A");
                        executed += PressStopA();
                        stopAPressed = true;
                    }
                    if (Sun4mNoFaultBitUseTests.EndsWithOkPrompt(_ttya))
                    {
                        atOk = true;
                        break;
                    }
                }
                if (_machine.Sparc.State.HaltedFlag != 0)
                {
                    stop = "the CPU halted";
                }
            }
            catch (Exception e)
            {
                stop = e.GetType().Name + ": " + e.Message;
            }
            TestContext.Out.WriteLine($"[{_model}] {executed:N0} instructions, PC 0x{_machine.Sparc.State.PC:X8}, stop: {stop}; ttya ({_ttya.Length} chars): {_ttya}");
            Assert.That(atOk, Is.True, $"{_model} did not reach ok: {stop}, PC 0x{_machine.Sparc.State.PC:X8}");
        }

        private long PressStopA()
        {
            _machine.KeyDown(HostKey.F11);
            long executed = _machine.Run(InstructionsPerKey);
            _machine.KeyDown(HostKey.A);
            executed += _machine.Run(InstructionsPerKey);
            _machine.KeyUp(HostKey.A);
            executed += _machine.Run(InstructionsPerKey);
            _machine.KeyUp(HostKey.F11);
            return executed;
        }
    }
}
