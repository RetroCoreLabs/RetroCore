//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Paths;
using RetroCore.Machines.MacClassic;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Separates "the host never loaded a ROM" from "the machine has a ROM and still draws nothing".
    ///
    /// <para>MacClassic publishes no frame at all through the engine. Giving it a ROM was the
    /// obvious first suspect, since that was exactly the Mac IIci's problem — but a fix that does
    /// not move the symptom has to be told apart from a fix that was never applied.</para>
    /// </summary>
    [TestFixture]
    [Category("Diagnostic")]
    [NonParallelizable]
    public class MacClassicRomDiagTests
    {
        [Test]
        public void DoesTheDeferredLoaderActuallyFindARom()
        {
            string home = RetroCorePaths.GetMachineHome(typeof(MacClassicMachine));
            TestContext.Out.WriteLine("machine home: " + home);

            MacClassicMachine machine = new MacClassicMachine();
            TestContext.Out.WriteLine("IsRomLoaded before: " + machine.IsRomLoaded);

            bool loaded = machine.TryLoadRomFromDirectory(home);
            TestContext.Out.WriteLine("TryLoadRomFromDirectory returned: " + loaded);
            TestContext.Out.WriteLine("IsRomLoaded after: " + machine.IsRomLoaded);

            machine.Reset();
            TestContext.Out.WriteLine("RunState after Reset: " + machine.RunState);

            long ran = machine.Run(130_560);
            TestContext.Out.WriteLine("Run(130560) executed: " + ran);

            uint[]? frame = ((RetroCore.Machines.Base.IGraphicsMachine)machine).Display?.GetDisplayBuffer();
            TestContext.Out.WriteLine("display buffer: " + (frame == null ? "NULL" : frame.Length.ToString()));
            TestContext.Out.WriteLine("HasNewFrame: "
                + ((RetroCore.Machines.Base.IGraphicsMachine)machine).Display?.HasNewFrame);

            RetroCore.Abstractions.Chips.IDisplayChip? chip =
                ((RetroCore.Machines.Base.IGraphicsMachine)machine).Display;
            if (chip != null)
            {
                RetroCore.Abstractions.Chips.DisplayCapabilities caps = chip.Capabilities;
                TestContext.Out.WriteLine("caps Width=" + caps.Width + " Height=" + caps.Height
                    + " IsActive=" + caps.IsActive + " XFactor=" + caps.XFactor + " YFactor=" + caps.YFactor);
                TestContext.Out.WriteLine("span length=" + chip.GetDisplayBufferSpan().Length);
                TestContext.Out.WriteLine("PublishOne would need width*height=" + (caps.Width * caps.Height));
            }

            // What does the engine see? Its loop skips Run entirely while RunState == Halted.
            RetroCore.Hosting.EmulationEngine eng = new RetroCore.Hosting.EmulationEngine();
            eng.AttachMachine(machine);
            eng.Start();
            System.Threading.Thread.Sleep(3000);
            TestContext.Out.WriteLine("via engine: RunState=" + machine.RunState + "  autoRun-visible frames=" + (eng.Frames.TryConsume(out _, out _, out _) ? "yes" : "no"));
            eng.Stop();
            TestContext.Out.WriteLine("after engine stop: RunState=" + machine.RunState);

            // Drive it directly, bypassing the engine, and watch for lit pixels. This is the cut
            // between "the machine never draws" and "the engine never publishes what it drew".
            int lastLit = -1;
            for (int step = 0; step < 200; step++)
            {
                for (int i = 0; i < 20; i++) machine.Run(100_000);
                uint[]? buf = machine.Video.GetDisplayBuffer();
                int lit = 0;
                if (buf != null)
                {
                    for (int p = 0; p < buf.Length; p++) if ((buf[p] & 0x00FFFFFFu) != 0) lit++;
                }
                if (lit != lastLit)
                {
                    TestContext.Out.WriteLine("direct: after " + ((step + 1) * 2_000_000L) + " instr, lit=" + lit);
                    lastLit = lit;
                }
                if (lit > 0) break;
            }

            Assert.Pass("Report written to the test output.");
        }
    }
}
