//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Verifies the host-key → IBM PC/XT scan-code mapping for the gray navigation
    /// cluster (Home/End/PgUp/PgDn/Ins/Del + arrows). These share the numeric-keypad
    /// scan codes on the XT; the BIOS selects navigation vs digit by NumLock.
    /// </summary>
    [TestFixture]
    public class KeyboardMappingTests
    {
        // (host key, expected XT keypad make code).
        private static readonly object[] NavigationKeys =
        {
            new object[] { HostKey.Home, (byte)0x47 },
            new object[] { HostKey.Up, (byte)0x48 },
            new object[] { HostKey.PageUp, (byte)0x49 },
            new object[] { HostKey.Left, (byte)0x4B },
            new object[] { HostKey.Right, (byte)0x4D },
            new object[] { HostKey.End, (byte)0x4F },
            new object[] { HostKey.Down, (byte)0x50 },
            new object[] { HostKey.PageDown, (byte)0x51 },
            new object[] { HostKey.Insert, (byte)0x52 },
            new object[] { HostKey.Delete, (byte)0x53 },
        };

        [TestCaseSource(nameof(NavigationKeys))]
        public void Navigation_key_maps_to_xt_keypad_scan_code(HostKey key, byte expected)
        {
            // Fresh machine: its ctor Reset() leaves no code latched, so the first
            // KeyDown is clocked straight out and OnScanCodeDelivered fires once.
            PcXtMachine machine = new PcXtMachine();
            byte delivered = 0;
            bool fired = false;
            machine.OnScanCodeDelivered += sc => { if (!fired) { delivered = sc; fired = true; } };

            ((IInputMachine)machine).KeyDown(key);

            Assert.That(fired, Is.True, $"KeyDown({key}) delivered no scan code — the key is unmapped.");
            Assert.That(delivered, Is.EqualTo(expected), $"{key} should map to XT keypad make code 0x{expected:X2}.");
        }
    }
}
