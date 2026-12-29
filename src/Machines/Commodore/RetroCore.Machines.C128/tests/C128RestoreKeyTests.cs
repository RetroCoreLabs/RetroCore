//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>The RESTORE key of the C128: it pulls the NMI line of the 8502, once for each press.</summary>
    [TestFixture]
    public class C128RestoreKeyTests
    {
        private const uint NmiVector = 0x0318;      // the KERNAL's jump for an NMI, in RAM
        private const uint Handler = 0x1300;
        private const uint Count = 0x1310;

        [Test]
        public void Restore_GivesOneNmiForEachPress()
        {
            C128Machine c128 = C128TestSupport.BuildBootMachine();
            c128.Cpu.TurboMode = true;
            Run(c128, 3_000_000);
            byte[] handler =
            {
                0xEE, 0x10, 0x13,       // INC $1310
                0x4C, 0x33, 0xFF,       // JMP $FF33, the KERNAL's way out of an interrupt
            };
            for (int i = 0; i < handler.Length; i++)
            {
                c128.Poke(Handler + (uint)i, handler[i]);
            }
            c128.Poke(Count, 0);
            c128.Poke(NmiVector, (byte)(Handler & 0xFF));
            c128.Poke(NmiVector + 1, (byte)(Handler >> 8));

            IInputMachine keys = c128;
            for (int press = 1; press <= 3; press++)
            {
                keys.KeyDown(HostKey.PageUp);
                Run(c128, 2000);
                keys.KeyDown(HostKey.PageUp);   // the host repeats a key that stays down
                Run(c128, 2000);
                keys.KeyUp(HostKey.PageUp);
                Run(c128, 2000);
                Assert.That(c128.Peek(Count), Is.EqualTo(press));
            }
        }

        private static void Run(C128Machine c128, long clocks)
        {
            long end = c128.DeviceScheduler!.CurrentTick + clocks;
            while (c128.DeviceScheduler!.CurrentTick < end)
            {
                c128.Run(100);
            }
        }
    }
}
