//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Sun3.Tests.Fixtures;
// WR1 RIE bits are D3+D4 (mask 0x18). RIE-disabled = 00. See Z8530InterruptModeBits.RxInterruptMode.
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Definitive diagnostic for the "console.show ttya, type a few keys,
    /// console.hide → host F12 goes sluggish + Sun keyboard input dies"
    /// symptom. Boots SunOS 4.1.1 to multi-user, snapshots the state of
    /// WR1 (RX-interrupt enable) on every SCC channel, then mimics the
    /// host's console.show path: TryQueueReceiveData(ttya, 'r'),'o','o','t','\n'
    /// is pushed into the console SCC channel A RX FIFO. Then runs another
    /// ~200M instructions and reports:
    ///
    ///   * WR1 RIE state on ttya (zs0 ChA) AT THE MOMENT OF TYPING.
    ///     If RIE is clear, our chip won't even raise the IRQ — bytes
    ///     pile up silently in the FIFO, no storm. SunOS behaves as
    ///     designed.
    ///   * IRQ rises/falls on the console SCC during post-injection window.
    ///     If thousands → storm confirmed → kernel ISR is NOT draining
    ///     the FIFO via RR8 reads on ttya (which it should per SunOS
    ///     sundev/zs_async.c null-handler + async-rxint).
    ///   * RX FIFO depth at the end of the run.
    ///     If non-zero → kernel never read those bytes → storm is real.
    ///   * Same metrics for the keyboard SCC (zs1) as a control —
    ///     keyboard should NOT have been affected by the injection.
    /// </summary>
    [TestFixture]
    public sealed class Sun3_60_ConsoleTtyaRxStormDiagnosticTests
    {
        private static readonly string SunosImagePath = Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..", "test-fixtures", "HD0.sun360.sunos-4-1-1.img");

        private const long BootInstructions = 1_450_000_000L;
        private const long PostInjectionWindow = 200_000_000L;
        private const int BatchSize = 4096;

        [Test]
        public void Sun3_60_TypingAtTtya_AfterMultiUser_ProbeChipState()
        {
            string imagePath = Path.GetFullPath(SunosImagePath);
            if (!File.Exists(imagePath))
            {
                Assert.Ignore("SunOS 4.1.1 disk image not present at " + imagePath);
                return;
            }

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            using Sun3TempDiskCopy disk = Sun3TempDiskCopy.Mount(machine, imagePath);

            long retired = 0;
            int kbdRiseDuringBoot = 0, kbdFallDuringBoot = 0;
            int conRiseDuringBoot = 0, conFallDuringBoot = 0;
            int kbdRisePostInject = 0, kbdFallPostInject = 0;
            int conRisePostInject = 0, conFallPostInject = 0;
            bool postInjectionPhase = false;

            Z8530InterruptChanged kbdProbe = state =>
            {
                if (!postInjectionPhase) { if (state) kbdRiseDuringBoot++; else kbdFallDuringBoot++; }
                else { if (state) kbdRisePostInject++; else kbdFallPostInject++; }
            };
            Z8530InterruptChanged conProbe = state =>
            {
                if (!postInjectionPhase) { if (state) conRiseDuringBoot++; else conFallDuringBoot++; }
                else { if (state) conRisePostInject++; else conFallPostInject++; }
            };

            machine.SccKeyboard.OnInterruptChanged += kbdProbe;
            machine.SccConsole.OnInterruptChanged += conProbe;

            try
            {
                machine.Reset();

                // Phase 1: boot to multi-user `login:`.
                while (retired < BootInstructions)
                {
                    int remaining = (int)(BootInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }

                // Snapshot WR1 + FIFO state AT THE MOMENT THE USER WOULD TYPE.
                byte conChA_WR1_atInject = machine.SccConsole.DiagChannelA_WR1;
                byte conChB_WR1_atInject = machine.SccConsole.DiagChannelB_WR1;
                byte kbdChA_WR1_atInject = machine.SccKeyboard.DiagChannelA_WR1;
                byte kbdChB_WR1_atInject = machine.SccKeyboard.DiagChannelB_WR1;
                byte conWR9_atInject = machine.SccConsole.DiagWR9;
                byte kbdWR9_atInject = machine.SccKeyboard.DiagWR9;
                int conChA_FifoBefore = machine.SccConsole.DiagChannelA_FifoCount;
                int kbdChA_FifoBefore = machine.SccKeyboard.DiagChannelA_FifoCount;
                long conIrqBeforeInject = machine.SccConsole.IrqRiseTotalCount;
                long kbdIrqBeforeInject = machine.SccKeyboard.IrqRiseTotalCount;

                // Phase 2: inject "root\n" into ttya (zs0 channel A) — same path
                // retrocore-cli's console.show + TEXTINPUT takes.
                postInjectionPhase = true;
                byte[] keystrokes = System.Text.Encoding.ASCII.GetBytes("root\n");
                int accepted = 0;
                foreach (byte b in keystrokes)
                {
                    if (machine.SccConsole.TryQueueReceiveData(channelA: true, b)) accepted++;
                }

                // Phase 3: run the post-injection window.
                long endTarget = retired + PostInjectionWindow;
                while (retired < endTarget)
                {
                    int remaining = (int)(endTarget - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    if (thisBatch == 0) break;
                    if (machine.M68K.State.HaltedFlag != 0) break;
                }

                byte conChA_WR1_atEnd = machine.SccConsole.DiagChannelA_WR1;
                int conChA_FifoAfter = machine.SccConsole.DiagChannelA_FifoCount;
                int kbdChA_FifoAfter = machine.SccKeyboard.DiagChannelA_FifoCount;
                long conIrqAfter = machine.SccConsole.IrqRiseTotalCount;
                long kbdIrqAfter = machine.SccKeyboard.IrqRiseTotalCount;
                bool conRieAtInject = (conChA_WR1_atInject & 0x18) != 0x00;
                bool kbdRieAtInject = (kbdChA_WR1_atInject & 0x18) != 0x00;

                TestContext.Out.WriteLine(
                    "===== Sun-3/60 console-ttya RX-storm diagnostic =====\n"
                    + $"Boot completed at instr     : {BootInstructions:N0}\n"
                    + $"Total retired              : {retired:N0}\n"
                    + "\n"
                    + "AT MOMENT OF INJECTION (immediately after boot):\n"
                    + $"  Console SCC (zs0) ChA WR1 : 0x{conChA_WR1_atInject:X2}   RIE={(conRieAtInject ? "ENABLED" : "disabled")}\n"
                    + $"  Console SCC (zs0) ChB WR1 : 0x{conChB_WR1_atInject:X2}\n"
                    + $"  Console SCC (zs0) WR9     : 0x{conWR9_atInject:X2}\n"
                    + $"  Console SCC ChA FIFO depth: {conChA_FifoBefore}\n"
                    + $"  Keyboard SCC (zs1) ChA WR1: 0x{kbdChA_WR1_atInject:X2}   RIE={(kbdRieAtInject ? "ENABLED" : "disabled")}\n"
                    + $"  Keyboard SCC (zs1) ChB WR1: 0x{kbdChB_WR1_atInject:X2}\n"
                    + $"  Keyboard SCC (zs1) WR9    : 0x{kbdWR9_atInject:X2}\n"
                    + $"  Keyboard SCC ChA FIFO     : {kbdChA_FifoBefore}\n"
                    + "\n"
                    + $"Injected {accepted}/{keystrokes.Length} bytes into Console ChA (zs0/ttya RX).\n"
                    + "\n"
                    + "AFTER 200M instructions:\n"
                    + $"  Console SCC ChA FIFO depth: {conChA_FifoAfter}  (was {conChA_FifoBefore} before injection)\n"
                    + $"  Console SCC ChA WR1       : 0x{conChA_WR1_atEnd:X2}\n"
                    + $"  Keyboard SCC ChA FIFO     : {kbdChA_FifoAfter}\n"
                    + "\n"
                    + "IRQ rise edge counts (chip OnInterruptChanged):\n"
                    + $"  Console SCC during boot   : rises={conRiseDuringBoot}  falls={conFallDuringBoot}\n"
                    + $"  Console SCC post-inject   : rises={conRisePostInject}  falls={conFallPostInject}\n"
                    + $"  Keyboard SCC during boot  : rises={kbdRiseDuringBoot}  falls={kbdFallDuringBoot}\n"
                    + $"  Keyboard SCC post-inject  : rises={kbdRisePostInject}  falls={kbdFallPostInject}\n"
                    + "\n"
                    + "IrqRiseTotalCount deltas during post-inject window:\n"
                    + $"  Console SCC               : {conIrqAfter - conIrqBeforeInject:N0}\n"
                    + $"  Keyboard SCC              : {kbdIrqAfter - kbdIrqBeforeInject:N0}\n"
                    + "\n"
                    + "INTERPRETATION:\n"
                    + (conRieAtInject
                        ? "  * RIE is ENABLED on ttya at multi-user → SunOS has someone open on ttya,\n"
                          + "    so injecting bytes WILL fire IRQs. If FIFO depth at end > 0, the kernel\n"
                          + "    ISR is not draining → real storm. If FIFO drained to 0, ISR is fine and\n"
                          + "    the symptom must be from something else.\n"
                        : "  * RIE is DISABLED on ttya at multi-user → SunOS has nobody open on ttya,\n"
                          + "    so injecting bytes should pile up silently with NO IRQ fired. If\n"
                          + "    post-inject rise count > 0, our chip is wrong (firing IRQ despite RIE\n"
                          + "    being cleared). If 0, our chip is correct and the user-reported hang\n"
                          + "    must originate elsewhere (renderer? something else?).\n"));

                Assert.Pass("Diagnostic complete — see test output for verdict.");
            }
            finally
            {
                machine.SccKeyboard.OnInterruptChanged -= kbdProbe;
                machine.SccConsole.OnInterruptChanged -= conProbe;
            }
        }
    }
}
