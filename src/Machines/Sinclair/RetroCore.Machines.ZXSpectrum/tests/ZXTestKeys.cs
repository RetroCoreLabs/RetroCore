//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Key presses on the emulated keyboard for tests that type into the ROM, timed by the ROM's own frame counter.
    /// </summary>
    internal static class ZXTestKeys
    {
        // Press a key (optionally with SYMBOL SHIFT), then release. Timed by FRAMES
        // ($5C78) not instructions — instructions-per-frame swings wildly between
        // the idle HALT loop and busy code, so an instruction-based hold either
        // misses the press or runs past the auto-repeat delay. ~3 frames latches a
        // single press; ~14 frames released lets the ROM process + debounce.
        public static void Key(ZXSpectrumMachine m, HostKey key, bool sym)
        {
            if (sym) m.Keyboard.KeyDown(HostKey.RightCtrl);   // SYMBOL SHIFT cell
            m.Keyboard.KeyDown(key);
            RunFrames(m, 3);
            m.Keyboard.KeyUp(key);
            if (sym) m.Keyboard.KeyUp(HostKey.RightCtrl);
            RunFrames(m, 14);
        }

        // Press a key with CAPS SHIFT (left Shift on the PC), then release, with the same timing.
        public static void CapsKey(ZXSpectrumMachine m, HostKey key)
        {
            m.Keyboard.KeyDown(HostKey.LeftShift);   // CAPS SHIFT cell
            m.Keyboard.KeyDown(key);
            RunFrames(m, 3);
            m.Keyboard.KeyUp(key);
            m.Keyboard.KeyUp(HostKey.LeftShift);
            RunFrames(m, 14);
        }

        // Run until the ROM's FRAMES counter ($5C78, 3-byte LE) advances by n.
        public static void RunFrames(ZXSpectrumMachine m, int n)
        {
            long target = ReadFrames(m) + n;
            int guard = 0;
            while (ReadFrames(m) < target && guard++ < 200) m.Run(2_000);
        }

        private static long ReadFrames(ZXSpectrumMachine m)
            => m.Bus.ReadMemory(0x5C78)
             | ((long)m.Bus.ReadMemory(0x5C79) << 8)
             | ((long)m.Bus.ReadMemory(0x5C7A) << 16);
    }
}
