//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The CS4215 control mode against its data sheet (Crystal DS76F2, pages 15 to 20), alone and
    /// on the DBRI's concentration highway.
    /// </summary>
    [TestFixture]
    public sealed class Cs4215CodecTests
    {
        private const uint RegBase = 0x5001_0000u;
        private const uint IdBase = 0x5000_1000u;
        private const uint Cmd = 0xFF02_1000u;
        private const uint Q = 0xFF02_3000u;

        // Page 15: register k goes out in time slot k, most significant bit first; the byte sent
        // is the register before the frame's write. Pages 18 to 20 give the reset values.
        [Test]
        public void ControlMode_SendsTheRegisters_AndStoresSlots1To4()
        {
            Cs4215Codec codec = new Cs4215Codec();
            byte[] sdin = Frame(0x08, 0x01, 0x16, 0x00);
            byte[] sdout = new byte[256];

            Exchange(codec, sdin, sdout);
            Assert.That(Slots(sdout), Is.EqualTo(new byte[] { 0x24, 0x01, 0x09, 0x00, 0xC0, 0x00, 0x02, 0x00 }));

            Exchange(codec, sdin, sdout);
            // Status bits 7 to 5 read 0, 0, 1 whatever was written (page 18).
            Assert.That(Slots(sdout), Is.EqualTo(new byte[] { 0x28, 0x01, 0x16, 0x00, 0xC0, 0x00, 0x02, 0x00 }));
            Assert.That(sdout[64], Is.EqualTo(ISunChiDevice.Undriven), "SDOUT is at high impedance after time slot 8");
        }

        // Figure 11, note 2: with CLB set the codec sends one more frame, then holds SDOUT at high
        // impedance and ignores the bus.
        [Test]
        public void ControlMode_AfterClb_SendsOneFrame_ThenGoesQuiet()
        {
            Cs4215Codec codec = new Cs4215Codec();
            byte[] sdout = new byte[256];
            Exchange(codec, Frame(0x0C, 0x01, 0x16, 0x00), sdout);
            Assert.That(codec.Latched, Is.True);

            Exchange(codec, Frame(0x08, 0x02, 0x16, 0x00), sdout);
            Assert.That(Slots(sdout)[0], Is.EqualTo(0x2C), "the frame after CLB still goes out, with CLB");

            Exchange(codec, Frame(0x08, 0x02, 0x16, 0x00), sdout);
            Assert.That(sdout[0], Is.EqualTo(ISunChiDevice.Undriven));
            Assert.That(codec.GetControlRegister(2), Is.EqualTo(0x01), "the bus is ignored once CLB is latched");
        }

        // RESET low sets the reset values (page 22); power down and reset keep the codec silent.
        [Test]
        public void ResetAndPowerDown_KeepTheCodecSilent()
        {
            Cs4215Codec codec = new Cs4215Codec();
            byte[] sdout = new byte[256];
            Exchange(codec, Frame(0x08, 0x03, 0x16, 0x00), sdout);

            codec.SetPins(dataMode: false, resetLow: true, powerDown: false);
            Exchange(codec, Frame(0x08, 0x03, 0x16, 0x00), sdout);
            Assert.That(sdout[0], Is.EqualTo(ISunChiDevice.Undriven));
            Assert.That(codec.GetControlRegister(2), Is.EqualTo(0x01));

            codec.SetPins(dataMode: false, resetLow: false, powerDown: true);
            Exchange(codec, Frame(0x08, 0x03, 0x16, 0x00), sdout);
            Assert.That(sdout[0], Is.EqualTo(ISunChiDevice.Undriven));
        }

        // Data mode is not modelled.
        [Test]
        public void DataMode_FailsLoudly()
        {
            Cs4215Codec codec = new Cs4215Codec();
            codec.SetPins(dataMode: true, resetLow: false, powerDown: false);

            // Control register 3 at reset is 09: XEN set, so the serial data output is on, and
            // the A/D side is not modelled.
            Assert.That(codec.TryGetClock(out _, out _), Is.False, "XCLK is clear at reset: slave mode");
            Assert.Throws<NotSupportedException>(() => Exchange(codec, Frame(0, 0, 0, 0), new byte[256]));
        }

        // Pages 18, 19 and 21 to 23: what the SunOS 4.1.4 driver loads in control mode (register 2
        // 01: DFR 0; register 3 16: XTAL1, BSEL 128 bits, XCLK master, XEN off) makes the codec
        // clock the bus at 8 kHz, 128 bit times, in data mode, and take the settings from time
        // slots 5 to 8 while keeping SDOUT quiet.
        [Test]
        public void DataMode_AsTheDriverSetsItUp_ClocksTheBus_AndTakesTheSettings()
        {
            Cs4215Codec codec = new Cs4215Codec();
            byte[] sdout = new byte[256];
            Exchange(codec, Frame(0x0C, 0x01, 0x16, 0x00), sdout);
            Assert.That(codec.TryGetClock(out _, out _), Is.False, "control mode takes its clock from outside");

            codec.SetPins(dataMode: true, resetLow: false, powerDown: false);
            Assert.That(codec.TryGetClock(out int bits, out double hz), Is.True);
            Assert.That(bits, Is.EqualTo(128));
            Assert.That(hz, Is.EqualTo(8000.0));

            byte[] sdin = Frame(0, 0, 0, 0);
            byte[] settings = { 0x81, 0x42, 0x24, 0x18 };
            for (int s = 0; s < 4; s++)
            {
                for (int b = 0; b < 8; b++)
                {
                    sdin[((s + 4) * 8) + b] = (byte)((settings[s] >> (7 - b)) & 1);
                }
            }
            Exchange(codec, sdin, sdout);
            Assert.That(codec.GetSettingsRegister(5), Is.EqualTo(0x81));
            Assert.That(codec.GetSettingsRegister(8), Is.EqualTo(0x18));
            Assert.That(sdout[0], Is.EqualTo(ISunChiDevice.Undriven), "XEN off: SDOUT stays at high impedance");

            sdin[33] = ISunChiDevice.Undriven;
            Assert.Throws<NotSupportedException>(() => Exchange(codec, sdin, sdout));

            codec.SetPins(dataMode: true, resetLow: false, powerDown: true);
            Assert.That(codec.TryGetClock(out _, out _), Is.False, "powered down, the codec drives no clock");
        }

        // The SunOS 4.1.4 control-mode set-up on the LX (measured 2026-11-01): pipe 20 sends
        // 0x00688010 in time slots 1 to 4, low-order bit first, so the codec receives 0x08, 0x01,
        // 0x16, 0x00; pipe 21 takes time slots 1 and 2 back, first bit received as bit 0. The first
        // frame returns the reset status 0x24 and format 0x01 (0x8024 as pipe 21 assembles it), the
        // second the written status read back as 0x28 (0x8014): CLB clear, as the driver waits for.
        [Test]
        public void OnTheDbri_TheStatusSlot_ComesBackThroughAnFxdtInterrupt()
        {
            System.Collections.Generic.Dictionary<uint, uint> memory = new System.Collections.Generic.Dictionary<uint, uint>();
            uint[] list =
            {
                0x3000_0000u, Q,
                0x7003_C210u, 0x0000_1C10u, 0x0000_1C10u,
                0x5008_D494u, 0u,
                0x5008_C495u, 0u,
                0x8000_0014u, 0x0068_8010u,
                0x7001_8214u, 0u, 0x2040_0010u,
                0x7002_C015u, 0x1000_0010u, 0u,
                0xE000_0007u,
                0x9006_0000u,
                0x0000_0000u,
            };
            for (int i = 0; i < list.Length; i++)
            {
                memory[Cmd + ((uint)i * 4)] = list[i];
            }
            SunDbri dbri = new SunDbri(RegBase, IdBase);
            dbri.DvmaReadWord = (uint address, out uint value) => memory.TryGetValue(address, out value);
            dbri.DvmaWriteWord = (address, value) =>
            {
                memory[address] = value;
                return true;
            };
            Cs4215Codec codec = new Cs4215Codec();
            dbri.ChiDevice = codec;
            WriteWord(dbri, RegBase + 0x00, SunDbri.Reg0C | SunDbri.Reg0G);
            WriteWord(dbri, RegBase + 0x20, Cmd);

            dbri.Tick();
            dbri.Tick();
            dbri.Tick();

            Assert.That(memory.TryGetValue(Q + 4, out uint first) ? first : 0u, Is.EqualTo(Interrupt(21, SunDbri.CodeFxdt, 0x8024u)));
            Assert.That(memory.TryGetValue(Q + 8, out uint second) ? second : 0u, Is.EqualTo(Interrupt(21, SunDbri.CodeFxdt, 0x8014u)));
            Assert.That(memory.ContainsKey(Q + 12), Is.False, "no change after the second frame");
            Assert.That(dbri.UndrivenChiBitReads, Is.EqualTo(0));
        }

        // One frame of SDIN with control time slots 1 to 4 driven, most significant bit first.
        private static byte[] Frame(byte slot1, byte slot2, byte slot3, byte slot4)
        {
            byte[] bits = new byte[256];
            Array.Fill(bits, ISunChiDevice.Undriven);
            byte[] slots = { slot1, slot2, slot3, slot4 };
            for (int s = 0; s < 4; s++)
            {
                for (int b = 0; b < 8; b++)
                {
                    bits[(s * 8) + b] = (byte)((slots[s] >> (7 - b)) & 1);
                }
            }
            return bits;
        }

        private static void Exchange(Cs4215Codec codec, byte[] sdin, byte[] sdout)
        {
            Array.Fill(sdout, ISunChiDevice.Undriven);
            codec.ExchangeFrame(256, sdin, sdout);
        }

        // The eight time slots of SDOUT as bytes, most significant bit first.
        private static byte[] Slots(byte[] sdout)
        {
            byte[] slots = new byte[8];
            for (int s = 0; s < 8; s++)
            {
                int value = 0;
                for (int b = 0; b < 8; b++)
                {
                    value = (value << 1) | sdout[(s * 8) + b];
                }
                slots[s] = (byte)value;
            }
            return slots;
        }

        private static uint Interrupt(uint channel, uint code, uint field)
            => 0x8000_0000u | (channel << 24) | (code << 20) | field;

        private static void WriteWord(IMemoryDevice device, uint address, uint value)
        {
            for (int i = 0; i < 4; i++)
            {
                device.WriteByte(address + (uint)i, (byte)(value >> ((3 - i) * 8)));
            }
        }
    }
}
