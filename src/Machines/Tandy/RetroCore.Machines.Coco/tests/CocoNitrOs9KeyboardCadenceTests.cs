//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Machines.Coco.Keyboard;

using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Reproduces NitrOS-9 / OS-9 keyboard-read reliability against the real
    /// <see cref="CocoKeyboardMatrix"/> by driving it with the EXACT scan cadence
    /// the CoCo 3 console driver uses, instead of the one-read-per-scan shortcut the
    /// older matrix tests use.
    /// </summary>
    /// <remarks>
    /// <para><b>Reference cadence</b></para>
    /// Transcribed from NitrOS-9 <c>level2/coco3/modules/vtio.asm</c> (routines
    /// <c>ReadKys</c> + <c>EvalMatrix</c>), which the 60 Hz IRQ runs once per tick:
    ///  - de-strobe every column (write <c>$FF</c> to PIA0 Port B), read Port A and
    ///    mask the low four bits — a low bit there is a joystick button, not a key.
    ///  - strobe every column at once (write <c>$00</c>), read Port A masked to the
    ///    seven key rows — the "is ANY key down?" pre-check.
    ///  - when a key is down, walk the eight columns one at a time and decode the
    ///    pressed cell.
    /// That is roughly ten Port-A reads — and therefore ten
    /// <see cref="MatrixKeyboardBase.NotifyScanned"/> calls — per single logical scan.
    ///
    /// <para><b>The drop being guarded</b></para>
    /// A fast tap whose <see cref="MatrixKeyboardBase.KeyUp"/> arrives before the
    /// guest has scanned the cell (both delivered inside one host frame) defers its
    /// release. If the matrix releases the cell on the first column-strobe AFTER the
    /// pre-check observed it, the per-column walk in the SAME scan finds the cell
    /// already gone — the pre-check counted a key, the walk decodes nothing, and the
    /// keystroke vanishes. The cell must stay held across a COMPLETE scan.
    /// </remarks>
    [TestFixture]
    [Category("Coco")]
    [Category("Keyboard")]
    public sealed class CocoNitrOs9KeyboardCadenceTests
    {
        // Sentinels returned by ScanOnce for the two no-key outcomes.
        private const int NoKey = -1;       // pre-check found nothing down.
        private const int ButtonAbort = -2; // a joystick button forced the abort path.

        /// <summary>
        /// Runs one faithful NitrOS-9 keyboard scan and returns the decoded matrix
        /// cell as <c>row * 8 + column</c>, or <see cref="NoKey"/> /
        /// <see cref="ButtonAbort"/> for the two no-key outcomes.
        /// </summary>
        /// <param name="kb">The matrix under test.</param>
        /// <returns>The decoded matrix code, or a no-key sentinel.</returns>
        private static int ScanOnce(CocoKeyboardMatrix kb)
        {
            // 1) De-strobe all columns, check the joystick buttons (PA0-PA3).
            kb.SetKeyboardColumn(0xFF);
            byte destrobed = kb.ReadKeyboardRow();
            if (((byte)~destrobed & 0x0F) != 0)
            {
                return ButtonAbort;
            }

            // 2) Strobe every column at once — "is any key down?" (rows are PA0-PA6).
            kb.SetKeyboardColumn(0x00);
            byte anyKey = kb.ReadKeyboardRow();
            if (((byte)~anyKey & 0x7F) == 0)
            {
                return NoKey;
            }

            // 3) Walk the columns one at a time and decode the pressed cell.
            int found = NoKey;
            for (int col = 0; col < 8; col++)
            {
                kb.SetKeyboardColumn((byte)~(1 << col));
                byte rows = (byte)(~kb.ReadKeyboardRow() & 0x7F);
                if (rows != 0)
                {
                    for (int row = 0; row < 7; row++)
                    {
                        if ((rows & (1 << row)) != 0)
                        {
                            found = row * 8 + col;
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// Plays a sequence of single-frame taps through the matrix the way the host
        /// run-loop does — every key's <see cref="MatrixKeyboardBase.KeyDown"/> and
        /// <see cref="MatrixKeyboardBase.KeyUp"/> applied together at a frame boundary,
        /// then whole scans run — and returns the matrix codes NitrOS-9's LKeyCd
        /// debounce would have entered into the keyboard buffer (one per new keypress).
        /// </summary>
        /// <param name="kb">The matrix under test.</param>
        /// <param name="taps">The host keys to tap, in order.</param>
        /// <returns>The decoded matrix codes delivered to the guest, in order.</returns>
        private static List<int> PlayTaps(CocoKeyboardMatrix kb, params HostKey[] taps)
        {
            List<int> delivered = new List<int>();
            int lastCode = NoKey;   // NitrOS-9 G.LKeyCd — $FF/none at rest.

            for (int t = 0; t < taps.Length; t++)
            {
                // Same-frame tap: both events drained before any scan runs (a fast
                // typist on a sub-real-time guest — the non-deterministic case).
                kb.KeyDown(taps[t]);
                kb.KeyUp(taps[t]);

                // Run scans until the cell has fully released and the guest has seen a
                // clean key-up (LKeyCd back to none), so the next identical key counts
                // as new. Bounded so a stuck key fails the test instead of hanging.
                for (int frame = 0; frame < 64; frame++)
                {
                    int code = ScanOnce(kb);
                    if (code >= 0)
                    {
                        // A NEW key (LKeyCd transition) is what gets buffered.
                        if (code != lastCode)
                        {
                            delivered.Add(code);
                        }

                        lastCode = code;
                    }
                    else if (code == NoKey)
                    {
                        lastCode = NoKey;   // key-up resets LKeyCd.

                        // Stop once the tap has been released AND consumed.
                        if (kb.NumKeysDown() == 0)
                        {
                            break;
                        }
                    }
                    // ButtonAbort leaves LKeyCd unchanged (matches ReadKys KL0059).
                }
            }

            return delivered;
        }

        /// <summary>Matrix code (<c>row * 8 + column</c>) for a host key's cell.</summary>
        /// <param name="kb">The matrix.</param>
        /// <param name="key">The host key.</param>
        /// <returns>The expected matrix code.</returns>
        private static int CodeOf(CocoKeyboardMatrix kb, HostKey key)
        {
            MatrixKey cell = kb.GetKey(key)!;
            return cell.Row * 8 + cell.Column;
        }

        /// <summary>
        /// A single same-frame tap must reach the guest under the full NitrOS-9 scan
        /// cadence — the crisp regression anchor for the mid-scan-release drop.
        /// </summary>
        [Test]
        public void SingleFrameTap_IsDeliveredOnce()
        {
            CocoKeyboardMatrix kb = new CocoKeyboardMatrix();

            List<int> delivered = PlayTaps(kb, HostKey.D);

            Assert.That(delivered, Has.Count.EqualTo(1),
                "a single same-frame tap must be decoded exactly once by the NitrOS-9 scan");
            Assert.That(delivered[0], Is.EqualTo(CodeOf(kb, HostKey.D)),
                "the decoded cell must be 'D'");
        }

        /// <summary>
        /// Every character of a multi-key line must arrive in order with no drops —
        /// the handoff's "drive a line through the shell" anchor. Includes a doubled
        /// letter ("ll" in gshell) so the same-cell key-up gap is exercised too.
        /// </summary>
        [Test]
        public void TypingGshell_DeliversEveryKeyInOrder()
        {
            CocoKeyboardMatrix kb = new CocoKeyboardMatrix();

            HostKey[] line =
            {
                HostKey.G, HostKey.S, HostKey.H, HostKey.E, HostKey.L, HostKey.L,
            };

            List<int> delivered = PlayTaps(kb, line);

            int[] expected = new int[line.Length];
            for (int i = 0; i < line.Length; i++)
            {
                expected[i] = CodeOf(kb, line[i]);
            }

            Assert.That(delivered, Is.EqualTo(expected),
                "every keystroke of 'gshell' must be decoded once, in order, with no drops");
        }
    }
}
