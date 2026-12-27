//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Testing;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// A computer on the serial bus for the real-ROM 1581 tests: no machine, only the bus, a
    /// controller that pulls ATN, CLOCK and DATA, and the drive. It speaks the standard
    /// (slow) Commodore serial protocol line by line, one microsecond of bus time per step.
    /// </summary>
    /// <remarks>
    /// Time: one <see cref="IECBus.Clock()"/> is one host tick, which the drive board takes
    /// as two cycles of its 2 MHz CPU, so one tick here is one microsecond for the drive.
    /// The timings used (in microseconds) are the ones of the serial bus description in the
    /// 1541 user's manual: the talker holds each bit about 60 on and 60 off, EOI is the
    /// talker not starting the byte within 200, the listener answers the last bit within
    /// 1000. Waits for the drive have long limits because the drive may be reading or
    /// writing the disk; a limit that runs out fails the test with the lines and the drive's
    /// program counter in the text.
    /// </remarks>
    internal sealed class Lle1581TestHost
    {
        // ── Fields ──

        private readonly IECBus _bus;
        private readonly IecController _controller;
        private readonly Lle1581Drive _drive;
        private readonly int _device;

        // ── Constants ──

        /// <summary>The folder the ROM is looked for in, for the "not installed" text.</summary>
        private const string RomFileName = "1581-rom.318045-02.bin";

        // Size of a 1581 ROM image: 32 KB (the drive maps it at $8000-$FFFF).
        private const int RomSize = 0x8000;

        private const long PowerOnMicroseconds = 1_500_000;
        private const int BitHalfMicroseconds = 60;
        private const int EoiDecisionMicroseconds = 250;

        // Longest wait for a drive that is busy with a job before it takes the next byte, in
        // microseconds of bus time, unless a test sets BusyWaitSeconds. 30 s covers a seek
        // over the whole disk with the motor start many times; a wait that runs out fails
        // the test, and a long limit makes a hung drive cost that much emulated time.
        private const int DefaultBusyWaitSeconds = 30;
        private const long ShortWaitMicroseconds = 2_000_000;

        // ── Constructors ──

        /// <summary>Puts a 1581 with the real ROM on a new bus and runs it to its idle loop.</summary>
        /// <param name="device">Device number 8-11.</param>
        public Lle1581TestHost(int device = 8)
        {
            _device = device;
            _bus = new IECBus();
            _controller = new IecController();
            _bus.AddDevice(_controller);
            _drive = new Lle1581Drive(RequireRom(), device);
            _bus.AddDevice(_drive);
            _drive.Reset();
        }

        // ── Properties ──

        /// <summary>
        /// The NUnit category of every test that powers the real-ROM 1581 on (each costs
        /// seconds to minutes). A plain run of the project leaves them out
        /// (<c>everyday.runsettings</c>, Ronny's decision of 2026-12-26); they are run on
        /// purpose with <c>--filter "TestCategory=Slow1581"</c>.
        /// </summary>
        public const string SlowCategory = "Slow1581";

        /// <summary>
        /// How long the host waits for a drive that is busy with a job, in seconds of bus
        /// time. A test of a long job (the full format) sets it higher.
        /// </summary>
        public int BusyWaitSeconds { get; set; } = DefaultBusyWaitSeconds;

        /// <summary>The drive under test.</summary>
        public Lle1581Drive Drive => _drive;

        /// <summary>The bus.</summary>
        public IECBus Bus => _bus;

        /// <summary>The controller that pulls the lines (for tests that work a line by hand).</summary>
        public IecController Controller => _controller;

        /// <summary>Microseconds of bus time run so far.</summary>
        public long Microseconds { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// The 1581 ROM from the installed drive ROM folder, <c>Drives/1581/ROMs</c> under a
        /// data folder (<see cref="TestRoms.InstalledFolder"/> lists the data folders tried).
        /// Fails the test, never skips it, when the file is not there.
        /// </summary>
        /// <remarks>
        /// The bytes are handed to the drive's constructor. The drive's own lookup
        /// (<see cref="Lle1581Drive.ResolveDefaultRom"/>) is not used: inside a test process it
        /// reads only the platform's data folder, which need not be the user's.
        /// </remarks>
        /// <returns>The 32 KB ROM.</returns>
        public static byte[] RequireRom()
        {
            return TestRoms.DriveRomBytes(Lle1581Drive.DriveDisplayName, Lle1581Drive.DriveFolderName,
                Lle1581Drive.RomFileNames, Lle1581Drive.RomImageSize);
        }

        /// <summary>Runs the bus for a number of microseconds.</summary>
        /// <param name="microseconds">Microseconds of bus time.</param>
        public void Run(long microseconds)
        {
            for (long i = 0; i < microseconds; i++)
            {
                _bus.Clock();
            }
            Microseconds += microseconds;
        }

        /// <summary>
        /// Runs until the drive's ROM has nothing more to do: after power-on (self test, and
        /// with a disk in, the first look at it) or after a job. The sign is the green
        /// activity light staying out, which the ROM's idle loop does when no job is waiting
        /// and its track cache is written.
        /// </summary>
        /// <param name="maxMilliseconds">The longest time to run.</param>
        public void WaitForIdle(int maxMilliseconds = 30000)
        {
            // The ROM's self test takes about 1.3 s of drive time before it touches the
            // mechanism (measured: motor on 1296 ms after reset); the light is not a sign
            // of anything before that.
            if (Microseconds < PowerOnMicroseconds)
            {
                Run(PowerOnMicroseconds - Microseconds);
            }
            int lightOut = 0;
            for (int ms = 0; ms < maxMilliseconds; ms++)
            {
                Run(1000);
                lightOut = _drive.ActivityLed ? 0 : lightOut + 1;
                if (lightOut >= 50 || !_drive.MotorOn)
                {
                    return;
                }
            }
            Assert.Fail("The drive's activity light did not go out within " + maxMilliseconds + " ms. " + Describe());
        }

        /// <summary>Runs until the ROM has turned the motor off (about 10 s after its last job).</summary>
        /// <param name="maxMilliseconds">The longest time to run.</param>
        public void RunUntilMotorOff(int maxMilliseconds = 30000)
        {
            for (int ms = 0; ms < maxMilliseconds; ms++)
            {
                Run(1000);
                if (Microseconds >= PowerOnMicroseconds && !_drive.MotorOn)
                {
                    return;
                }
            }
            Assert.Fail("The drive did not turn its motor off within " + maxMilliseconds + " ms. " + Describe());
        }

        /// <summary>Reads the drive's status channel (15) as text, without the closing carriage return.</summary>
        /// <returns>For example <c>00, OK,00,00</c>.</returns>
        public string ReadStatus()
        {
            byte[] bytes = ReadChannel(15);
            StringBuilder text = new StringBuilder(bytes.Length);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] != 0x0D)
                {
                    text.Append((char)bytes[i]);
                }
            }
            return text.ToString();
        }

        /// <summary>Sends a command string to the command channel (15).</summary>
        /// <param name="command">The command, one char per byte.</param>
        public void SendCommand(string command)
        {
            SendCommand(ToBytes(command));
        }

        /// <summary>Sends command bytes to the command channel (15).</summary>
        /// <param name="command">The bytes.</param>
        public void SendCommand(byte[] command)
        {
            WriteChannel(15, command);
        }

        /// <summary>Opens a channel with a name: LISTEN, OPEN, the name, UNLISTEN.</summary>
        /// <param name="channel">Secondary address 0-15.</param>
        /// <param name="name">The file name or command text.</param>
        public void Open(int channel, string name)
        {
            BeginAtn();
            SendAtnByte((byte)(0x20 | _device));
            SendAtnByte((byte)(0xF0 | channel));
            EndAtnAsTalker();
            byte[] bytes = ToBytes(name);
            for (int i = 0; i < bytes.Length; i++)
            {
                SendByte(bytes[i], i == bytes.Length - 1);
            }
            Unlisten();
        }

        /// <summary>Closes a channel: LISTEN, CLOSE, UNLISTEN.</summary>
        /// <param name="channel">Secondary address 0-15.</param>
        public void Close(int channel)
        {
            BeginAtn();
            SendAtnByte((byte)(0x20 | _device));
            SendAtnByte((byte)(0xE0 | channel));
            Unlisten();
        }

        /// <summary>Sends data to an open channel: LISTEN, the channel, the bytes (EOI with the last), UNLISTEN.</summary>
        /// <param name="channel">Secondary address 0-15.</param>
        /// <param name="data">The bytes; at least one.</param>
        public void WriteChannel(int channel, byte[] data)
        {
            BeginAtn();
            SendAtnByte((byte)(0x20 | _device));
            SendAtnByte((byte)(0x60 | channel));
            EndAtnAsTalker();
            for (int i = 0; i < data.Length; i++)
            {
                SendByte(data[i], i == data.Length - 1);
            }
            Unlisten();
        }

        /// <summary>
        /// Reads an open channel to its end: TALK, the channel, bytes until the drive signals
        /// EOI, UNTALK.
        /// </summary>
        /// <param name="channel">Secondary address 0-15.</param>
        /// <param name="maxBytes">Stop after this many bytes even without EOI.</param>
        /// <returns>The bytes read (none when the drive sends nothing, e.g. file not found).</returns>
        public byte[] ReadChannel(int channel, int maxBytes = int.MaxValue)
        {
            BeginAtn();
            SendAtnByte((byte)(0x40 | _device));
            SendAtnByte((byte)(0x60 | channel));

            return ReadAsListener(maxBytes);
        }

        // After TALK and the channel under ATN: turns the bus round, takes bytes until EOI
        // (or maxBytes), then UNTALK.
        private byte[] ReadAsListener(int maxBytes)
        {
            // Turn the bus round: the computer becomes the listener (holds DATA), lets go
            // of CLOCK and ATN, and the drive takes CLOCK as the talker.
            _controller.SetDataOut(true);
            _controller.SetClockOut(false);
            _controller.SetAtn(false);
            List<byte> bytes = new List<byte>();
            if (WaitClock(true, ShortWaitMicroseconds))
            {
                while (bytes.Count < maxBytes)
                {
                    if (!ReceiveByte(out byte value, out bool eoi))
                    {
                        break;
                    }
                    bytes.Add(value);
                    if (eoi)
                    {
                        break;
                    }
                }
            }
            Untalk();
            return bytes.ToArray();
        }

        /// <summary>
        /// Tells whether a device takes the TALK command for a device number and a channel:
        /// both command bytes under ATN are acknowledged ("device present"). When one does,
        /// the channel is read to its end and the bytes are thrown away, so the bus is left
        /// idle either way.
        /// </summary>
        /// <param name="device">The device number to call.</param>
        /// <param name="channel">Secondary address 0-15.</param>
        /// <returns>False for "device not present".</returns>
        public bool AnswersTalk(int device, int channel)
        {
            BeginAtn();
            bool answered = TrySendByte((byte)(0x40 | device), false) && TrySendByte((byte)(0x60 | channel), false);
            if (!answered)
            {
                _controller.SetLines(atn: false, clk: false, data: false);
                Run(1000);
                return false;
            }
            ReadAsListener(int.MaxValue);
            return true;
        }

        /// <summary>Loads a file the way the KERNAL does: open channel 0 with the name, read it all, close.</summary>
        /// <param name="name">File name (or <c>$</c> for the directory).</param>
        /// <returns>The file bytes, load address first.</returns>
        public byte[] Load(string name)
        {
            Open(0, name);
            byte[] data = ReadChannel(0);
            Close(0);
            return data;
        }

        /// <summary>Saves a file the way the KERNAL does: open channel 1 with the name, send it all, close.</summary>
        /// <param name="name">File name.</param>
        /// <param name="data">The file bytes, load address first.</param>
        public void Save(string name, byte[] data)
        {
            Open(1, name);
            WriteChannel(1, data);
            Close(1);
        }

        /// <summary>The lines and the drive's program counter, for a failure text.</summary>
        /// <returns>One line of text.</returns>
        public string Describe()
        {
            return "Bus: ATN=" + Level(IECLine.Atn) + " CLOCK=" + Level(IECLine.Clk) + " DATA=" + Level(IECLine.Data)
                + ", drive PC=$" + _drive.ProgramCounter.ToString("X4")
                + ", motor " + (_drive.MotorOn ? "on" : "off")
                + ", at " + Microseconds + " microseconds.";
        }

        /// <summary>One byte per char (the tests use characters below 128 only).</summary>
        /// <param name="text">The text.</param>
        /// <returns>The bytes.</returns>
        public static byte[] ToBytes(string text)
        {
            byte[] bytes = new byte[text.Length];
            for (int i = 0; i < text.Length; i++)
            {
                bytes[i] = (byte)text[i];
            }
            return bytes;
        }

        // ── Private methods ──

        private string Level(IECLine line)
        {
            return _bus.IsAsserted(line) ? "low" : "high";
        }

        // Pulls ATN and CLOCK, lets go of DATA, and waits for a device to answer by pulling DATA.
        private void BeginAtn()
        {
            _controller.SetLines(atn: true, clk: true, data: false);
            if (!WaitData(true, ShortWaitMicroseconds))
            {
                Assert.Fail("No device answered ATN by pulling DATA low. " + Describe());
            }
            // The computer waits about a millisecond before the first command byte.
            Run(1000);
        }

        // A command byte with ATN low. The drive may take long to be ready for it when it is
        // still busy with a job (it sees ATN only when it gets back to its idle loop).
        private void SendAtnByte(byte value)
        {
            SendByte(value, false);
        }

        // After the last command byte of a LISTEN: let go of ATN, stay the talker (CLOCK low).
        private void EndAtnAsTalker()
        {
            _controller.SetClockOut(true);
            _controller.SetAtn(false);
            Run(100);
        }

        // UNLISTEN under ATN, then let go of all lines.
        private void Unlisten()
        {
            _controller.SetLines(atn: true, clk: true, data: false);
            Run(1000);
            SendByte(0x3F, false);
            _controller.SetLines(atn: false, clk: false, data: false);
            Run(200);
        }

        // UNTALK under ATN, then let go of all lines.
        private void Untalk()
        {
            _controller.SetLines(atn: true, clk: true, data: false);
            if (!WaitData(true, ShortWaitMicroseconds))
            {
                Assert.Fail("The drive did not answer the ATN of UNTALK. " + Describe());
            }
            Run(1000);
            SendByte(0x5F, false);
            _controller.SetLines(atn: false, clk: false, data: false);
            Run(200);
        }

        // Sends one byte as the talker and fails the test when no listener takes it.
        private void SendByte(byte value, bool eoi)
        {
            if (!TrySendByte(value, eoi))
            {
                Assert.Fail("The listener did not acknowledge byte $" + value.ToString("X2") + ". " + Describe());
            }
        }

        // Sends one byte as the talker. On entry the computer holds CLOCK low. False when
        // no listener pulled DATA after the last bit (what the KERNAL calls "device not
        // present").
        private bool TrySendByte(byte value, bool eoi)
        {
            // Ready to send: let go of CLOCK; the listener lets go of DATA when it is ready.
            _controller.SetClockOut(false);
            if (!WaitData(false, BusyWaitSeconds * 1_000_000L))
            {
                Assert.Fail("The listener never let go of DATA (not ready for data). " + Describe());
            }

            if (eoi)
            {
                // EOI: do not start the byte; the listener pulls DATA for a moment to say it saw it.
                if (!WaitData(true, ShortWaitMicroseconds))
                {
                    Assert.Fail("The listener did not answer EOI by pulling DATA. " + Describe());
                }
                if (!WaitData(false, ShortWaitMicroseconds))
                {
                    Assert.Fail("The listener did not let go of DATA after EOI. " + Describe());
                }
            }

            Run(40);
            _controller.SetClockOut(true);
            for (int bit = 0; bit < 8; bit++)
            {
                // A 0 bit is DATA pulled low; the bit counts when CLOCK is let go.
                _controller.SetDataOut((value & (1 << bit)) == 0);
                Run(BitHalfMicroseconds);
                _controller.SetClockOut(false);
                Run(BitHalfMicroseconds);
                _controller.SetClockOut(true);
                _controller.SetDataOut(false);
            }

            // The listener must answer within 1000 microseconds (serial bus description).
            if (!WaitData(true, 1000))
            {
                return false;
            }
            Run(100);
            return true;
        }

        // Receives one byte as the listener. On entry the computer holds DATA low.
        private bool ReceiveByte(out byte value, out bool eoi)
        {
            value = 0;
            eoi = false;

            // The talker lets go of CLOCK when it has a byte.
            if (!WaitClock(false, BusyWaitSeconds * 1_000_000L))
            {
                return false;
            }
            // Ready for data.
            _controller.SetDataOut(false);

            // The talker starts the byte by pulling CLOCK within 200 microseconds; if it
            // does not, that is EOI and the listener answers with a pulse on DATA.
            if (!WaitClock(true, EoiDecisionMicroseconds))
            {
                eoi = true;
                _controller.SetDataOut(true);
                Run(80);
                _controller.SetDataOut(false);
                if (!WaitClock(true, ShortWaitMicroseconds))
                {
                    return false;
                }
            }

            for (int bit = 0; bit < 8; bit++)
            {
                if (!WaitClock(false, ShortWaitMicroseconds))
                {
                    Assert.Fail("The talker stopped in the middle of a byte. " + Describe());
                }
                if (!_controller.DataIn)
                {
                    value |= (byte)(1 << bit);
                }
                if (!WaitClock(true, ShortWaitMicroseconds))
                {
                    Assert.Fail("The talker stopped in the middle of a byte. " + Describe());
                }
            }

            // Acknowledge.
            _controller.SetDataOut(true);
            Run(60);
            return true;
        }

        // Runs until DATA is at the wanted level; false when the limit runs out.
        private bool WaitData(bool low, long limitMicroseconds)
        {
            for (long i = 0; i < limitMicroseconds; i++)
            {
                if (_controller.DataIn == low)
                {
                    return true;
                }
                _bus.Clock();
                Microseconds++;
            }
            return _controller.DataIn == low;
        }

        // Runs until CLOCK is at the wanted level; false when the limit runs out.
        private bool WaitClock(bool low, long limitMicroseconds)
        {
            for (long i = 0; i < limitMicroseconds; i++)
            {
                if (_controller.ClockIn == low)
                {
                    return true;
                }
                _bus.Clock();
                Microseconds++;
            }
            return _controller.ClockIn == low;
        }
    }
}
