//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// <c>machine.load</c> typed at the console while the machine runs. The command comes on another
    /// thread than the one that runs the machine.
    /// </summary>
    [TestFixture]
    public sealed class LoadWhileRunningTests
    {
        /// <summary>
        /// Each tape put into a Spectrum takes one device off the machine's scheduler and adds another.
        /// Done beside the running machine, that stopped it with a NullReferenceException in
        /// DeviceScheduler.FireDueDevices. It depends on the moment, so the test does it many times.
        /// </summary>
        [Test]
        public void MachineLoad_OfTapes_WhileTheSpectrumRuns_DoesNotStopIt()
        {
            string tape = Path.Combine(TestContext.CurrentContext.WorkDirectory, "load-while-running.tap");
            File.WriteAllBytes(tape, OneHeaderBlock());

            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            List<string> errors = new List<string>();
            host.Output.LineEmitted += (line, isError) => { if (isError) errors.Add(line); };
            try
            {
                Assert.That(host.RunCommand("machine.start zxspectrum"), Is.True, string.Join(" | ", errors));
                long before = Executed(host);
                for (int i = 0; i < 3000; i++)
                {
                    Assert.That(host.RunCommand("machine.load \"" + tape + "\""), Is.True, string.Join(" | ", errors));
                }
                Assert.That(Executed(host), Is.GreaterThan(before), "the machine did not run during the loads, so nothing was tested");
                Assert.That(host.Engine.ClearFault(), Is.False, "the engine reported a fault in the machine");
            }
            finally
            {
                host.Shutdown();
            }
        }

        private static long Executed(RetroCoreHost host)
        {
            long count = 0;
            host.Engine.Invoke(() => count = host.Engine.CurrentMachine!.Cpu!.TotalInstructionsExecuted);
            return count;
        }

        // A .tap file with one block: its length (19), the flag byte 0 of a header, 17 bytes, and the
        // check byte, the exclusive-or of all before it.
        private static byte[] OneHeaderBlock()
        {
            byte[] file = new byte[2 + 19];
            file[0] = 19;
            byte check = 0;
            for (int i = 3; i < 20; i++)
            {
                file[i] = (byte)i;
                check ^= file[i];
            }
            file[20] = check;
            return file;
        }
    }
}
