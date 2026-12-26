//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using RetroCore.Abstractions.Paths;
using RetroCore.Desktop.Controls;
using NUnit.Framework;
using RetroCore.Machines.S370;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// MVS 3.8j TK5 in the window app, as Ronny runs it with his <c>tk5-boot.cli</c>: the IPL
    /// messages on the screen, the LOAD lamp, the drawn panel's instruction address.
    /// </summary>
    /// <remarks>
    /// Runs on COPIES of the TK5 volumes in the test's temporary RetroCore root (deleted after),
    /// with a script written there that names those copies. Long, so [Explicit].
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class S370Tk5UiTests
    {
        /// <summary>The volumes Ronny's script mounts, with the device type and address of each.</summary>
        private static readonly string[] Volumes =
        {
            "3390:390:tk5res.390", "3390:391:tk5cat.391", "3350:248:page00.248", "3350:249:spool0.249",
            "3390:290:work01.290", "3390:291:work02.291", "3390:292:work03.292", "3390:293:work04.293",
            "3390:298:tk5001.298", "3390:299:tk5002.299", "3380:380:int001.380", "3390:190:tso001.190",
            "3390:191:tso002.191", "3390:192:tso003.192",
        };

        // Keep the machine assembly loaded so the catalogue scan finds s370-generic.
        private static readonly Type Pin = typeof(System370Machine);

        /// <summary>
        /// The TK5 boot script on copies of the volumes: IEA101A and the next MVS messages on the
        /// screen, the LOAD lamp lit during the IPL and dark after, the drawn panel showing the
        /// instruction address.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Copies about 285 MB of TK5 volumes and IPLs MVS; minutes")]
        public void Tk5_Ipl_MvsMessagesOnScreen_LoadLamp_PanelAddress()
        {
            string source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd");
            Assert.That(Directory.Exists(source), Is.True, "the TK5 volumes are not at " + source);
            S370UiSession.Run(null, nameof(Tk5_Ipl_MvsMessagesOnScreen_LoadLamp_PanelAddress), ui => Body(ui, source));
        }

        /// <summary>The test body, inside the temporary root.</summary>
        /// <param name="ui">The window.</param>
        /// <param name="source">The TK5 dasd folder (read only).</param>
        private static void Body(S370UiSession ui, string source)
        {
            // RetroCorePaths uses the temporary root now (TempRetroCoreRoot): copies go there.
            string media = Path.Combine(RetroCorePaths.GetMachineHome("S370"), "Media", "tk5-copy");
            Directory.CreateDirectory(media);
            StringBuilder args = new StringBuilder("--ipl-device=390");
            for (int i = 0; i < Volumes.Length; i++)
            {
                string[] p = Volumes[i].Split(':');
                File.Copy(Path.Combine(source, p[2]), Path.Combine(media, p[2]));
                args.Append(" --device").Append(i + 1).Append('=').Append(p[0]).Append(':').Append(p[1]).Append(':').Append(Path.Combine(media, p[2]));
            }

            args.Append(" --device").Append(Volumes.Length + 1).Append("=1403:30E:").Append(Path.Combine(media, "hardcopy.log"));
            string script = Path.Combine(media, "tk5-boot.cli");
            string text = "machine.start s370-generic --args \"" + args + "\"\n"
                + "console.auto-reply add 3215-009 \"IEA101A\" \"\"\n"
                + "console.auto-reply add 3215-009 \"IEA305A\" \"\"\n"
                + "panel.press load\n";
            File.WriteAllText(script, text);
            ui.Report.Media("TK5 volumes (copied from)", source);
            ui.Report.Note("Script run:\n\n```\n" + text + "```");

            S370UiSession.PumpUntil(() => false, 300);
            bool ok = ui.Window.HostForTests.RunScript(script);

            // The LOAD lamp is lit from the load key until the IPL ends (GA22-7000-4 page 55). The
            // IPL itself (read the IPL record, load its PSW) is over in a few machine milliseconds,
            // so the lamp is read straight after the script's panel.press load, before the UI is
            // pumped, and again from the machine.
            S370MachineBase? started = ui.Window.HostForTests.Engine.CurrentMachine as S370MachineBase;
            bool loadAtPress = started != null && started.LoadIndicator;
            TestContext.Out.WriteLine("script ok: " + ok + ", LOAD lamp right after the load key: " + loadAtPress + "\n" + ui.Window.HostForTests.ReadRecentOutput(40));
            Assert.That(ok, Is.True, "the script runs: " + ui.Window.HostForTests.ReadRecentOutput(20));
            ui.WaitForMachine();
            S370MachineBase m = ui.Machine;
            bool loadLit = loadAtPress || S370UiSession.PumpUntil(() => m.LoadIndicator, 2000);
            ui.Report.Measure("LOAD lamp at panel.press load", "lit", loadLit ? "lit" : "dark", loadLit);
            Assert.That(loadLit, Is.True, "the LOAD lamp lights at panel.press load; load failure: " + (m.LoadFailure ?? "none") + "; PSW address " + m.S370.Registers.PC.ToString("X6"));

            bool iea101 = ui.WaitScreenContains("IEA101A", 900000);
            ui.CaptureScreen("07-tk5-iea101a", "TK5: IEA101A on the screen");
            ui.Report.ScreenText("Screen at IEA101A", ui.ScreenText());
            ui.Report.Measure("IEA101A on the screen", "shown", iea101 ? "shown" : "not shown", iea101);
            Assert.That(iea101, Is.True, "IEA101A is on the screen; 3215 sent:\n" + ui.Printed() + "\nscreen:\n" + ui.ScreenText());

            bool loadDark = S370UiChecks.WaitLamp(ui, "load-light", false, 5000);
            ui.Report.Measure("LOAD lamp after the IPL", "dark", loadDark ? "dark" : "lit", loadDark);
            Assert.That(loadDark, Is.True, "the LOAD lamp goes out once the IPL has ended");

            // The next MVS messages: any further IEx/$HASP message below IEA101A.
            string after = string.Empty;
            bool next = S370UiSession.PumpUntil(() =>
            {
                string s = ui.ScreenText();
                int at = s.IndexOf("IEA101A", StringComparison.Ordinal);
                after = at < 0 ? string.Empty : s.Substring(at + 7);
                return after.Contains("IE", StringComparison.Ordinal) || after.Contains("$HASP", StringComparison.Ordinal);
            }, 900000);
            ui.CaptureScreen("07-tk5-next-messages", "TK5: the MVS messages after IEA101A");
            ui.Report.ScreenText("Screen after IEA101A", ui.ScreenText());
            ui.Report.Measure("An MVS message after IEA101A on the screen", "IE... or $HASP...", next ? "shown" : "none", next);
            Assert.That(next, Is.True, "MVS goes on past IEA101A and its next messages are on the screen; screen:\n" + ui.ScreenText());

            // The drawn panel shows the instruction address.
            ui.Window.HostForTests.RunCommand("panel.window");
            Assert.That(S370UiSession.PumpUntil(() => ui.PanelInFront(), 5000), Is.True, "panel.window brings the drawn panel to the front");
            OperatorPanelControl panel = ui.ViewModel.DisplayPanel.Panel.Panel;
            int litLamps = 0;
            bool address = S370UiSession.PumpUntil(() =>
            {
                litLamps = 0;
                for (int i = 0; i < 24; i++)
                {
                    if (panel.DrawnBrightness("instruction-address", i) >= 32768) litLamps++;
                }

                return litLamps > 0;
            }, 10000);
            Bitmap? shot = HeadlessWindowExtensions.CaptureRenderedFrame(ui.Window);
            string pic = ui.SavePicture(shot!, "07-tk5-panel");
            ui.Report.Picture(pic, "TK5: the drawn panel (" + litLamps + " instruction-address lamps lit; PSW address " + m.S370.Registers.PC.ToString("X6") + ")");
            Assert.That(address, Is.True, "the drawn panel shows the PSW instruction address (some INSTRUCTION ADDRESS lamps lit); PC " + m.S370.Registers.PC.ToString("X6"));
        }
    }
}
