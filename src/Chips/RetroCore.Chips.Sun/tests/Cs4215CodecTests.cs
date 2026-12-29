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

        // The DBRI makes 8000 frames in a second.
        private const double FrameMicroseconds = 125.0;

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

        // Page 19: control register 3 is 09 at reset, so XEN is set, and a 1 there switches the serial data
        // output off.
        [Test]
        public void DataMode_WithTheResetValues_KeepsSdoutQuiet()
        {
            Cs4215Codec codec = new Cs4215Codec();
            codec.SetPins(dataMode: true, resetLow: false, powerDown: false);
            byte[] sdout = new byte[256];

            Exchange(codec, Frame(0, 0, 0, 0), sdout);

            Assert.That(codec.TryGetClock(out _, out _), Is.False, "XCLK is clear at reset: slave mode");
            Assert.That(sdout, Has.All.EqualTo(ISunChiDevice.Undriven));
        }

        // Pages 18, 19 and 21 to 23: what the SunOS 4.1.4 driver loads in control mode (register 2
        // 01: DFR 0; register 3 16: XTAL1, BSEL 128 bits, XCLK master, XEN 0) makes the codec
        // clock the bus at 8 kHz, 128 bit times, in data mode, and take the settings from time
        // slots 5 to 8 once the calibration of 194 frames is over (page 11), and send on SDOUT.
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
            for (int i = 0; i < Cs4215Codec.CalibrationFrames; i++) Exchange(codec, sdin, sdout);
            Exchange(codec, sdin, sdout);
            Assert.That(codec.GetSettingsRegister(5), Is.EqualTo(0x81));
            Assert.That(codec.GetSettingsRegister(8), Is.EqualTo(0x18));
            Assert.That(sdout[0], Is.Not.EqualTo(ISunChiDevice.Undriven), "XEN 0: the codec drives SDOUT");

            // A settings slot nobody drives in full keeps the value it had.
            sdin[33] = ISunChiDevice.Undriven;
            sdin[40] ^= 1;
            Exchange(codec, sdin, sdout);
            Assert.That(codec.GetSettingsRegister(5), Is.EqualTo(0x81));
            Assert.That(codec.GetSettingsRegister(6), Is.EqualTo(0xC2), "a slot that is driven is taken in");
            Assert.That(codec.UndrivenSlots, Is.EqualTo(1));

            codec.SetPins(dataMode: true, resetLow: false, powerDown: true);
            Assert.That(codec.TryGetClock(out _, out _), Is.False, "powered down, the codec drives no clock");
        }

        // 2026-12-29: an LX stopped in the start of SunOS 4.1.4, on a frame that fell where the DBRI had
        // no output time slot. The codec must take no register and no CLB from such a frame, and must
        // work as usual when the time slots come.
        [Test]
        public void ControlMode_AFrameNobodyDrives_ChangesNothing_AndTheNextOneIsTaken()
        {
            Cs4215Codec codec = new Cs4215Codec();
            byte[] silent = new byte[256];
            Array.Fill(silent, ISunChiDevice.Undriven);
            byte[] sdout = new byte[256];
            byte[] before = { codec.GetControlRegister(1), codec.GetControlRegister(2), codec.GetControlRegister(3), codec.GetControlRegister(4) };

            Exchange(codec, silent, sdout);

            byte[] after = { codec.GetControlRegister(1), codec.GetControlRegister(2), codec.GetControlRegister(3), codec.GetControlRegister(4) };
            Assert.That(after, Is.EqualTo(before));
            Assert.That(codec.Latched, Is.False);
            Assert.That(codec.UndrivenSlots, Is.EqualTo(4));
            Assert.That(Slots(sdout)[0], Is.EqualTo(before[0]), "the codec still sends its status");

            Exchange(codec, Frame(0x08, 0x01, 0x16, 0x00), sdout);
            Assert.That(codec.GetControlRegister(3), Is.EqualTo(0x16));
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

        // The SunOS 4.1.4 driver finding the codec at the start of an LX (measured 2026-12-29), with the
        // frame tick at every place between its commands. It lets the frames run (CHI) 6.2 us before it
        // turns the transmitter on (CDM with XEN); a frame in between finds CHIDX undriven (page 37 of the
        // DBRI data sheet). 13 of the 250 places have one, and there the test proves the codec's rule for a
        // time slot nobody drives, the register keeps its value: the driver then sees the same as at the
        // other places, CLB clear, its four registers taken, and CLB set when it asks for it.
        [Test]
        public void TheSunOsDriver_FindsTheCodec_WhereverTheFrameTickFalls()
        {
            DriverStep[] steps =
            {
                new DriverStep(0.0, (byte)0xFF), new DriverStep(5.9, 0x3000_0000, Q), new DriverStep(442.1, 0x7003_C210, 0x1C10, 0x1C10),
                new DriverStep(445.6, 0x5008_D491, 0), new DriverStep(448.7, 0x5008_C492, 0), new DriverStep(452.2, 0x5008_C493, 0),
                new DriverStep(455.8, 0x5008_D494, 0), new DriverStep(459.5, 0x5008_C495, 0), new DriverStep(463.0, 0x5008_C496, 0),
                new DriverStep(466.3, 0x5008_C499, 0), new DriverStep(469.7, 0x5008_D49A, 0), new DriverStep(481.5, 0x8000_0011, 0x1F18_F2F0),
                new DriverStep(492.3, 0x8000_0014, 0x0068_8010), new DriverStep(510.6, (byte)0xF3), new DriverStep(571.7, 0x7001_8214, 0, 0x2040_0010),
                new DriverStep(577.8, 0x7002_C015, 0x1000_0010, 0), new DriverStep(582.7, 0x7002_D416, 0x1004_0010, 0),
                new DriverStep(587.7, 0x7002_D819, 0x080C_0010, 0), new DriverStep(591.2, 0xE000_0005), new DriverStep(594.5, 0x9006_C800),
                new DriverStep(600.7, 0xE000_0007),
            };
            int undriven = 0;
            for (double phase = 0; phase < FrameMicroseconds; phase += 0.5)
            {
                DriverRig rig = new DriverRig();
                double tick = phase;
                for (int i = 0; i < steps.Length; i++)
                {
                    for (; tick < steps[i].Microseconds; tick += FrameMicroseconds)
                    {
                        rig.Dbri.Tick();
                    }
                    rig.Do(steps[i]);
                }
                undriven += rig.Codec.UndrivenSlots != 0 ? 1 : 0;
                rig.Dbri.Tick();
                rig.Dbri.Tick();

                Assert.That(rig.LastFixedData(21), Is.EqualTo(0x8014u), $"tick at {phase} us: the driver sees CLB clear");
                Assert.That(rig.Codec.Latched, Is.False, $"tick at {phase} us");

                // CLB set; the driver goes on when the codec has sent it back.
                rig.Do(new DriverStep(0, 0x8000_0014, 0x0068_8030));
                rig.Dbri.Tick();
                rig.Dbri.Tick();
                Assert.That(rig.LastFixedData(21), Is.EqualTo(0x8034u), $"tick at {phase} us: the driver sees CLB set");
                Assert.That(new[] { rig.Codec.GetControlRegister(1), rig.Codec.GetControlRegister(2), rig.Codec.GetControlRegister(3), rig.Codec.GetControlRegister(4) },
                    Is.EqualTo(new byte[] { 0x2C, 0x01, 0x16, 0x00 }), $"tick at {phase} us");
            }
            Assert.That(undriven, Is.EqualTo(13), "of 250 places, those between CHI at 594.5 and CDM at 600.7 us");
        }

        // The driver's change to data mode, 35 us after the frame that sent CLB back, and later when
        // another interrupt holds it up. Its CDM and CHI commands stop the frames until D/C goes high.
        [Test]
        public void TheSunOsDriver_ChangesToDataMode_WhereverTheFrameTickFalls()
        {
            DriverStep[] steps =
            {
                new DriverStep(35.4, 0xE000_0005), new DriverStep(38.8, 0x9001_C800), new DriverStep(61.7, 0x7003_C210, 0x1C10, 0x1C10),
                new DriverStep(71.2, 0x7001_8211, 0, 0x2008_0010), new DriverStep(74.4, 0xE000_0007), new DriverStep(75.1, (byte)0xFB),
            };
            for (double late = 0; late < FrameMicroseconds; late += 0.5)
            {
                DriverRig rig = new DriverRig();
                rig.Do(new DriverStep(0, (byte)0xF3));
                rig.Do(new DriverStep(0, 0x7003_C210, 0x1C10, 0x1C10));
                rig.Do(new DriverStep(0, 0x5008_D491, 0));
                rig.Do(new DriverStep(0, 0x5008_D494, 0));
                rig.Do(new DriverStep(0, 0x8000_0011, 0x1F18_F2F0));
                rig.Do(new DriverStep(0, 0x8000_0014, 0x0068_8030));
                rig.Do(new DriverStep(0, 0x7001_8214, 0, 0x2040_0010));
                rig.Do(new DriverStep(0, 0xE000_0007));
                rig.Do(new DriverStep(0, 0x9006_C800));
                rig.Dbri.Tick();
                double tick = 0;
                for (int i = 0; i < steps.Length; i++)
                {
                    for (; tick < steps[i].Microseconds + late; tick += FrameMicroseconds)
                    {
                        rig.Dbri.Tick();
                    }
                    rig.Do(steps[i]);
                }
                rig.Dbri.Tick();
                // The settings are taken when the calibration is over (page 11).
                for (int i = 0; i < Cs4215Codec.CalibrationFrames; i++) rig.Dbri.Tick();

                Assert.That(rig.Codec.TryGetClock(out int bits, out double hz), Is.True, $"{late} us late");
                Assert.That((bits, hz), Is.EqualTo((128, 8000.0)), $"{late} us late");
                Assert.That(new[] { rig.Codec.GetSettingsRegister(5), rig.Codec.GetSettingsRegister(6), rig.Codec.GetSettingsRegister(7), rig.Codec.GetSettingsRegister(8) },
                    Is.EqualTo(new byte[] { 0x0F, 0x4F, 0x18, 0xF8 }), $"{late} us late");
            }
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

        // What the driver does at a time: a DBRI command with its operands, or a value for REG2 (the PIO pins).
        private readonly struct DriverStep
        {
            public readonly double Microseconds;
            public readonly uint[] Command;
            public readonly uint Pio;

            public DriverStep(double microseconds, byte pio)
            {
                Microseconds = microseconds;
                Command = Array.Empty<uint>();
                Pio = pio;
            }

            public DriverStep(double microseconds, uint command, params uint[] operands)
            {
                Microseconds = microseconds;
                Command = new uint[operands.Length + 1];
                Command[0] = command;
                operands.CopyTo(Command, 1);
                Pio = 0;
            }
        }

        // The DBRI and the codec as they are wired on the LX, with a memory of their own.
        private sealed class DriverRig
        {
            private readonly System.Collections.Generic.Dictionary<uint, uint> _memory = new System.Collections.Generic.Dictionary<uint, uint>();
            private readonly System.Collections.Generic.Dictionary<uint, uint> _fixedData = new System.Collections.Generic.Dictionary<uint, uint>();

            public readonly SunDbri Dbri = new SunDbri(RegBase, IdBase);
            public readonly Cs4215Codec Codec = new Cs4215Codec();

            public DriverRig()
            {
                Dbri.DvmaReadWord = (uint address, out uint value) => _memory.TryGetValue(address, out value);
                Dbri.DvmaWriteWord = (address, value) =>
                {
                    _fixedData[(value >> 24) & 0x3F] = value & 0xFFFFF;
                    return true;
                };
                Dbri.ChiDevice = Codec;
                Dbri.OnPioWrite += _ => Codec.SetPins((Dbri.PioPins & 8) != 0, (Dbri.PioPins & 2) == 0, (Dbri.PioPins & 4) != 0);
                WriteWord(Dbri, RegBase, SunDbri.Reg0C | SunDbri.Reg0G | SunDbri.Reg0F);
                Do(new DriverStep(0, 0x3000_0000, Q));
            }

            public uint LastFixedData(uint pipe) => _fixedData.TryGetValue(pipe, out uint value) ? value : 0;

            public void Do(DriverStep step)
            {
                if (step.Command.Length == 0)
                {
                    WriteWord(Dbri, RegBase + 0x08, step.Pio);
                    return;
                }
                for (int i = 0; i < step.Command.Length; i++)
                {
                    _memory[Cmd + ((uint)i * 4)] = step.Command[i];
                }
                _memory[Cmd + ((uint)step.Command.Length * 4)] = 0;
                WriteWord(Dbri, RegBase + 0x20, Cmd);
            }
        }
    }
}
