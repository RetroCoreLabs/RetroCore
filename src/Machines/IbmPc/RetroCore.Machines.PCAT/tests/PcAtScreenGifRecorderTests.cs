//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Machines.Base.Recording;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// <see cref="ScreenGifRecorder"/> on a real machine: the CS4031 board's AMI BIOS start-up is
    /// filmed at 10 frames per second of machine time.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class PcAtScreenGifRecorderTests
    {
        [Test]
        public void BiosStartUp_IsFilmedAtTenFramesPerSecondOfMachineTime()
        {
            string path = Path.Combine(Path.GetTempPath(), "retrocore-gif-recorder-" + Guid.NewGuid().ToString("N") + ".gif");
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            try
            {
                machine.Reset();
                ScreenGifRecorder recorder = new ScreenGifRecorder(machine, machine.Video, path, 10);
                Assert.That(recorder.Start(), Is.True, "the board has a device scheduler");
                long startTick = machine.DeviceScheduler!.CurrentTick;
                machine.Run(60_000_000);
                recorder.Stop();
                double seconds = (machine.DeviceScheduler.CurrentTick - startTick) / machine.DeviceScheduler.CpuClockSpeed;
                TestContext.Progress.WriteLine("machine time " + seconds.ToString("0.000") + " s, looks " + recorder.Looks
                    + ", frames " + recorder.FrameCount + ", files " + recorder.Parts);

                // One look per tenth of a second of machine time (one either way at the ends).
                Assert.That(recorder.Looks, Is.InRange((long)(seconds * 10) - 1, (long)(seconds * 10) + 1));
                // The screen changes during the start-up, so more than one different frame.
                Assert.That(recorder.FrameCount, Is.GreaterThan(1));
                byte[] gif = File.ReadAllBytes(path);
                Assert.That(System.Text.Encoding.ASCII.GetString(gif, 0, 6), Is.EqualTo("GIF89a"));
                Assert.That(gif[gif.Length - 1], Is.EqualTo(0x3B), "the file ends with the GIF trailer");

                // Stopped: more running takes no more looks.
                long looks = recorder.Looks;
                machine.Run(10_000_000);
                Assert.That(recorder.Looks, Is.EqualTo(looks));
            }
            finally
            {
                machine.Dispose();
                for (int part = 1; part <= 9; part++)
                {
                    string file = part == 1 ? path : Path.ChangeExtension(path, null) + "-" + part.ToString("D2") + ".gif";
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                    }
                }
            }
        }
    }
}
