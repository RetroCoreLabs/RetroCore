//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Shared test plumbing for the WD17XX floppy controller tests.
    ///
    /// The storage refactor (commit cc0e1141e) moved every chip off
    /// <c>InsertFloppyFile(byte[])</c> and onto the <c>WireStorageCallbacks</c>
    /// contract: a chip pulls/pushes bytes through block delegates supplied by
    /// the machine's <c>MachineStorageManager</c>. To keep the chip-level unit
    /// tests free of a full storage manager we stand up a tiny in-memory backend
    /// (one fixed unit on controller <c>"floppy0"</c>) that is byte-for-byte the
    /// same code path a real machine drives, then call the production-path
    /// <see cref="WD17XXFDC.InsertMountedFloppy"/>.
    /// </summary>
    internal static class FloppyTestHarness
    {
        /// <summary>Controller id every harness disk is mounted on.</summary>
        internal const string ControllerId = "floppy0";

        /// <summary>
        /// Wire an in-memory image into <paramref name="fdc"/> and insert it
        /// through the real auto-identify + mount path. The supplied
        /// <paramref name="data"/> array IS the backing store — writes the guest
        /// performs land in it, so a test can read them back to prove a write.
        /// </summary>
        /// <param name="fdc">Controller under test.</param>
        /// <param name="data">In-memory disk image bytes (also the write target).</param>
        /// <param name="fileName">Synthetic path stored in <see cref="DeviceInfo.FilePath"/>; only the extension matters for format auto-detection.</param>
        /// <param name="writeProtected">Forwarded to <see cref="WD17XXFDC.InsertMountedFloppy"/> and reported as <see cref="DeviceInfo.IsReadOnly"/>.</param>
        internal static void WireInMemory(WD17XXFDC fdc, byte[] data, string fileName, bool writeProtected)
        {
            // Block-read callback: copy out of the backing array, zero-padding any
            // read that runs past the end (mirrors a short final block on real media).
            BlockReadDelegate read = (cid, unit, pos, count) =>
            {
                byte[] buf = new byte[count];
                int avail = (int)Math.Min(count, Math.Max(0, data.Length - pos));
                if (avail > 0) Array.Copy(data, (int)pos, buf, 0, avail);
                return buf;
            };

            // Block-write callback: store back into the backing array, clamped to
            // its bounds so an over-long write cannot corrupt managed memory.
            BlockWriteDelegate write = (cid, unit, pos, bytes) =>
            {
                int n = Math.Min(bytes.Length, Math.Max(0, data.Length - (int)pos));
                if (n > 0) Array.Copy(bytes, 0, data, (int)pos, n);
            };

            IsMountedDelegate isMounted = (cid, unit) => unit == 0;
            DeviceInfoDelegate deviceInfo = (cid, unit) => unit == 0
                ? new DeviceInfo { FilePath = fileName, Size = data.Length, IsReadOnly = writeProtected }
                : null;

            fdc.WireStorageCallbacks(ControllerId, read, write, isMounted, deviceInfo);
            Assert.That(fdc.InsertMountedFloppy(writeProtected), Is.True,
                "InsertMountedFloppy should succeed with a recognised in-memory floppy image.");
        }

        /// <summary>
        /// A standard zero-filled 400 KB TIKI-100 image (40 tracks × 2 sides ×
        /// 10 sectors × 512 bytes) used when a test only needs a mountable,
        /// recognised disk and does not care about the sector contents.
        /// </summary>
        internal static byte[] StandardTiki400k() => new byte[40 * 2 * 10 * 512];

        /// <summary>
        /// Captures the FDC's /INTRQ and /DRQ line transitions in firing order so
        /// a test can assert the interrupt-driven contract (rising/falling edges),
        /// not just the polled status register. Each recorded entry is the
        /// <c>(line, newLevel)</c> pair the chip pushed through
        /// <see cref="WD17XXFDC.OnIrqtRequest"/>.
        /// </summary>
        internal sealed class IrqRecorder
        {
            // Full ordered history of every (line, level) edge the chip raised.
            private readonly List<(InterruptType Line, bool Level)> _events = new();

            /// <summary>Subscribe the recorder to a controller's line-change event.</summary>
            internal IrqRecorder(WD17XXFDC fdc)
            {
                fdc.OnIrqtRequest += OnLine;
            }

            // Event sink — appends every transition. Kept allocation-light: a
            // value-tuple struct, no boxing.
            private void OnLine(InterruptType it, bool value) => _events.Add((it, value));

            /// <summary>Total number of edges recorded so far across both lines.</summary>
            internal int Count => _events.Count;

            /// <summary>
            /// The most recent latched level of <paramref name="line"/>, i.e. the
            /// current state of that hardware pin, or <see langword="null"/> if the
            /// line has never transitioned. Scans newest-to-oldest (no LINQ).
            /// </summary>
            internal bool? LastLevel(InterruptType line)
            {
                for (int i = _events.Count - 1; i >= 0; i--)
                {
                    if (_events[i].Line == line) return _events[i].Level;
                }
                return null;
            }

            /// <summary>True if a falling edge for <paramref name="line"/> was ever recorded.</summary>
            internal bool SawRelease(InterruptType line)
            {
                for (int i = 0; i < _events.Count; i++)
                {
                    if (_events[i].Line == line && !_events[i].Level) return true;
                }
                return false;
            }

            /// <summary>True if a rising edge for <paramref name="line"/> was ever recorded.</summary>
            internal bool SawAssert(InterruptType line)
            {
                for (int i = 0; i < _events.Count; i++)
                {
                    if (_events[i].Line == line && _events[i].Level) return true;
                }
                return false;
            }
        }
    }
}
