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
    /// Every Sun-4m starts SunOS 4.1.4 from its hard disk by itself, on its own screen, or on ttya
    /// while the machine has no screen (SS10, SS20).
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
            SunOsDiskStart start = new SunOsDiskStart(model, () => Make(model), _disk, _nvramFolder, onTtya: model is "ss10" or "ss20");
            start.Check(secondsToTheNetwork, secondsToTheLogin,
                (display, name) => FrameProof.AssertShowsSomething(display, name, 0.01, screenshot: name));
        }

        [Test]
        [Explicit("Starts SunOS and SunView from a 2 GB disk; many minutes")]
        public void SunView_ThePointerFollowsAHand()
        {
            _disk = SunDiskImages.CopyOf(Sun4mDiskImages.Require(Sun4mDiskImages.LxSunView));
            SunOsDiskStart start = new SunOsDiskStart("lx", () => Make("lx"), _disk, _nvramFolder);
            start.CheckSunViewPointer(45, 180, CursorOf, (display, name) => FrameProof.AssertShowsSomething(display, name, 0.01, screenshot: name));
        }

        // The cursor position register of the GX: the tip of the arrow, x in the upper half.
        private static (int X, int Y) CursorOf(MachineBase machine)
        {
            const uint cursorPosition = 0x1018FC;
            SunCgSix gx = ((Sun4mLxMachine)machine).Gx;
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
                case "ss10": return FromRomFolder(model, typeof(Sun4mSS10Machine), "ss10_v2.25_rom");
                case "ss20": return FromRomFolder(model, typeof(Sun4mSS20Machine), "ss20_v2.25_rom");
                default: throw new ArgumentException("no such model", nameof(model));
            }
        }

        // The SS10 and SS20 take their PROM when they are built.
        private static MachineBase FromRomFolder(string model, Type machineType, string prom)
        {
            string folder = Path.GetDirectoryName(TestRoms.MachineRomFolder(machineType, prom))!;
            Sun4mMachine machine = Sun4mMachine.FromRomDirectory(model, folder, out string loaded);
            Assert.That(Path.GetFileName(loaded), Is.EqualTo(prom), folder);
            return machine;
        }

        private static MachineBase WithRoms(MachineBase machine, string prom)
        {
            // The machine takes its own folder, the one that holds ROMs.
            string folder = Path.GetDirectoryName(TestRoms.MachineRomFolder(machine.GetType(), prom))!;
            Assert.That(((IDeferredRomMachine)machine).TryLoadRomFromDirectory(folder), Is.True, $"{prom} from {folder}");
            return machine;
        }
    }
}
