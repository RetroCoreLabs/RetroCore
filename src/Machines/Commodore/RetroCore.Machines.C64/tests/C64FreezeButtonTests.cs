//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The freeze button of the Action Replay and its relatives, and the RESTORE key, which pulls the same
    /// NMI line. What is expected comes from the documents named in the classes C64FreezeButton and
    /// C64ActionReplayBoard.
    /// </summary>
    /// <remarks>
    /// The machine runs a KERNAL of a few bytes, which jumps to a program at $1000 and counts its
    /// interrupts. Bank 0 of the cartridge has vectors to a handler at $F000 that only counts in $02.
    /// </remarks>
    [TestFixture]
    public class C64FreezeButtonTests
    {
        private const int TypeActionReplay = 1;
        private const int TypeNordicPower = 9;
        private const int TypeRetroReplay = 36;

        private const byte Rom = C64CartridgeRamTests.Rom;
        private const long ClocksPerSecond = 985_248;
        private const uint Program = 0x1000;
        private const uint NmiCount = 0x03;
        private const uint HandlerCount = 0x02;

        private static readonly byte[] Loop = { 0x4C, 0x00, 0x10 };     // JMP $1000

        // JSR and INC write twice in a row; no instruction but BRK writes three times.
        private static readonly byte[] LoopThatWrites =
        {
            0x20, 0x09, 0x10,       // $1000 JSR $1009
            0xE6, 0x04,             // $1003 INC $04
            0x48, 0x68,             // $1005 PHA, PLA
            0x90, 0xF7,             // $1007 BCC $1000
            0x18, 0x60,             // $1009 CLC, RTS
        };

        [TestCase(TypeActionReplay, 0)]
        [TestCase(TypeNordicPower, 0)]
        [TestCase(TypeRetroReplay, 0)]
        [TestCase(TypeRetroReplay, 1)]
        public void Freeze_StartsTheHandlerInBank0_AndShowsNothingAt8000(int type, int subType)
        {
            C64Machine c64 = Start(type, subType, Loop);
            c64.Poke(0xDE00, 0x08);
            Assert.That(c64.CartridgeButtons, Is.EqualTo(new[] { "Freeze" }));

            Assert.That(c64.PressCartridgeButton("freeze"), Is.True);
            Run(c64, ClocksPerSecond / 20);
            Assert.That(IsFrozen(c64), Is.False, "the button is still down");
            Run(c64, ClocksPerSecond / 10);

            Assert.That(IsFrozen(c64), Is.True);
            Assert.That(c64.Peek(NmiCount), Is.EqualTo(0), "the KERNAL's handler did not run");
            Assert.That(c64.Peek(0xE000), Is.EqualTo(Rom), "bank 0");
            Assert.That(c64.Peek(0x8000), Is.EqualTo(C64OpenBus.Byte(c64)));
            Assert.That(c64.Peek(0xA000), Is.EqualTo(C64OpenBus.Byte(c64)));
        }

        [Test]
        public void Freeze_WhenTheProgramSwitchedTheCartridgeOff_SwitchesItOnAgain()
        {
            C64Machine c64 = Start(TypeActionReplay, 0, Loop);
            c64.Poke(0xDE00, 0x04);
            Freeze(c64);
            Assert.That(IsFrozen(c64), Is.True);
            Assert.That(c64.Peek(0xDF00), Is.EqualTo(Rom), "its I/O page answers again");
        }

        /// <summary>
        /// The maker: with the IRQ shut out and the NMI line already low the button has no effect until an
        /// interrupt comes, and a BRK counts as one.
        /// </summary>
        [Test]
        public void Freeze_WithTheNmiLineAlreadyLow_WaitsForTheIrqOrABrk([Values] bool irqOn, [Values] bool brk)
        {
            C64Machine c64 = Start(TypeActionReplay, 0, LoopThatWrites, irqOn);
            HoldNmiLow(c64);
            Assert.That(c64.Peek(NmiCount), Is.EqualTo(1));

            Freeze(c64);
            Assert.That(IsFrozen(c64), Is.EqualTo(irqOn));
            if (brk && !irqOn)
            {
                c64.Poke(Program + 5, 0x00);
                Run(c64, 1000);
                Assert.That(IsFrozen(c64), Is.True, "after the BRK");
            }
        }

        [Test]
        public void Freeze_Bits0And1DoNothing_ButTheBankAndTheRamDo()
        {
            C64Machine c64 = Start(TypeActionReplay, 0, Loop);
            Freeze(c64);

            c64.Poke(0xDE00, 0x0A);
            Assert.That(c64.Peek(0xE000), Is.EqualTo(Rom + 1), "bank 1");
            Assert.That(c64.Peek(0x8000), Is.EqualTo(C64OpenBus.Byte(c64)));

            c64.Poke(0xDE00, 0x20);
            c64.Poke(0xDF05, 0x5A);
            c64.Poke(0x9F05, 0x77);
            Assert.That(c64.Peek(0xDF05), Is.EqualTo(0x5A), "the RAM is in the I/O page, not at $9F05");
            Assert.That(c64.Peek(0x9F05), Is.EqualTo(C64OpenBus.Byte(c64)));
        }

        [Test]
        public void Bit6_EndsTheFreeze_WithTheMapOfTheSameByte()
        {
            C64Machine c64 = Start(TypeActionReplay, 0, Loop);
            Freeze(c64);
            c64.Poke(0xDE00, 0x20);
            c64.Poke(0xDF05, 0x5A);

            c64.Poke(0xDE00, 0x43);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom), "Ultimax mode with ROM at $8000");
            c64.Poke(0xDE00, 0x23);
            Assert.That(c64.Peek(0x9F05), Is.EqualTo(0x5A), "and with RAM");
            c64.Poke(0xDE00, 0x02);
            Assert.That(c64.Peek(0xE000), Is.EqualTo(0x78), "the KERNAL");
        }

        [Test]
        public void Button_IsDeadWhileFrozen_AndWorksAgainAfterwards()
        {
            C64Machine c64 = Start(TypeActionReplay, 0, Loop);
            Freeze(c64);
            Freeze(c64);
            c64.Poke(0xDE00, 0x43);
            c64.Poke(0xDE00, 0x03);
            Run(c64, 1000);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom), "the second press did not wait for its turn");

            Freeze(c64);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(C64OpenBus.Byte(c64)), "frozen again");
        }

        [Test]
        public void RetroReplay_NoFreeze_SwitchesTheButtonOff_ButItStillReads()
        {
            C64Machine c64 = Start(TypeRetroReplay, 0, Loop);
            c64.Poke(0xDE01, 0x04);
            Assert.That(c64.Peek(0xDE00), Is.EqualTo(0x00));

            c64.PressCartridgeButton("Freeze");
            Assert.That(c64.Peek(0xDE00), Is.EqualTo(0x04), "down");
            Assert.That(c64.Peek(0xDE01), Is.EqualTo(0x04));
            Run(c64, ClocksPerSecond / 5);
            Assert.That(c64.Peek(0xDE00), Is.EqualTo(0x00), "up");
            Assert.That(IsFrozen(c64), Is.False);
        }

        [Test]
        public void Reset_ForgetsTheButton()
        {
            C64Machine c64 = Start(TypeActionReplay, 0, Loop, irqOn: false);
            HoldNmiLow(c64);
            Freeze(c64);                        // waits
            c64.Reset();
            WriteProgram(c64, new byte[] { 0x00, 0xEA, 0x4C, 0x00, 0x10 });     // BRK: a freeze that still waits would come now
            Run(c64, ClocksPerSecond / 5);
            Assert.That(IsFrozen(c64), Is.False);
            Assert.That(c64.Peek(NmiCount), Is.Not.EqualTo(0), "the KERNAL's handler ran");
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom), "the map after RESET");
        }

        [Test]
        public void ACartridgeWithoutAButton_AndAnEmptySlot_HaveNone()
        {
            C64Machine c64 = Start(0, 0, Loop);
            Assert.That(c64.CartridgeButtons, Is.Empty);
            Assert.That(c64.PressCartridgeButton("Freeze"), Is.False);
            c64.EjectCartridge();
            Assert.That(c64.CartridgeButtons, Is.Empty);
            Assert.That(c64.PressCartridgeButton("Freeze"), Is.False);
        }

        [Test]
        public void Restore_GivesOneNmiForEachPress()
        {
            C64Machine c64 = Start(0, 0, Loop);
            IInputMachine keys = c64;
            for (int press = 1; press <= 3; press++)
            {
                keys.KeyDown(HostKey.PageUp);
                Run(c64, 1000);
                keys.KeyDown(HostKey.PageUp);   // the host repeats a key that stays down
                Run(c64, 1000);
                keys.KeyUp(HostKey.PageUp);
                Run(c64, 1000);
                Assert.That(c64.Peek(NmiCount), Is.EqualTo(press));
            }

            HoldNmiLow(c64);
            keys.KeyDown(HostKey.PageUp);
            Run(c64, 1000);
            Assert.That(c64.Peek(NmiCount), Is.EqualTo(4), "CIA 2 holds the line low: no new edge");
        }

        private static void Freeze(C64Machine c64)
        {
            Assert.That(c64.PressCartridgeButton("Freeze"), Is.True);
            Run(c64, ClocksPerSecond / 5);
        }

        private static bool IsFrozen(C64Machine c64)
        {
            return c64.Peek(0xFFFB) == 0xF0 && c64.Peek(HandlerCount) != 0;
        }

        // Timer A of CIA 2 runs out once, and nothing reads the register that lets go of the line.
        private static void HoldNmiLow(C64Machine c64)
        {
            c64.Poke(0xDD0D, 0x81);
            c64.Poke(0xDD04, 0x10);
            c64.Poke(0xDD05, 0x00);
            c64.Poke(0xDD0E, 0x19);
            Run(c64, 1000);
        }

        private static void Run(C64Machine c64, long clocks)
        {
            long end = c64.DeviceScheduler!.CurrentTick + clocks;
            while (c64.DeviceScheduler!.CurrentTick < end)
            {
                c64.Run(20);
            }
        }

        private static C64Machine Start(int type, int subType, byte[] program, bool irqOn = true)
        {
            byte[] kernal = new byte[0x2000];
            byte[] start = { 0x78, 0xA2, 0xFF, 0x9A, 0x18, irqOn ? (byte)0x58 : (byte)0xEA, 0x4C, 0x00, 0x10 };
            Array.Copy(start, kernal, start.Length);        // SEI, LDX #$FF, TXS, CLC, CLI or NOP, JMP $1000
            byte[] nmi = { 0xE6, (byte)NmiCount, 0x40 };
            Array.Copy(nmi, 0, kernal, 0x100, nmi.Length);  // INC, RTI
            SetVectors(kernal, nmi: 0xE100, reset: 0xE000);

            C64Machine c64 = new C64Machine(new byte[0x2000], kernal, new byte[0x1000]);
            c64.Cpu.TurboMode = true;
            byte[] image = C64CartridgeRamTests.BuildCrt(type, subType, banks: 4, bankSize: 0x2000);
            byte[] rom = new byte[0x2000];
            Array.Copy(image, 0x50, rom, 0, rom.Length);
            byte[] handler = { 0xE6, (byte)HandlerCount, 0x4C, 0x00, 0xF0 };
            Array.Copy(handler, 0, rom, 0x1000, handler.Length);
            SetVectors(rom, nmi: 0xF000, reset: 0xF000);
            Array.Copy(rom, 0, image, 0x50, rom.Length);

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, image);
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
            }
            finally
            {
                File.Delete(path);
            }
            WriteProgram(c64, program);
            Run(c64, 1000);
            return c64;
        }

        private static void WriteProgram(C64Machine c64, byte[] program)
        {
            for (int i = 0; i < program.Length; i++)
            {
                c64.Poke(Program + (uint)i, program[i]);
            }
            c64.Poke(HandlerCount, 0);
            c64.Poke(NmiCount, 0);
        }

        // NMI, RESET, and the IRQ to the same place as the NMI.
        private static void SetVectors(byte[] rom, int nmi, int reset)
        {
            int[] vectors = { nmi, reset, nmi };
            for (int i = 0; i < vectors.Length; i++)
            {
                rom[0x1FFA + (i * 2)] = (byte)vectors[i];
                rom[0x1FFB + (i * 2)] = (byte)(vectors[i] >> 8);
            }
        }
    }
}
