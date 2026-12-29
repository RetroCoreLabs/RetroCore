//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SPARCstation 5 with the TurboGX+ card (Sun 501-2253) in its first SBus card slot.
    /// </summary>
    [TestFixture]
    public class Sun4mSs5CardTests
    {
        private const uint Slot = 0x3000_0000;
        private const string CardProm = "sunw,501-2253.bin";

        [Test]
        public void Card_AnswersInTheFirstCardSlot()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);

            SunCgSix gx = (SunCgSix)machine.Display;
            Assert.That(gx.StartAddress, Is.EqualTo(Slot + 0x20_0000u), "RAMDAC");
            Assert.That(gx.Vram.StartAddress, Is.EqualTo(Slot + 0x80_0000u), "frame buffer");
            Assert.That(Bus(machine).ReadPhysical32(Slot + 0x30_0000u, 0) >> 24, Is.EqualTo(0x61u), "FHC FBID");
        }

        // The addresses are those of a real SPARCstation 4's device tree: SUNW,tcx in slot 2.
        [Test]
        public void TheSs4sTcx_AnswersInSlot2()
        {
            Sun4mSS4Machine machine = new Sun4mSS4Machine(new byte[0x1000]);
            const uint Tcx = 0x5000_0000;

            Bus(machine).WritePhysical32(Tcx + 0x80_0000u, 0, 0x1122_3344u);

            Assert.That(Bus(machine).ReadPhysical32(Tcx + 0x80_0000u, 0), Is.EqualTo(0x1122_3344u), "picture memory");
            Assert.That(((SunTcx)machine.Display).VideoMemory.ReadByte(Tcx + 0x80_0001u), Is.EqualTo((byte)0x22), "the screen shows that memory");
        }

        [Test]
        public void TheBoardsSound_AnswersInSlot3()
        {
            Sun4mSs5Machine machine = new Sun4mSs5Machine(new byte[0x1000]);
            const uint Sound = 0x6C00_0000;

            Assert.That(Bus(machine).ReadPhysical(Sound, 0), Is.EqualTo(0x80), "the codec calibrates after power-on");
            Bus(machine).WritePhysical32(Sound + 0x30, 0, 0x1234_5678u);
            Assert.That(Bus(machine).ReadPhysical32(Sound + 0x30, 0), Is.EqualTo(0x1234_5678u), "playback address");
        }

        [Test]
        public void CardProm_FromTheMediaFolder_AnswersAtCardOffset0()
        {
            using Sun4mMediaFolder media = MadeUpMedia(SunSbusFramebuffer.TurboGxPlusPromSize);
            Sun4mSs5Machine machine = new Sun4mSs5Machine();

            Assert.That(machine.MissingScreenRom, Does.Contain(CardProm), "nothing is loaded yet");
            Assert.That(machine.TryLoadRomFromDirectory(media.Path), Is.True);
            Assert.That(machine.MissingScreenRom, Is.Null);

            Assert.That(Bus(machine).ReadPhysical32(Slot, 0), Is.EqualTo(0xFD03_CB96u));
        }

        [Test]
        public void CardProm_LoadedTwice_IsFittedOnce()
        {
            using Sun4mMediaFolder media = MadeUpMedia(SunSbusFramebuffer.TurboGxPlusPromSize);
            Sun4mSs5Machine machine = new Sun4mSs5Machine();

            machine.TryLoadRomFromDirectory(media.Path);

            Assert.DoesNotThrow(() => machine.TryLoadRomFromDirectory(media.Path));
        }

        [Test]
        public void CardProm_OfTheWrongSize_IsRefused()
        {
            using Sun4mMediaFolder media = MadeUpMedia(SunSbusFramebuffer.TurboGxPlusPromSize / 2);
            Sun4mSs5Machine machine = new Sun4mSs5Machine();

            Assert.Throws<InvalidDataException>(() => machine.TryLoadRomFromDirectory(media.Path));
        }

        [Test]
        public void NoCardProm_TheMachineStillLoadsItsBootProm()
        {
            using Sun4mMediaFolder media = new Sun4mMediaFolder();
            media.Write("ss5.bin", new byte[0x40000]);
            Sun4mSs5Machine machine = new Sun4mSs5Machine();

            Assert.That(machine.TryLoadRomFromDirectory(media.Path), Is.True);
            Assert.That(machine.IsRomLoaded, Is.True);
        }

        /// <summary>
        /// From power-on the PROM finds the card, runs its FCode and puts its console on it: banner,
        /// network boot, Stop-A, ok. "ttya output" typed on the Sun keyboard then sends the next ok
        /// to ttya, which proves that the prompt was there and took what was typed.
        /// </summary>
        [Test]
        [Explicit("Runs the real PROM for about a billion instructions, several minutes; run by name.")]
        public void SunProm_DrawsOnTheCard_AndTakesTypedTextAtOk()
        {
            const long ToNetworkBoot = 900_000_000;
            const int Key = 1 << 19;
            const int Settle = 60_000_000;
            using Sun4mMediaFolder media = new Sun4mMediaFolder("ss5.bin");
            media.Copy("Sun4c", CardProm);
            Sun4mSs5Machine machine = new Sun4mSs5Machine();
            Assert.That(machine.TryLoadRomFromDirectory(media.Path), Is.True);
            machine.Reset();
            StringBuilder ttya = new StringBuilder();
            ((IConsoleHost)machine).PrimaryConsole.OnByteOutput += b => ttya.Append((char)b);

            Run(machine, ToNetworkBoot);
            Assert.That(ttya.ToString(), Does.Contain("at 1,0  cgsix"));
            machine.KeyDown(HostKey.F11);
            Run(machine, Key);
            machine.KeyDown(HostKey.A);
            Run(machine, Key);
            machine.KeyUp(HostKey.A);
            Run(machine, Key);
            machine.KeyUp(HostKey.F11);
            Run(machine, Settle);
            FrameProof.AssertShowsSomething(machine.Display, "sun4m-ss5-turbogxplus-ok", 0.01, screenshot: "ss5-turbogxplus-ok");

            int before = ttya.Length;
            const string Typed = "ttya output\r";
            for (int i = 0; i < Typed.Length; i++)
            {
                machine.TextInput(Typed[i]);
                Run(machine, Key);
            }
            Run(machine, Settle);
            string after = ttya.ToString(before, ttya.Length - before);
            TestContext.Out.WriteLine("ttya after the typed line: " + after);
            Assert.That(after, Does.Contain("ok"));
        }

        private static void Run(Sun4mSs5Machine machine, long instructions)
        {
            long done = 0;
            while (done < instructions)
            {
                done += machine.Run(1_000_000);
                Assert.That(machine.Sparc.State.HaltedFlag, Is.EqualTo(0), "the CPU halted");
            }
        }

        private static RetroCore.SystemBus.SystemBus Bus(Sun4mMicroSparc2Machine machine) => (RetroCore.SystemBus.SystemBus)machine.Bus;

        private static Sun4mMediaFolder MadeUpMedia(int cardPromSize)
        {
            Sun4mMediaFolder media = new Sun4mMediaFolder();
            media.Write("ss5.bin", new byte[0x40000]);
            byte[] prom = new byte[cardPromSize];
            // The first four bytes of the real card PROM: FCode start, format, checksum.
            prom[0] = 0xFD;
            prom[1] = 0x03;
            prom[2] = 0xCB;
            prom[3] = 0x96;
            media.Write(CardProm, prom);
            return media;
        }
    }
}
