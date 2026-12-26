//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.LogicalTree;
using RetroCore.Desktop.Controls;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Covers the Convert... buttons beside the hard disks on the settings window's Media page and
    /// the window they open: shown only while the machine is off, shape filled in from the disk, a
    /// raw disk becomes a VHD and back with the same bytes.
    /// </summary>
    /// <remarks>
    /// Works on disks made in a temporary folder of its own, never on real images. The folder is
    /// removed inside each test body (written when TearDown did not run under AvaloniaTest; it does since Avalonia 12).
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class ConvertDiskWindowTests
    {
        /// <summary>
        /// The buttons are there with the machine off; with it running there are none and a line
        /// says to power it off.
        /// </summary>
        [AvaloniaTest]
        public void Buttons_OnlyWhileTheMachineIsOff()
        {
            string[] labels = { "hdd 0: a.img", "hdd 1: b.vhd" };
            string[] paths = { "a.img", "b.vhd" };

            HardDiskConvertPanel off = new HardDiskConvertPanel(labels, paths, machineOff: true);
            Assert.That(Find<Button>(off, "convert-disk-0"), Is.Not.Null);
            Assert.That(Find<Button>(off, "convert-disk-1"), Is.Not.Null);
            Assert.That(Find<TextBlock>(off, "convert-disk-off-note"), Is.Null);

            HardDiskConvertPanel on = new HardDiskConvertPanel(labels, paths, machineOff: false);
            Assert.That(Find<Button>(on, "convert-disk-0"), Is.Null);
            Assert.That(Find<TextBlock>(on, "convert-disk-off-note"), Is.Not.Null);
        }

        /// <summary>
        /// A raw disk whose partition table gives 615/4/17 opens with that shape filled in; Convert
        /// writes a VHD; the VHD's window converts back to the same bytes.
        /// </summary>
        [AvaloniaTest]
        public void RawToVhdToRaw_ShapeFilledIn_SameBytes()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rc-convert-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string raw = Path.Combine(dir, "disk.img");
                byte[] disk = MakeDisk();
                File.WriteAllBytes(raw, disk);

                ConvertDiskWindow w = new ConvertDiskWindow(raw);
                Assert.That(Find<TextBox>(w, "convert-cylinders")!.Text, Is.EqualTo("615"));
                Assert.That(Find<TextBox>(w, "convert-heads")!.Text, Is.EqualTo("4"));
                Assert.That(Find<TextBox>(w, "convert-sectors")!.Text, Is.EqualTo("17"));
                Assert.That(w.TryConvert(), Is.True, Find<TextBlock>(w, "convert-problem")!.Text);
                string vhd = Path.Combine(dir, "disk.vhd");
                Assert.That(w.CreatedPath, Is.EqualTo(vhd));
                Assert.That(new FileInfo(vhd).Length, Is.EqualTo(disk.Length + 512));

                // A second try finds the new file there and refuses.
                Assert.That(w.TryConvert(), Is.False);
                Assert.That(Find<TextBlock>(w, "convert-problem")!.Text, Does.Contain("already exists"));

                ConvertDiskWindow back = new ConvertDiskWindow(vhd);
                Find<TextBox>(back, "convert-target")!.Text = Path.Combine(dir, "back.img");
                Assert.That(back.TryConvert(), Is.True, Find<TextBlock>(back, "convert-problem")!.Text);
                Assert.That(File.ReadAllBytes(Path.Combine(dir, "back.img")), Is.EqualTo(disk));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        // A 615/4/17 disk (20 MB) with sector 0 holding one partition from sector 17 to the end,
        // its end position cylinder 614 head 3 sector 17 - as a real DOS disk has it.
        private static byte[] MakeDisk()
        {
            byte[] disk = new byte[615 * 4 * 17 * 512];
            disk[446] = 0x80;
            disk[446 + 1] = 1;
            disk[446 + 2] = 1;
            disk[446 + 4] = 0x06;
            disk[446 + 5] = 3;
            disk[446 + 6] = 0x91;
            disk[446 + 7] = 0x66;
            BitConverter.GetBytes(17u).CopyTo(disk, 446 + 8);
            BitConverter.GetBytes((uint)(615 * 4 * 17 - 17)).CopyTo(disk, 446 + 12);
            disk[510] = 0x55;
            disk[511] = 0xAA;
            disk[1000] = 0x42;
            return disk;
        }

        private static T? Find<T>(ILogical root, string name) where T : Control
        {
            if (root is T c && c.Name == name)
            {
                return c;
            }
            System.Collections.Generic.IReadOnlyList<ILogical> kids = (System.Collections.Generic.IReadOnlyList<ILogical>)root.LogicalChildren;
            for (int i = 0; i < kids.Count; i++)
            {
                T? f = Find<T>(kids[i], name);
                if (f != null)
                {
                    return f;
                }
            }
            return null;
        }
    }
}
