//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;
using RetroCore.Common;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Storage;

using RetroFrame.Avalonia.Controls;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// A disk image another program writes to is not put in its drive. The window says so in the red strip at
    /// the top, which stays until it is closed: the status line shows the next message a moment later, and a
    /// machine with an empty drive and no reason looks broken.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class DiskInUseWindowTests
    {
        /// <summary>A disk of the setup that another program has.</summary>
        /// <param name="machineId">The machine.</param>
        /// <param name="slot">The drive.</param>
        /// <param name="fileName">The name of the image.</param>
        /// <param name="length">Its length, one the drive takes.</param>
        [AvaloniaTest]
        [TestCase("amiga500", "floppy0", "Workbench.adf", 901120)]
        [TestCase("atarist", "floppy0", "Desk.st", 737280)]
        [TestCase("pcat386", "hdd", "Dos.img", 21411840)]
        public void ADiskOfTheSetup_InUseByAnother_IsSaidUntilItIsClosed(string machineId, string slot, string fileName, int length)
        {
            using TempRetroCoreRoot temp = TempRetroCoreRoot.Create("RetroCoreDiskInUse");
            string image = Path.Combine(temp.Path, fileName);
            using (FileStream file = File.Create(image)) file.SetLength(length);
            MainWindow window = new MainWindow();
            FileStream? other = null;
            string logged = string.Empty;
            Logger.LogMessage listen = message => logged += message.LogMessage + "\n";
            try
            {
                window.Show();
                PumpFor(200);
                window.SwitchMachine(machineId);
                AppFrame frame = window.FindControl<AppFrame>("Frame")!;
                Assert.That(frame.ErrorMessage, Is.Null.Or.Empty, "nothing wrong yet");
                MachineBase machine = window.HostForTests.Engine.CurrentMachine!;
                MachineConfigKey key = new MachineConfigKey(RetroCorePaths.GetMachineFolderName(machine.GetType()), machineId);
                window.ConfigForTests.Machines.RecordMount(key, slot, 0, image, readOnly: false);

                other = DiskImageFile.Open(image, readOnly: false);
                Logger.OnLogDebugMessage += listen;
                window.SwitchMachine(machineId);
                PumpFor(200);

                Assert.That(window.HostForTests.Engine.CurrentMachine, Is.Not.Null.And.Not.SameAs(machine));
                Assert.That(frame.ErrorMessage ?? "", Does.Contain(fileName).And.Contain(slot).And.Contain("already open for writing")
                    .And.Contain("close the other one first").And.Contain("read-only"));
                Assert.That(logged, Does.Contain(fileName + " was not mounted in " + slot));

                other.Dispose();
                other = null;
                window.SwitchMachine(machineId);
                PumpFor(200);
                Assert.That(frame.ErrorMessage, Is.Null.Or.Empty, "the next start gets the disk");
            }
            finally
            {
                Logger.OnLogDebugMessage -= listen;
                other?.Dispose();
                window.Close();
            }
        }

        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }
        }
    }
}
