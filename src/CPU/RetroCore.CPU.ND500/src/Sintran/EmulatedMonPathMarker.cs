//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// THE "WHO ANSWERED THE MON CALLS?" MARKER.
    ///
    /// THE PROJECT GOAL is to run real ND-500/ND-5000 programs driven by REAL SINTRAN III on the
    /// emulated ND-100, with every MON call FORWARDED over the bus/octobus to that real SINTRAN.
    /// A run where our C# <see cref="SintranEmulation"/> layer answers the MON calls DOES NOT
    /// COUNT toward that goal - it proves the DOM decodes and the byte layouts are right, and
    /// nothing at all about SINTRAN, the bus, the mailbox, the swapper or the microcode.
    ///
    /// On 2026-08-24 a CPU-STAT run on the C# MON layer was reported as progress toward the real
    /// goal. The transcript looked exactly like a real run: correct CPU type, correct microprogram
    /// version, 48 MON calls, a clean MON 0B LEAVE. Nothing in the output said which layer had
    /// produced it, because the values it "decoded" were values we had handed it. That is the
    /// single easiest way to fake success on this project, and it cost a whole session.
    ///
    /// This class exists so that can never happen silently again. It does two things:
    ///
    ///   1. The FIRST time the C# emulation answers a MON call in a process, it prints a banner
    ///      to stderr. It is deliberately NOT routed through <c>Logger</c> or the MON log level -
    ///      a warning you can switch off is a warning that will be off in the run that matters.
    ///
    ///   2. It keeps a running count that any test or harness can read WITHOUT a reference to the
    ///      conditionally-compiled SINTRAN emulation itself (this file carries no
    ///      <c>#if SINTRAN_EMULATION</c>). A real-SINTRAN harness asserts <see cref="Count"/> is
    ///      zero; if it is not, the C# layer answered somewhere and the run does not count.
    ///
    /// Counting is process-wide and deliberately not thread-affine: the question it answers is
    /// "did the fake layer answer ANY monitor call during this run", not "how many exactly, in
    /// order". <see cref="Reset"/> lets a fixture start each run from a clean slate.
    /// </summary>
    public static class EmulatedMonPathMarker
    {
        /// <summary>The banner text. Kept as a constant so tests can grep a captured transcript
        /// for the exact string rather than a paraphrase of it.</summary>
        public const string Banner =
            "*** MON answered by C# EMULATION (SintranEmulation) - this is NOT real SINTRAN ***";

        private static int _count;
        private static int _announced;

        /// <summary>
        /// How many monitor calls the C# emulation layer has answered since process start (or
        /// since the last <see cref="Reset"/>). ZERO is the only value a real-SINTRAN run may
        /// show. Non-zero with console output present means the fake layer produced that output.
        /// </summary>
        public static int Count => System.Threading.Volatile.Read(ref _count);

        /// <summary>True once the banner has been printed for this process/run.</summary>
        public static bool Announced => System.Threading.Volatile.Read(ref _announced) != 0;

        /// <summary>
        /// Called by <see cref="SintranEmulation"/> on EVERY monitor call it answers. Prints the
        /// banner once, then just counts. Never throws - a diagnostic that can break a run is
        /// worse than no diagnostic.
        /// </summary>
        public static void NoteEmulatedMonitorCall(int monNumber)
        {
            System.Threading.Interlocked.Increment(ref _count);

            // Interlocked so two CPU threads cannot both print it.
            if (System.Threading.Interlocked.Exchange(ref _announced, 1) != 0)
                return;

            try
            {
                Console.Error.WriteLine(Banner);
                Console.Error.WriteLine(
                    $"*** first call: MON {monNumber} (0{Convert.ToString(monNumber, 8)}). " +
                    "A run that reaches here is NOT progress toward running under real SINTRAN. ***");
                Console.Error.Flush();
            }
            catch
            {
                // A closed or redirected stderr must not take the emulator down.
            }
        }

        /// <summary>Clear the count and re-arm the banner. Call from a fixture's SetUp so each
        /// run reports only its own MON traffic.</summary>
        public static void Reset()
        {
            System.Threading.Volatile.Write(ref _count, 0);
            System.Threading.Volatile.Write(ref _announced, 0);
        }
    }
}
