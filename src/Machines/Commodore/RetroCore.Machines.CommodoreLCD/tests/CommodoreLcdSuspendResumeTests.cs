//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// End-to-end validation of the working NVRAM suspend/resume: a running app is captured into a
    /// restorable suspend image (the KERNAL's own validity marker, stamped by the real L84FA shutdown),
    /// and a fresh machine restores it — resuming the app instead of landing in the
    /// "COULD NOT RESTORE PREVIOUS STATE" recovery screen.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdSuspendResumeTests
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

        // The KERNAL diverts here when the saved image's validity marker does not check out.
        private const ushort CouldNotRestorePc = 0x8582;

        [Test]
        public void CaptureSuspendImage_ThenFreshMachineResumes_TheRunningBasic()
        {
            // 1. Bring up a live BASIC session (RTC pinned so boot + keyboard timing are deterministic).
            CommodoreLcdMachine live = new CommodoreLcdMachine();
            live.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            live.BootToApp(CommodoreLcdApp.Basic);
            Assert.That(ScreenContains(live, "COMMODORE LCD BASIC"), Is.True, "Pre-condition: BASIC must be up.");

            // 2. Capture a restorable suspend image of the running session. This must NOT disturb the
            //    live machine — it keeps running afterwards.
            byte[] image = live.CaptureSuspendImage();
            Assert.That(image, Is.Not.Null);
            Assert.That(image.Length, Is.EqualTo(0x20000));

            // The live session is untouched: it still executes a typed line.
            string typedLive = "?2+5\r";
            for (int i = 0; i < typedLive.Length; i++) live.Keyboard.QueueChar(typedLive[i]);
            for (int t = 0; t < 120 && live.Keyboard.QueuedCount > 0; t++) live.Run(250_000);
            live.Run(8_000_000);
            Assert.That(ScreenContains(live, "7"), Is.True, "Capturing the image must not disturb the live session ( ?2+5 → 7 ).");

            // 3. A fresh machine restores the image and warm-boots — it must RESUME, not fail.
            CommodoreLcdMachine restored = new CommodoreLcdMachine();
            restored.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            restored.RestoreNvram(image);

            // Watch the warm boot: it must never divert to the COULD-NOT-RESTORE screen.
            bool diverted = false;
            for (int i = 0; i < 4_000_000; i++)
            {
                if (restored.Cpu65C02.Registers.State.PC == CouldNotRestorePc) { diverted = true; break; }
                restored.Run(1);
            }
            Assert.That(diverted, Is.False, "A captured suspend image must restore (never hit $8582 COULD NOT RESTORE).");

            // 4. The resumed app is BASIC and is interactive: a typed line executes.
            restored.Run(8_000_000);
            string typed = "?3+4\r";
            for (int i = 0; i < typed.Length; i++) restored.Keyboard.QueueChar(typed[i]);
            for (int t = 0; t < 120 && restored.Keyboard.QueuedCount > 0; t++) restored.Run(250_000);
            restored.Run(8_000_000);

            Assert.That(ScreenContains(restored, "7"), Is.True,
                "The resumed BASIC must execute the typed line and print 7.");
        }

        [Test]
        public void SavedV1541File_SurvivesAReboot()
        {
            // 1. Boot BASIC and DSAVE a one-line program to the V1541 RAM disk.
            CommodoreLcdMachine live = new CommodoreLcdMachine();
            live.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            live.BootToApp(CommodoreLcdApp.Basic);
            Type(live, "10 PRINT\"HELLO\"\r");
            Tap(live, HostKey.F5);     // DSAVE"
            Type(live, "T\r");
            Assert.That(ScreenContains(live, "ERROR"), Is.False, "Pre-condition: DSAVE must succeed.");

            // 2. Capture and "reboot" into a fresh machine.
            byte[] image = live.CaptureSuspendImage();
            CommodoreLcdMachine rebooted = new CommodoreLcdMachine();
            rebooted.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            rebooted.RestoreNvram(image);
            rebooted.Run(12_000_000);

            // 3. The DIRECTORY still lists the saved PRG — the RAM disk contents survived the reboot.
            Tap(rebooted, HostKey.F3);
            rebooted.Run(6_000_000);
            Assert.That(ScreenContains(rebooted, "PRG"), Is.True,
                "The DSAVE'd V1541 file must still be in the directory after a reboot.");
        }

        [Test]
        public void TryResumeSavedState_FromDisk_RestoresTheSession()
        {
            string dir = Path.Combine(Path.GetTempPath(), "clcd-resume-" + Guid.NewGuid().ToString("N"));
            try
            {
                // 1. A persistent session boots BASIC, then saves to disk (force, so it writes even though
                //    we are not waiting out the autosave debounce).
                CommodoreLcdMachine first = new CommodoreLcdMachine
                {
                    NvramDirectoryOverride = dir,
                    PersistStateAcrossSessions = true,
                };
                first.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
                first.BootToApp(CommodoreLcdApp.Basic);
                int saved = first.SaveNonVolatileMemory(force: true);
                Assert.That(saved, Is.EqualTo(1), "The session must have been written to disk.");
                Assert.That(File.Exists(Path.Combine(dir, "nvram.bin")), Is.True);

                // 2. A fresh machine resumes straight from disk — no cold boot, BASIC comes back.
                CommodoreLcdMachine second = new CommodoreLcdMachine
                {
                    NvramDirectoryOverride = dir,
                    PersistStateAcrossSessions = true,
                };
                second.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
                bool resumed = second.TryResumeSavedState();
                Assert.That(resumed, Is.True, "TryResumeSavedState must restore the saved session.");

                second.Run(8_000_000);
                Type(second, "?6+1\r");
                Assert.That(ScreenContains(second, "7"), Is.True, "The resumed BASIC must run a typed line.");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* best effort */ }
            }
        }

        [Test]
        public void TryResumeSavedState_NoSavedImage_ReturnsFalse()
        {
            string dir = Path.Combine(Path.GetTempPath(), "clcd-empty-" + Guid.NewGuid().ToString("N"));
            CommodoreLcdMachine machine = new CommodoreLcdMachine
            {
                NvramDirectoryOverride = dir,
                PersistStateAcrossSessions = true,
            };
            Assert.That(machine.TryResumeSavedState(), Is.False, "With no saved image, resume must report cold boot.");
        }

        /// <summary>
        /// A change of the user's is in the file soon after it is made, and the file written while
        /// the machine runs brings the change back.
        /// </summary>
        [Test]
        public void AFileSavedInTheMachine_IsWrittenWhileTheMachineRuns()
        {
            string dir = Path.Combine(Path.GetTempPath(), "clcd-autosave-" + Guid.NewGuid().ToString("N"));
            try
            {
                CommodoreLcdMachine first = ResumedBasic(dir);
                Type(first, "10 PRINT\"HELLO\"\r");
                File.Delete(Path.Combine(dir, "nvram.bin"));
                Tap(first, HostKey.F5);     // DSAVE"
                Type(first, "T\r");          // runs on for about 15 seconds after the last key
                Assert.That(File.Exists(Path.Combine(dir, "nvram.bin")), Is.True, "written by itself");

                CommodoreLcdMachine second = Persistent(dir);
                Assert.That(second.TryResumeSavedState(), Is.True);
                second.Run(8_000_000);
                Tap(second, HostKey.F3);
                second.Run(6_000_000);
                Assert.That(ScreenContains(second, "PRG"), Is.True, "the file is in the directory");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// The change is written within two seconds of the machine's time: a second until it is
        /// seen, and the time the second machine needs to stamp the image.
        /// </summary>
        [Test]
        public void AChange_IsWrittenWithinTwoSecondsOfMachineTime()
        {
            string dir = Path.Combine(Path.GetTempPath(), "clcd-autosave-" + Guid.NewGuid().ToString("N"));
            try
            {
                CommodoreLcdMachine machine = ResumedBasic(dir);
                RunFor(machine, 30);
                File.Delete(Path.Combine(dir, "nvram.bin"));

                machine.Mmu.Ram[0x9000] ^= 0xFF;
                RunFor(machine, 2);

                Assert.That(File.Exists(Path.Combine(dir, "nvram.bin")), Is.True);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// A resumed machine nobody touches writes nothing, neither while it runs nor when the
        /// program closes: its own counters, the clock and the blinking cursor are no change.
        /// </summary>
        /// <param name="app">The application in use.</param>
        [TestCase(CommodoreLcdApp.Basic)]
        [TestCase(CommodoreLcdApp.Menu)]
        [TestCase(CommodoreLcdApp.TShell)]
        [TestCase(CommodoreLcdApp.WordProcessor)]
        [TestCase(CommodoreLcdApp.Terminal)]
        public void AMachineNobodyTouches_WritesNothing(CommodoreLcdApp app)
        {
            string dir = Path.Combine(Path.GetTempPath(), "clcd-autosave-" + Guid.NewGuid().ToString("N"));
            try
            {
                CommodoreLcdMachine machine = Resumed(dir, app);
                File.Delete(Path.Combine(dir, "nvram.bin"));

                Assert.That(machine.SaveNonVolatileMemory(), Is.Zero, "closed at once");
                RunFor(machine, 60);
                Assert.That(machine.SaveNonVolatileMemory(), Is.Zero, "closed after a minute");

                Assert.That(File.Exists(Path.Combine(dir, "nvram.bin")), Is.False);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// A program that changes the memory all the time is saved again and again, but with some
        /// seconds of the machine's time between two writes.
        /// </summary>
        [Test]
        public void AMemoryThatChangesAllTheTime_IsWrittenEveryFewSeconds()
        {
            string dir = Path.Combine(Path.GetTempPath(), "clcd-autosave-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "nvram.bin");
            try
            {
                CommodoreLcdMachine machine = ResumedBasic(dir);
                RunFor(machine, 20);
                File.Delete(file);
                int writes = 0;
                for (int tenth = 0; tenth < 300; tenth++)
                {
                    machine.Mmu.Ram[0x9000]++;
                    RunFor(machine, 0.1);
                    if (!File.Exists(file)) continue;
                    writes++;
                    File.Delete(file);
                }
                Assert.That(writes, Is.InRange(4, 7), "in 30 seconds");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        // A machine that keeps its session in a folder, with a fixed clock.
        private static CommodoreLcdMachine Persistent(string dir)
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine
            {
                NvramDirectoryOverride = dir,
                PersistStateAcrossSessions = true,
            };
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            return machine;
        }

        // The next start of a machine that was closed with BASIC in use.
        private static CommodoreLcdMachine ResumedBasic(string dir) => Resumed(dir, CommodoreLcdApp.Basic);

        // The next start of a machine that was closed with an application in use.
        private static CommodoreLcdMachine Resumed(string dir, CommodoreLcdApp app)
        {
            CommodoreLcdMachine before = Persistent(dir);
            before.BootToApp(app);
            before.SaveNonVolatileMemory(force: true);
            CommodoreLcdMachine machine = Persistent(dir);
            Assert.That(machine.TryResumeSavedState(), Is.True);
            return machine;
        }

        // Runs for a time of the machine's own clock.
        private static void RunFor(CommodoreLcdMachine m, double seconds)
        {
            long end = m.DeviceScheduler!.CurrentTime.Nanoseconds + (long)(seconds * 1e9);
            while (m.DeviceScheduler.CurrentTime.Nanoseconds < end) m.Run(4096);
        }

        private static void Type(CommodoreLcdMachine m, string s)
        {
            for (int i = 0; i < s.Length; i++) m.Keyboard.QueueChar(s[i]);
            for (int t = 0; t < 200 && m.Keyboard.QueuedCount > 0; t++) m.Run(250_000);
            m.Run(4_000_000);
        }

        private static void Tap(CommodoreLcdMachine m, HostKey k)
        {
            m.Keyboard.KeyDown(k);
            m.Run(700_000);
            m.Keyboard.KeyUp(k);
            m.Run(2_000_000);
        }

        // True when the visible character page (decoded from CBM screen codes) contains the text.
        private static bool ScreenContains(CommodoreLcdMachine machine, string text)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int row = 0; row < 16; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    char ch = c == 0x20 ? ' '
                        : (c >= 0x01 && c <= 0x1A) ? (char)('A' + c - 1)
                        : (c >= 0x30 && c <= 0x3F) ? (char)c
                        : (c >= 32 && c < 127) ? (char)c : ' ';
                    sb.Append(ch);
                }
                sb.Append('\n');
            }
            return sb.ToString().Contains(text);
        }
    }
}
