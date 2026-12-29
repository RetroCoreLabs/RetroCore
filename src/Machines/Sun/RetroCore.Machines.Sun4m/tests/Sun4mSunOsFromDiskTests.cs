//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Every Sun-4m starts SunOS 4.1.4 from its hard disk by itself, on its own screen.
    /// </summary>
    /// <remarks>
    /// The disk is the one SunOS was installed on with the SPARCstation LX; the others start from a
    /// copy of the same disk. <see cref="SunOsDiskStart"/> says what is done.
    /// </remarks>
    [TestFixture]
    public class Sun4mSunOsFromDiskTests
    {
        private string _nvramFolder = null!;
        private string? _disk;

        [SetUp]
        public void SetUp()
        {
            _nvramFolder = Path.Combine(Path.GetTempPath(), "Sun4mSunOsFromDiskTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_nvramFolder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_nvramFolder, recursive: true);
            if (_disk != null)
            {
                File.Delete(_disk);
                _disk = null;
            }
        }

        [Explicit("Starts SunOS twice from a 2 GB disk; many minutes")]
        [TestCase("lx", 45, 180)]
        [TestCase("ss5", 45, 180)]
        [TestCase("ss4", 45, 180)]
        [TestCase("ss10", 45, 180)]
        [TestCase("ss20", 45, 180)]
        public void SunOs_StartsFromDiskByItself_AndHaltsClean(string model, double secondsToTheNetwork, double secondsToTheLogin)
        {
            _disk = SunDiskImages.CopyOf(Sun4mDiskImages.Require(Sun4mDiskImages.LxClean));
            SunOsDiskStart start = new SunOsDiskStart(model, () => Make(model), _disk, _nvramFolder);
            start.Check(secondsToTheNetwork, secondsToTheLogin,
                (display, name) => FrameProof.AssertShowsSomething(display, name, 0.01, screenshot: name));
        }

        [TestCase("lx")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        [Explicit("Starts SunOS and SunView from a 2 GB disk; many minutes")]
        public void SunView_ThePointerFollowsAHand(string model)
        {
            _disk = SunDiskImages.CopyOf(Sun4mDiskImages.Require(Sun4mDiskImages.LxSunView));
            SunOsDiskStart start = new SunOsDiskStart(model, () => Make(model), _disk, _nvramFolder);
            start.CheckSunViewPointer(45, 180, CursorOf, (display, name) => FrameProof.AssertShowsSomething(display, name, 0.01, screenshot: name));
        }

        /// <summary>
        /// Two screen cards in SunOS: the kernel finds both, the console stays on the first and SunView
        /// runs on the second.
        /// </summary>
        /// <param name="model">The model.</param>
        /// <param name="cards">The slot options.</param>
        /// <param name="gx">What the kernel says about the GX.</param>
        /// <param name="cg3">What it says about the cgthree.</param>
        [TestCase("ss5", "--slot2=cgthree", "cgsix0 at  SBus slot 1", "cgthree0 at  SBus slot 2")]
        [TestCase("ss20", "--slot2=cgthree", "cgsix0 at  SBus slot 0", "cgthree0 at  SBus slot 2")]
        [TestCase("lx", "--slot1=turbogx+ --slot0=empty", "cgsix0 at  SBus slot 1", "cgsix1 at  SBus slot 3")]
        [Explicit("Starts SunOS and SunView from a 2 GB disk; many minutes")]
        public void SunView_OnTheSecondScreen_WhileTheConsoleStaysOnTheFirst(string model, string cards, string gx, string cg3)
        {
            _disk = SunDiskImages.CopyOf(Sun4mDiskImages.Require(Sun4mDiskImages.LxSunView));
            using Sun4mMediaFolder media = new Sun4mMediaFolder(model switch { "ss5" => "ss5.bin", "lx" => "lx.bin", _ => "ss20_v2.25_rom" });
            media.Copy("Sun4c", SunSbusScreenSlots.TurboGxPlusPromFile);
            media.Copy("Sun4c", SunSbusScreenSlots.CgThreePromFile);
            SunOsDiskStart start = new SunOsDiskStart(model, () => MakeWith(model, cards, media.Path), _disk, _nvramFolder);
            start.CheckSunViewOnTheSecondScreen(60, 200, new[] { gx, cg3 }, cg3.Substring(0, cg3.IndexOf(' ')),
                (display, name) => FrameProof.AssertShowsSomething(display, name, 0.001, screenshot: name));
        }

        private static MachineBase MakeWith(string model, string cards, string mediaFolder)
        {
            MachineBase machine = model switch
            {
                "lx" => new Sun4mLxMachine(),
                "ss5" => new Sun4mSs5Machine(),
                _ => new Sun4mSS20Machine(mediaFolder),
            };
            if (model != "ss20")
            {
                Assert.That(((IDeferredRomMachine)machine).TryLoadRomFromDirectory(mediaFolder), Is.True);
            }
            ((IConfigurableMachine)machine).ConfigureFromArgs(cards.Split(' '));
            return machine;
        }

        // The cursor position register of the GX: the tip of the arrow, x in the upper half.
        private static (int X, int Y) CursorOf(MachineBase machine)
        {
            const uint cursorPosition = 0x1018FC;
            SunCgSix gx = (SunCgSix)((IGraphicsMachine)machine).Display;
            uint at = gx.StartAddress + cursorPosition;
            return ((gx.PeekByte(at) << 8) | gx.PeekByte(at + 1), (gx.PeekByte(at + 2) << 8) | gx.PeekByte(at + 3));
        }

        // Built and given its ROMs the way the program does it, so a card gets its ROM too.
        private static MachineBase Make(string model)
        {
            switch (model)
            {
                case "lx": return WithRoms(new Sun4mLxMachine(), "lx.bin");
                case "ss5": return WithRoms(new Sun4mSs5Machine(), "ss5.bin");
                case "ss4": return WithRoms(new Sun4mSS4Machine(), "ss4.bin");
                case "ss10": return new Sun4mSS10Machine(MediaFolder(typeof(Sun4mSS10Machine), "ss10_v2.25_rom"));
                case "ss20": return new Sun4mSS20Machine(MediaFolder(typeof(Sun4mSS20Machine), "ss20_v2.25_rom"));
                default: throw new ArgumentException("no such model", nameof(model));
            }
        }

        // The machine's own folder, the one that holds ROMs. The SS10 and SS20 take it when they are built.
        private static string MediaFolder(Type machineType, string prom)
        {
            return Path.GetDirectoryName(TestRoms.MachineRomFolder(machineType, prom))!;
        }

        private static MachineBase WithRoms(MachineBase machine, string prom)
        {
            string folder = MediaFolder(machine.GetType(), prom);
            Assert.That(((IDeferredRomMachine)machine).TryLoadRomFromDirectory(folder), Is.True, $"{prom} from {folder}");
            return machine;
        }
    }
}
