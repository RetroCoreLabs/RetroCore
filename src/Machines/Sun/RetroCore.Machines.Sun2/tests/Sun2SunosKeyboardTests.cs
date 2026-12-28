//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Amd;
using RetroCore.Hosting;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Sun2.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// One press of Enter at the SunOS 4.0.3 login prompt reaches the guest once.
    /// </summary>
    /// <remarks>
    /// <para>The fault, as the user saw it in the Avalonia host on the framebuffer console:
    /// pressing Enter produced Enter five times or more; letters did not.</para>
    /// <para>What the data showed. The guest read exactly the bytes a keyboard sends for one
    /// press (make 0x59, then break 0xD9 and IDLE 0x7F a tenth of a second later), nothing was
    /// dropped, and yet the shell printed its prompt six times. SunOS repeats a held key in
    /// software off its own clock, and that clock ran 8.14 times fast: the AM9513 timer chip
    /// stepped every counter on every tick whatever count source it selected (SunOS selects
    /// F2 = F1/16), and it was ticked at 2.5 MHz instead of its 4.9152 MHz F1. Letters were
    /// not hit because the host types them as text, which sends make and break together; Enter
    /// is a physical key, so the guest sees it held for as long as the user holds it.</para>
    /// </remarks>
    [TestFixture]
    public class Sun2SunosKeyboardTests
    {
        /// <summary>Scheduler ticks in one millisecond of machine time: one tick is one clock of the 10 MHz CPU.</summary>
        private const long TicksPerMs = 10_000;

        /// <summary>Runs the machine for an amount of its own time, not a number of instructions.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="milliseconds">Machine time.</param>
        /// <param name="executed">Counts the instructions, for the log.</param>
        private static void RunMachineTime(Sun2Machine machine, long milliseconds, ref long executed)
        {
            long until = machine.DeviceScheduler!.CurrentTick + milliseconds * TicksPerMs;
            while (machine.DeviceScheduler.CurrentTick < until) executed += machine.Run(100);
        }

        /// <summary>Find the SunOS 4.0.3 disk image, or return null.</summary>
        private static string? FindSunos4Image()
        {
            string? fromEnv = Environment.GetEnvironmentVariable("SUN2_SUNOS4_DISK");
            if (!string.IsNullOrEmpty(fromEnv) && File.Exists(fromEnv)) return fromEnv;

            string disks = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Sun2", "Media", "HardDisks");
            string collection = Path.Combine(disks, "sun2-sunos-collection", "micropolis1355-sun2-sunos4.0.3.img");
            if (File.Exists(collection)) return collection;
            string single = Path.Combine(disks, "micropolis1355-sun2-sunos4.0.3.img");
            return File.Exists(single) ? single : null;
        }

        /// <summary>Read a big-endian long through the MMU in the given function-code space; false when unmapped.</summary>
        private static bool TryReadLong(Sun2Machine machine, uint va, int fc, out uint value)
        {
            value = 0;
            for (uint i = 0; i < 4; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, fc, out uint pa, out int space, out _)) return false;
                value = (value << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space);
            }

            return true;
        }

        /// <summary>Append the printable bytes of a user buffer, parity bit dropped, control bytes shown.</summary>
        private static void AppendUserText(Sun2Machine machine, uint va, uint length, StringBuilder text)
        {
            if (length > 256) length = 256;
            for (uint i = 0; i < length; i++)
            {
                if (!machine.Mmu.TestAddress((va + i) & 0xFFFFFF, AccessKind.Read, 1, out uint pa, out int space, out _)) return;
                byte b = (byte)(machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space) & 0x7F);
                if (b == '\n') text.Append("\\n");
                else if (b == '\r') text.Append("\\r");
                else if (b >= 32 && b < 127) text.Append((char)b);
                else text.Append("<" + b.ToString("X2") + ">");
            }
        }

        /// <summary>Count the non-overlapping occurrences of <paramref name="needle"/> in <paramref name="haystack"/>.</summary>
        private static int CountOf(string haystack, string needle)
        {
            int count = 0;
            int at = haystack.IndexOf(needle, StringComparison.Ordinal);
            while (at >= 0)
            {
                count++;
                at = haystack.IndexOf(needle, at + needle.Length, StringComparison.Ordinal);
            }

            return count;
        }

        /// <summary>
        /// Program the timer as SunOS 4.0.3 does and count its interrupts over one machine second
        /// of the machine's own scheduler: counter 2 at 50 Hz, counter 1 at 40 Hz.
        /// </summary>
        /// <remarks>
        /// The mode and load values were read back from the chip in a running SunOS 4.0.3 guest:
        /// both counters 0x0C22 (count F2, repeat, reload from Load, TC toggled), counter 1 load
        /// 7680, counter 2 load 6144. On the real board F2 is 4.9152 MHz / 16 = 307200 Hz, so
        /// they run at 40 and 50 Hz. This port measured 325 and 407.
        /// </remarks>
        [Test]
        public void Sun2_Stc_SunosClockProgramming_RunsAtTheRealRate()
        {
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            machine.Reset();
            Am9513STC stc = machine.Stc;

            int counter1 = 0;
            int counter2 = 0;
            stc.OnInterruptTimer += (state, timerId) =>
            {
                if (!state) return;
                if (timerId == 1) counter1++;
                else if (timerId == 2) counter2++;
                // Acknowledge as the kernel does: "clear output n".
                stc.Write(0x02, 0x00);
                stc.Write(0x03, (byte)(0xE0 | timerId));
            };

            // 16-bit bus, then mode and load for counters 1 and 2, then load and arm both.
            stc.Write(0x02, 0x00); stc.Write(0x03, 0xEF);
            for (byte c = 1; c <= 2; c++)
            {
                stc.Write(0x02, 0x00); stc.Write(0x03, c);
                stc.Write(0x00, 0x0C); stc.Write(0x01, 0x22);
                ushort load = c == 1 ? (ushort)7680 : (ushort)6144;
                stc.Write(0x00, (byte)(load >> 8)); stc.Write(0x01, (byte)load);
            }

            stc.Write(0x02, 0x00); stc.Write(0x03, 0x63);

            DeviceScheduler scheduler = machine.DeviceScheduler!;
            for (int i = 0; i < 10_000_000; i++) scheduler.ProcessTick();

            Assert.Multiple(() =>
            {
                Assert.That(counter2, Is.InRange(49, 50), "counter 2, the SunOS clock, at 50 Hz");
                Assert.That(counter1, Is.InRange(39, 40), "counter 1 at 40 Hz");
            });
        }

        /// <summary>
        /// Boot to "login:", type "root" as the Avalonia host does (text events), then press Enter
        /// as the host does (a key-down, and a key-up a tenth of a second of machine time later),
        /// all through <see cref="HostInputDispatch"/>. The shell must prompt once.
        /// </summary>
        [Test]
        public void Sun2_Sunos403_OneEnterHeldATenthOfASecond_ReachesTheShellOnce()
        {
            string? image = FindSunos4Image();
            if (image == null)
            {
                Assert.Ignore("SunOS 4.0.3 disk image not present (set SUN2_SUNOS4_DISK, or put "
                    + "micropolis1355-sun2-sunos4.0.3.img under Documents/RetroCore/Machines/Sun2/Media/HardDisks).");
                return;
            }

            string copy = Path.Combine(Path.GetTempPath(), "sun2-sunos403-kbd-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            Sun2Machine machine = Sun2TestFixtureFactory.Create("120");
            try
            {
                machine.Reset();
                Assert.That(machine.MountFile("scsi", 0, copy, readOnly: false), Is.True, "mount the disk at target 0");

                long executed = 0;
                StringBuilder userOutput = new StringBuilder();
                StringBuilder log = new StringBuilder();
                List<byte> enterBytes = new List<byte>();
                bool tracing = false;
                bool enterPhase = false;
                int level5 = 0;
                int level7 = 0;

                machine.Cpu68010.ExceptionEntered += (pcAtEntry, handlerPc, vector, fault) =>
                {
                    // Autovectors 29 and 31 are levels 5 (the SunOS clock) and 7 (the PROM's NMI).
                    if (vector == 29) level5++;
                    else if (vector == 31) level7++;

                    // TRAP #0 from user mode, call 4: write(fd, buffer, count).
                    if (vector != 32) return;
                    if (!TryReadLong(machine, machine.Cpu68010.State.SSP, 5, out uint frame) || ((frame >> 16) & 0x2000) != 0) return;
                    uint usp = machine.Cpu68010.State.USP;
                    if (TryReadLong(machine, usp, 1, out uint number) && number == 4
                        && TryReadLong(machine, usp + 12, 1, out uint buffer)
                        && TryReadLong(machine, usp + 16, 1, out uint count))
                    {
                        int before = userOutput.Length;
                        AppendUserText(machine, buffer, count, userOutput);
                        if (tracing) log.AppendLine($"{executed,12} write: \"{userOutput.ToString(before, userOutput.Length - before)}\"");
                    }
                };

                // Every byte the guest reads from the keyboard line (SCC channel A data: address
                // bit 2 selects channel A, bit 1 data, on the Sun-2's keyboard SCC).
                machine.SccKeyboardMouse.OnRegisterAccess += (address, value, isWrite) =>
                {
                    if (!tracing || isWrite) return;
                    if (((address >> 2) & 1) == 0 || ((address >> 1) & 1) == 0) return;
                    log.AppendLine($"{executed,12} keyboard byte 0x{value:X2}");
                    if (enterPhase) enterBytes.Add(value);
                };

                while (executed < 600_000_000L)
                {
                    executed += machine.Run(1 << 20);
                    if (userOutput.ToString().Contains("login:")) break;
                }

                Assert.That(userOutput.ToString(), Does.Contain("login:"), "getty prints the login prompt");

                // Settle, then measure the guest's clock over one machine second.
                executed += machine.Run(10_000_000);
                level5 = 0;
                level7 = 0;
                RunMachineTime(machine, 1000, ref executed);
                int clockPerSecond = level5;
                int nmiPerSecond = level7;

                tracing = true;
                string text = "root";
                for (int i = 0; i < text.Length; i++)
                {
                    log.AppendLine($"{executed,12} host text '{text[i]}'");
                    HostInputDispatch.Apply(HostInputEvent.Text(text[i]), machine, machine, null);
                    RunMachineTime(machine, 150, ref executed);
                }

                int outputBeforeEnter = userOutput.Length;
                enterPhase = true;
                log.AppendLine($"{executed,12} host key-down Enter");
                HostInputDispatch.Apply(HostInputEvent.KeyDown(HostKey.Enter), machine, machine, null);
                RunMachineTime(machine, 100, ref executed);
                log.AppendLine($"{executed,12} host key-up Enter");
                HostInputDispatch.Apply(HostInputEvent.KeyUp(HostKey.Enter), machine, machine, null);

                // Login and the shell's start take the 10 MHz machine more than five seconds of its
                // own time. Five seconds more after the prompt: a repeated Enter would prompt again.
                for (int second = 0; second < 60 && CountOf(userOutput.ToString(outputBeforeEnter, userOutput.Length - outputBeforeEnter), "# ") == 0; second++)
                {
                    RunMachineTime(machine, 1000, ref executed);
                }
                log.AppendLine($"{executed,12} five more seconds");
                RunMachineTime(machine, 5000, ref executed);

                string afterEnter = userOutput.ToString(outputBeforeEnter, userOutput.Length - outputBeforeEnter);
                TestContext.Out.WriteLine($"clock {clockPerSecond}/s, NMI {nmiPerSecond}/s");
                TestContext.Out.WriteLine(log.ToString());

                Assert.Multiple(() =>
                {
                    Assert.That(clockPerSecond, Is.InRange(49, 51), "the SunOS clock (level 5) runs at 50 Hz of machine time");
                    Assert.That(nmiPerSecond, Is.InRange(39, 41), "the level-7 timer runs at 40 Hz of machine time");
                    Assert.That(enterBytes, Is.EqualTo(new byte[] { 0x59, 0xD9, 0x7F }),
                        "the guest reads one make, one break and IDLE for one press");
                    Assert.That(afterEnter, Does.Contain("Last login"), "the Enter logs root in");
                    Assert.That(CountOf(afterEnter, "# "), Is.EqualTo(1), "the shell prompts once: one Enter, no repeats");
                });
            }
            finally
            {
                // The storage layer keeps the image file open until it is unmounted.
                machine.Unmount("scsi", 0);
                File.Delete(copy);
            }
        }
    }
}
