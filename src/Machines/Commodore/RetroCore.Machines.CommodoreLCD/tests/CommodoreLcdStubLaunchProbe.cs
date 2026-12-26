//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: after establishing the system, drive the KERNAL's own app-launch routines from a
    /// small RAM stub — L840F (find + set up the app's ROM mapping) then L8420 (map + call its entry
    /// with an event: $04 init, $08 run) — to launch an application the way the menu would, and see
    /// which index brings up the BASIC banner.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdStubLaunchProbe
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

        [Test]
        [Explicit("Diagnostic — launch an app by driving L840F/L8420 from a stub.")]
        public void Probe_StubLaunch([Values(3, 4, 5, 6, 7, 8, 9)] int appIndex)
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(6_000_000); // establish → main loop / monitor

            // Stub at the (now-idle) monitor input buffer $0470:
            //   ldx #idx; jsr $840F      ; find app + set its ROM mapping
            //   ldx #$04; jsr $8420      ; init (banner / set up)
            // loop:
            //   ldx #idx; jsr $840F
            //   ldx #$08; jsr $8420      ; run (poll)
            //   jmp loop
            byte[] stub =
            {
                0xA2, (byte)appIndex, 0x20, 0x0F, 0x84,
                0xA2, 0x04, 0x20, 0x20, 0x84,
                0xA2, (byte)appIndex, 0x20, 0x0F, 0x84,   // $047A
                0xA2, 0x08, 0x20, 0x20, 0x84,
                0x4C, 0x7A, 0x04,
            };
            for (int i = 0; i < stub.Length; i++) machine.Mmu.Ram[0x0470 + i] = stub[i];
            machine.Cpu65C02.Registers.PC = 0x0470;
            machine.Run(25_000_000);

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            sb.Append($"\nindex {appIndex}: PC=${machine.Cpu65C02.Registers.PC:X4} scrollY={machine.Lcd.ScrollY}\n");
            for (int row = 0; row < 16; row++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(machine.Mmu.Ram[(scanBase + row * 128 + col) & (machine.Mmu.Ram.Length - 1)] & 0x7F);
                    char ch = c == 0x20 ? ' ' : (c >= 0x01 && c <= 0x1A ? (char)('A' + c - 1) : (c >= 0x30 && c <= 0x3F ? (char)c : (c >= 32 && c < 127 ? (char)c : '.')));
                    line.Append(ch);
                }
                string t = line.ToString().TrimEnd();
                if (t.Length > 0) sb.Append($"r{row,2}|{t}\n");
            }
            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
