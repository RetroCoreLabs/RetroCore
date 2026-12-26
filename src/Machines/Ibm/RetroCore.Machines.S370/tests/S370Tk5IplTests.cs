//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The LOAD key after power-on: the CPU is in the stopped state, and the IPL must still be done
    /// (GA22-7000-4 "Stopped State": the channels and devices go on). Run on copies of the TK5
    /// volumes from the downloaded package; long, so explicit.
    /// </summary>
    [TestFixture]
    public class S370Tk5IplTests
    {
        /// <summary>TK5's first console message (IEA101A) arrives after LOAD from 390.</summary>
        [Test]
        [Explicit]
        public void Load_after_power_on_ipls_tk5_to_its_first_console_message()
        {
            string dasd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd");
            Assert.That(Directory.Exists(dasd), Is.True, "the TK5 volumes are not at " + dasd);
            string work = Path.Combine(Path.GetTempPath(), "s370-tk5-ipl", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string[] names = { "tk5res.390", "tk5cat.391", "page00.248", "spool0.249" };
                for (int i = 0; i < names.Length; i++) File.Copy(Path.Combine(dasd, names[i]), Path.Combine(work, names[i]));
                using System370Machine m = new System370Machine();
                m.ConfigureFromArgs(new[]
                {
                    "--instructions-per-second=1000000",
                    "--ipl-device=390",
                    "--device1=3390:390:" + Path.Combine(work, "tk5res.390"),
                    "--device2=3390:391:" + Path.Combine(work, "tk5cat.391"),
                    "--device3=3350:248:" + Path.Combine(work, "page00.248"),
                    "--device4=3350:249:" + Path.Combine(work, "spool0.249"),
                });
                StringBuilder seen = new StringBuilder();
                m.PrimaryConsole.OnByteOutput += b => seen.Append((char)b);
                m.PrimaryConsole.OnBytesOutput += d => { for (int k = 0; k < d.Length; k++) seen.Append((char)d[k]); };

                // Power-on: one slice, as the engine runs it, puts the CPU in the stopped state.
                m.Run(1000);
                TestContext.Out.WriteLine("after power-on slice: run state " + m.RunState + ", cpu stopped " + m.S370.Stopped);
                m.PressLoadKey();
                long total = 0;
                for (int i = 0; i < 20000 && seen.ToString().IndexOf("IEA", StringComparison.Ordinal) < 0; i++) total += m.Run(100000);
                TestContext.Out.WriteLine("run state " + m.RunState + ", PC " + m.S370.Registers.PC.ToString("X6") + ", load lamp " + m.LoadIndicator + ", failure " + (m.LoadFailure ?? "none") + ", instructions " + total);
                TestContext.Out.WriteLine("console: " + seen);
                Assert.That(seen.ToString(), Does.Contain("IEA"));
            }
            finally
            {
                try { Directory.Delete(work, true); } catch (IOException) { }
            }
        }
    }
}
