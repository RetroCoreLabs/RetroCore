//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The old <c>controller add</c> and <c>controller remove</c> on an ND-100.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100ControllerCommandTests
    {
        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;
        private string _image = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
            _image = Path.Combine(Path.GetTempPath(), "nd100-controller-" + Guid.NewGuid().ToString("N") + ".img");
        }

        [TearDown]
        public void TearDown()
        {
            // An image a test left mounted is held open; let go of it before the file is removed.
            _machine.StorageManager.UnmountAll("smd9");
            _machine.StorageManager.UnmountAll("floppy9");
            if (File.Exists(_image)) File.Delete(_image);
        }

        [Test]
        public void Add_PutsTheControllerInTheMachinesList_AndSaysHowToMount()
        {
            _run.RunText("device.controller.add FLOPPY floppy9");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Added controller: floppy9 (type: floppy)",
                "Use 'mount floppy9 <device> <file>' to mount devices",
            }));
            Assert.That(_machine.HasController("floppy9"), Is.True);
            Assert.That(_machine.GetController("floppy9"), Is.InstanceOf<RetroCore.Buses.NDBus.NDBusFloppyDMA>());
        }

        [Test]
        public void Add_TheControllerCanHoldAnImage()
        {
            _run.RunText("device.controller.add smd smd9");
            File.WriteAllBytes(_image, new byte[4096]);

            Assert.That(_machine.StorageManager.Mount("smd9", 0, _image, false), Is.True);
            Assert.That(_machine.GetController("smd9"), Is.InstanceOf<RetroCore.Buses.NDBus.NDBusDiscControllerSMD>());
        }

        [Test]
        public void Add_WithoutTypeAndName_ShowsTheUsage_AndAddsNothing()
        {
            int before = _machine.GetControllerIds().Count;

            _run.RunText("device.controller.add floppy");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines.Count, Is.EqualTo(12));
            Assert.That(_run.Lines[0], Is.EqualTo("Usage: device.controller.add <type> <id>"));
            Assert.That(_run.Lines[3], Is.EqualTo("  ND-100/500: scsi, smb, floppy, winchester, papertape, terminal"));
            Assert.That(_run.Lines[11], Is.EqualTo("Note: Controller type must be supported by the current machine"));
            Assert.That(_machine.GetControllerIds().Count, Is.EqualTo(before));
        }

        [Test]
        public void Add_ANameThatIsTaken_IsAnError_AndKeepsTheFirstController()
        {
            _run.RunText("device.controller.add floppy floppy9");
            object first = _machine.GetController("floppy9")!;
            _run.Clear();

            _run.RunText("device.controller.add smd floppy9");

            Assert.That(_run.Errors, Is.EqualTo(new[] { "Error: Controller 'floppy9' already exists" }));
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Use 'device.controller.remove' first, or choose a different ID" }));
            Assert.That(_machine.GetController("floppy9"), Is.SameAs(first));
        }

        [Test]
        public void Add_ATypeTheMachineDoesNotHave_IsAnError()
        {
            _run.RunText("device.controller.add scsi scsi9");

            Assert.That(_run.Errors, Is.EqualTo(new[] { "Error: Failed to create controller of type 'scsi'" }));
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Controller type may not be supported by ND100Machine",
                "Use 'device.controller.add' without parameters to see available types",
            }));
            Assert.That(_machine.HasController("scsi9"), Is.False);
        }

        [Test]
        public void Remove_TakesTheControllerOut()
        {
            _run.RunText("device.controller.add floppy floppy9");
            _run.Clear();

            _run.RunText("device.controller.remove floppy9");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Removed controller: floppy9" }));
            Assert.That(_machine.HasController("floppy9"), Is.False);
        }

        [Test]
        public void Remove_WithAnImageMounted_WarnsAndTakesTheImageOut()
        {
            _run.RunText("device.controller.add floppy floppy9");
            File.WriteAllBytes(_image, new byte[4096]);
            Assert.That(_machine.StorageManager.Mount("floppy9", 0, _image, false), Is.True);
            _run.Clear();

            _run.RunText("device.controller.remove floppy9");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Warning: Controller 'floppy9' has 1 mounted device(s)",
                "All devices will be unmounted automatically",
                "Removed controller: floppy9",
            }));
            Assert.That(_machine.StorageManager.IsMounted("floppy9", 0), Is.False);
            Assert.That(_machine.HasController("floppy9"), Is.False);
        }

        [Test]
        public void Remove_AnUnknownName_IsAnError()
        {
            int before = _machine.GetControllerIds().Count;

            _run.RunText("device.controller.remove nothere");

            Assert.That(_run.Errors, Is.EqualTo(new[] { "Error: Controller 'nothere' not found" }));
            Assert.That(_run.Lines, Is.Empty);
            Assert.That(_machine.GetControllerIds().Count, Is.EqualTo(before));
        }

        [Test]
        public void Remove_WithoutAName_ShowsTheUsage()
        {
            int before = _machine.GetControllerIds().Count;

            _run.RunText("device.controller.remove");

            Assert.That(_run.Lines, Is.EqualTo(new[] { "Usage: device.controller.remove <controller>" }));
            Assert.That(_machine.GetControllerIds().Count, Is.EqualTo(before));
        }
    }
}
