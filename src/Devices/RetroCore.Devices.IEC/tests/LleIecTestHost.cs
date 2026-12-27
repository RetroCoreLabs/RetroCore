//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// A computer with no KERNAL for tests of a real-ROM drive: it plays the computer's side of
    /// the slow Commodore serial bus on the three lines (ATN, CLK, DATA) with timings a real
    /// drive ROM accepts, and offers the things a test asks a drive: send a DOS command, read
    /// the status text, save a file, load a file, write and read a block.
    /// </summary>
    /// <remarks>
    /// <para>Each call of <see cref="IECBus.Clock()"/> is one microsecond for the drive (its CPU
    /// runs one cycle per call), so every wait below is in microseconds. The timings are the
    /// ones of the serial bus as the C64 KERNAL drives it, with room to spare: each half of a
    /// bit is held 70 microseconds; "ready to send" is answered at once (a talker that waits
    /// more than 200 microseconds there signals the last byte, EOI); a drive is given up to
    /// <see cref="BusyTimeout"/> to become ready, because it may be reading or writing the disk.</para>
    /// <para>The existing <see cref="IecSerialController"/> is not used: it holds each bit for two
    /// clock calls, which is right for the drives emulated at file level and far too short for
    /// a real ROM that samples the lines in a loop.</para>
    /// </remarks>
    internal sealed class LleIecTestHost
    {
        /// <summary>Microseconds each half of a bit is held.</summary>
        private const int BitHalf = 70;

        /// <summary>Microseconds a talker may wait before a listener takes it as EOI.</summary>
        private const int EoiThreshold = 250;

        /// <summary>
        /// Longest wait, in microseconds, for a drive that is busy with the disk: 400 seconds.
        /// The longest job is a format of 35 tracks, measured at 66 to 72 seconds of drive time
        /// with the 1541-II ROM; a 1571 formats two sides.
        /// </summary>
        public const long BusyTimeout = 400_000_000;

        private readonly IECBus _bus;
        private readonly IecController _lines;
        private readonly int _device;

        /// <summary>Seats a controller on the bus.</summary>
        /// <param name="bus">The bus the drive under test is on.</param>
        /// <param name="device">The drive's device number.</param>
        public LleIecTestHost(IECBus bus, int device)
        {
            _bus = bus;
            _device = device;
            _lines = new IecController();
            bus.AddDevice(_lines);
        }

        /// <summary>Microseconds of drive time that have passed through this host.</summary>
        public long Microseconds { get; private set; }

        /// <summary>Lets the given number of microseconds pass.</summary>
        /// <param name="microseconds">How long.</param>
        public void Run(long microseconds)
        {
            for (long i = 0; i < microseconds; i++)
            {
                _bus.Clock();
            }
            Microseconds += microseconds;
        }

        // ── What a test asks the drive ──

        /// <summary>Sends a DOS command to the command channel (15).</summary>
        /// <param name="command">The command text, for example <c>N0:NAME,ID</c>.</param>
        public void Command(string command)
        {
            Command(Encoding.ASCII.GetBytes(command));
        }

        /// <summary>Sends DOS command bytes to the command channel (15); for M-W and M-E, which carry binary.</summary>
        /// <param name="command">The command bytes.</param>
        public void Command(byte[] command)
        {
            Listen(0x6F);
            SendBlock(command, 0, command.Length);
            Unlisten();
        }

        /// <summary>
        /// Reads the drive's status text from the command channel, waiting for the drive to
        /// finish what it is doing first. Example: <c>00, OK,00,00</c>.
        /// </summary>
        /// <returns>The status text without the carriage return at its end.</returns>
        public string Status()
        {
            byte[] bytes = TalkAll(0x6F);
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] != 0x0D)
                {
                    text.Append((char)bytes[i]);
                }
            }
            return text.ToString();
        }

        /// <summary>Opens a channel with a name (a file name, or <c>#</c> for a block buffer).</summary>
        /// <param name="channel">The channel (secondary address) 0-14.</param>
        /// <param name="name">The name.</param>
        public void Open(int channel, string name)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(name);
            Listen((byte)(0xF0 | channel));
            SendBlock(bytes, 0, bytes.Length);
            Unlisten();
        }

        /// <summary>Closes a channel.</summary>
        /// <param name="channel">The channel 0-14.</param>
        public void Close(int channel)
        {
            Listen((byte)(0xE0 | channel));
            Unlisten();
        }

        /// <summary>Sends bytes to an open channel; the last one is marked as the last (EOI).</summary>
        /// <param name="channel">The channel 0-14.</param>
        /// <param name="data">The bytes.</param>
        public void Write(int channel, byte[] data)
        {
            Listen((byte)(0x60 | channel));
            SendBlock(data, 0, data.Length);
            Unlisten();
        }

        /// <summary>Reads an open channel until the drive marks the last byte.</summary>
        /// <param name="channel">The channel 0-14.</param>
        /// <returns>The bytes read.</returns>
        public byte[] Read(int channel)
        {
            return TalkAll((byte)(0x60 | channel));
        }

        /// <summary>Saves a program file the way the KERNAL's SAVE does: open channel 1, send, close.</summary>
        /// <param name="name">The file name.</param>
        /// <param name="fileBytes">The file's bytes on disk (load address first).</param>
        public void Save(string name, byte[] fileBytes)
        {
            Open(1, name);
            Write(1, fileBytes);
            Close(1);
        }

        /// <summary>Loads a program file the way the KERNAL's LOAD does: open channel 0, read, close.</summary>
        /// <param name="name">The file name.</param>
        /// <returns>The file's bytes on disk (load address first).</returns>
        public byte[] Load(string name)
        {
            Open(0, name);
            byte[] data = Read(0);
            Close(0);
            return data;
        }

        // ── The serial bus, computer's side ──

        // LISTEN to the device and send a secondary address, then let go of ATN: the bytes that
        // follow are data for the device.
        private void Listen(byte secondary)
        {
            AttentionOn();
            SendByte((byte)(0x20 | _device), false);
            SendByte(secondary, false);
            _lines.SetAtn(false);
            Run(BitHalf);
        }

        private void Unlisten()
        {
            AttentionOn();
            SendByte(0x3F, false);
            AttentionOff();
        }

        private void SendBlock(byte[] data, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                SendByte(data[offset + i], i == count - 1);
            }
        }

        // TALK the device on a secondary address, take every byte up to the one marked last,
        // then UNTALK.
        private byte[] TalkAll(byte secondary)
        {
            AttentionOn();
            SendByte((byte)(0x40 | _device), false);
            SendByte(secondary, false);

            // Turn the bus round: the computer becomes the listener (holds DATA), lets go of
            // ATN and CLK, and the drive answers by pulling CLK as the new talker.
            _lines.SetDataOut(true);
            _lines.SetAtn(false);
            _lines.SetClockOut(false);
            WaitClock(true, BusyTimeout, "the drive did not take over as talker");

            List<byte> bytes = new List<byte>();
            bool last = false;
            while (!last)
            {
                bytes.Add(ReceiveByte(out last));
                Assert.That(bytes.Count, Is.LessThan(200_000), "the drive never marked a last byte");
            }

            AttentionOn();
            SendByte(0x5F, false);
            AttentionOff();
            return bytes.ToArray();
        }

        // ATN low with CLK held and DATA let go; every device answers by pulling DATA.
        private void AttentionOn()
        {
            _lines.SetDataOut(false);
            _lines.SetClockOut(true);
            _lines.SetAtn(true);
            WaitData(true, 2_000_000, "no device answered ATN");
            Run(BitHalf);
        }

        private void AttentionOff()
        {
            _lines.SetAtn(false);
            _lines.SetClockOut(false);
            _lines.SetDataOut(false);
            Run(200);
        }

        // One byte from the computer as talker, least significant bit first.
        private void SendByte(byte value, bool last)
        {
            // Ready to send: let go of CLK; the listener answers by letting go of DATA.
            _lines.SetClockOut(false);
            WaitData(false, BusyTimeout, "the listener did not become ready for a byte");
            if (last)
            {
                // EOI: do not start the byte; the listener pulls DATA for a moment to say it saw that.
                WaitData(true, 2_000_000, "the listener did not answer EOI");
                WaitData(false, 2_000_000, "the listener did not end its EOI answer");
            }
            Run(40);
            _lines.SetClockOut(true);
            Run(BitHalf);

            for (int bit = 0; bit < 8; bit++)
            {
                bool one = (value & (1 << bit)) != 0;
                _lines.SetDataOut(!one);       // a 1 bit = DATA let go
                Run(BitHalf);
                _lines.SetClockOut(false);     // bit valid while CLK is let go
                Run(BitHalf);
                _lines.SetClockOut(true);
                _lines.SetDataOut(false);
            }

            // The listener pulls DATA to say it took the byte.
            WaitData(true, 2_000_000, "the listener did not acknowledge the byte");
            Run(100);
        }

        // One byte from the drive as talker.
        private byte ReceiveByte(out bool last)
        {
            last = false;
            // Talker ready to send: it lets go of CLK.
            WaitClock(false, BusyTimeout, "the talker did not become ready to send");
            _lines.SetDataOut(false);          // ready for data

            // A talker that does not pull CLK again in time is signalling the last byte.
            long waited = 0;
            while (!_lines.ClockIn && waited < EoiThreshold)
            {
                Run(1);
                waited++;
            }
            if (!_lines.ClockIn)
            {
                last = true;
                _lines.SetDataOut(true);       // EOI seen
                Run(BitHalf);
                _lines.SetDataOut(false);
                WaitClock(true, 2_000_000, "the talker did not start the last byte");
            }

            int value = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                WaitClock(false, 2_000_000, "the talker did not present a bit");
                if (!_lines.DataIn)
                {
                    value |= 1 << bit;
                }
                WaitClock(true, 2_000_000, "the talker did not end a bit");
            }
            _lines.SetDataOut(true);           // byte taken
            Run(BitHalf);
            return (byte)value;
        }

        private void WaitData(bool asserted, long timeout, string what)
        {
            long waited = 0;
            while (_lines.DataIn != asserted)
            {
                if (waited >= timeout)
                {
                    Assert.Fail("IEC bus: " + what + " (DATA stayed " + (asserted ? "released" : "pulled") + " for " + timeout + " microseconds).");
                }
                Run(1);
                waited++;
            }
        }

        private void WaitClock(bool asserted, long timeout, string what)
        {
            long waited = 0;
            while (_lines.ClockIn != asserted)
            {
                if (waited >= timeout)
                {
                    Assert.Fail("IEC bus: " + what + " (CLK stayed " + (asserted ? "released" : "pulled") + " for " + timeout + " microseconds).");
                }
                Run(1);
                waited++;
            }
        }
    }
}
