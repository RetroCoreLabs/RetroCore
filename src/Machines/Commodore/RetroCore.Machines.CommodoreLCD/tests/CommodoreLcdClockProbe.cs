//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: cold-boot to the picker and dump the top text rows so the RTC-driven clock line can
    /// be eyeballed against the real wall clock while landing the MSM58321 BCD/12-hour/PM encoding.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdClockProbe
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        [Test]
        [Explicit("Diagnostic — prints the picker clock row vs DateTime.Now.")]
        public void Probe_ClockRow_AfterColdBoot()
        {
            DateTime before = DateTime.Now;
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.DbgReadLog = new System.Text.StringBuilder();
            machine.Run(30_000_000);
            DateTime after = DateTime.Now;

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"DateTime.Now before={before:yyyy-MM-dd HH:mm:ss dddd} after={after:HH:mm:ss}\n");
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int r = 0; r < 16; r++)
            {
                sb.Append($"row{r,2}: \"");
                for (int c = 0; c < 80; c++)
                {
                    byte code = (byte)(ram[(scanBase + r * 128 + c) & (ram.Length - 1)] & 0x7F);
                    char ch = code == 0x20 ? ' '
                            : (code >= 0x01 && code <= 0x1A) ? (char)('A' + code - 1)
                            : (code >= 0x30 && code < 0x7F) ? (char)code : '.';
                    sb.Append(ch);
                }
                sb.Append("\"\n");
            }

            // Also dump the raw RTC registers after the run (live snapshot).
            machine.Rtc.ForceSnapshot();
            sb.Append("RTC regs: ");
            for (int i = 0; i < 16; i++) sb.Append($"{i}={machine.Rtc.PeekRegister(i):X} ");
            sb.Append("\nRTC_DATA@0412: ");
            for (int i = 0; i < 8; i++) sb.Append($"{machine.Mmu.Ram[0x0412 + i]:X2} ");
            sb.Append($"\nRTC reads={machine.Rtc.DbgReadCount} cs2asserts={machine.Rtc.DbgCs2Asserts}\n");
            string log = machine.Rtc.DbgReadLog!.ToString();
            if (log.Length > 600) log = log.Substring(log.Length - 600);
            sb.Append($"RTC readlog(tail)= {log}");

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
