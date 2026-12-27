//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.IEC;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The computer's side of the plain (slow) IEC serial protocol with the timing of a real
    /// computer, for tests against a drive that runs its real ROM.
    /// </summary>
    /// <remarks>
    /// <see cref="IecSerialController"/> holds each half of a clock pulse for 2 bus ticks
    /// (2 microseconds). That is enough for a drive model that reacts to every line change,
    /// but a real drive ROM polls the lines in a loop and misses a pulse that short. The
    /// times here are those of the protocol as Commodore describes it (Commodore 1541 User's
    /// Guide timing table as given in the "IEC disected" notes by J. Derogee, 2008: bit
    /// setup and hold 20 microseconds minimum, typical 70 for a C64 listener; EOI is a wait
    /// of more than 200 microseconds). One bus tick is one microsecond.
    /// </remarks>
    internal sealed class SlowIecHost
    {
        // ── Fields ──

        private readonly IECBus _bus;
        private readonly IecController _lines;

        // ── Constants ──

        // Each half of a bit: 70 microseconds, the "typical" figure, well above the minimum.
        private const int BitHalfTicks = 70;

        // After ATN goes low a real computer waits about a millisecond before the first byte.
        private const int AfterAtnTicks = 1000;

        // The talker signals EOI by not starting the byte within 200 microseconds; a
        // listener that has seen nothing for this long answers the EOI.
        private const int EoiAfterTicks = 300;

        // The EOI answer: DATA low for at least 60 microseconds.
        private const int EoiAnswerTicks = 80;

        // Between bytes.
        private const int BetweenBytesTicks = 100;

        // A drive that has not moved a line after this many ticks (4 seconds) is taken as stuck.
        private const int StuckTicks = 4_000_000;

        private const byte ListenBase = 0x20;
        private const byte TalkBase = 0x40;
        private const byte SecondaryBase = 0x60;
        private const byte Unlisten = 0x3F;
        private const byte Untalk = 0x5F;

        // ── Constructors ──

        public SlowIecHost(IECBus bus, IecController lines)
        {
            _bus = bus;
            _lines = lines;
        }

        // ── Public methods ──

        /// <summary>Sends bytes to a channel of a device: LISTEN, channel, the bytes (EOI on the last), UNLISTEN.</summary>
        public void Send(int device, int channel, byte[] data)
        {
            AtnOn();
            SendByte((byte)(ListenBase | device), false);
            SendByte((byte)(SecondaryBase | channel), false);
            AtnOff();
            for (int i = 0; i < data.Length; i++)
            {
                SendByte(data[i], i == data.Length - 1);
                Pump(BetweenBytesTicks);
            }
            AtnOn();
            SendByte(Unlisten, false);
            AtnOff();
            _lines.SetClockOut(false);
            _lines.SetDataOut(false);
            Pump(BetweenBytesTicks);
        }

        /// <summary>Reads from a channel of a device until it signals EOI: TALK, channel, the bytes, UNTALK.</summary>
        /// <param name="device">The device number.</param>
        /// <param name="channel">The channel (15 = status).</param>
        /// <param name="maxBytes">Stop after this many bytes even without EOI.</param>
        public byte[] Receive(int device, int channel, int maxBytes)
        {
            AtnOn();
            SendByte((byte)(TalkBase | device), false);
            SendByte((byte)(SecondaryBase | channel), false);

            // Turn the bus round: the computer holds DATA, lets go of ATN and CLK, and the
            // device takes CLK.
            _lines.SetDataOut(true);
            _lines.SetAtn(false);
            _lines.SetClockOut(false);
            WaitClock(true, "the device to take CLK after TALK");

            List<byte> bytes = new List<byte>();
            bool eoi = false;
            while (!eoi && bytes.Count < maxBytes)
            {
                bytes.Add(ReceiveByte(out eoi));
            }

            AtnOn();
            SendByte(Untalk, false);
            AtnOff();
            _lines.SetClockOut(false);
            _lines.SetDataOut(false);
            Pump(BetweenBytesTicks);
            return bytes.ToArray();
        }

        /// <summary>Lets the bus run for a number of ticks (microseconds).</summary>
        public void Pump(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                _bus.Clock();
            }
        }

        // ── Private methods ──

        private void AtnOn()
        {
            _lines.SetClockOut(true);
            _lines.SetDataOut(false);
            _lines.SetAtn(true);
            WaitData(true, "a device to answer ATN by pulling DATA");
            Pump(AfterAtnTicks);
        }

        private void AtnOff()
        {
            _lines.SetAtn(false);
            Pump(BetweenBytesTicks);
        }

        private void SendByte(byte value, bool eoi)
        {
            _lines.SetClockOut(false);
            WaitData(false, "the listener to let go of DATA (ready for data)");
            if (eoi)
            {
                // Not starting the byte tells the listener this is the last one; it answers
                // with a pulse on DATA.
                WaitData(true, "the listener's EOI answer");
                WaitData(false, "the end of the listener's EOI answer");
            }
            Pump(BitHalfTicks / 2);
            _lines.SetClockOut(true);
            Pump(BitHalfTicks);

            for (int bit = 0; bit < 8; bit++)
            {
                bool one = (value & (1 << bit)) != 0;
                _lines.SetDataOut(!one);
                Pump(BitHalfTicks);
                _lines.SetClockOut(false);
                Pump(BitHalfTicks);
                _lines.SetClockOut(true);
                _lines.SetDataOut(false);
            }
            WaitData(true, "the listener's acknowledge of the byte $" + value.ToString("X2"));
        }

        private byte ReceiveByte(out bool eoi)
        {
            eoi = false;
            WaitClock(false, "the talker to let go of CLK (ready to send)");
            _lines.SetDataOut(false);

            int waited = 0;
            while (!_lines.ClockIn && waited < EoiAfterTicks)
            {
                _bus.Clock();
                waited++;
            }
            if (!_lines.ClockIn)
            {
                eoi = true;
                _lines.SetDataOut(true);
                Pump(EoiAnswerTicks);
                _lines.SetDataOut(false);
                WaitClock(true, "the talker to start the last byte after EOI");
            }

            byte value = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                WaitClock(false, "bit " + bit + " of a byte from the talker");
                if (!_lines.DataIn)
                {
                    value |= (byte)(1 << bit);
                }
                WaitClock(true, "the end of bit " + bit);
            }
            _lines.SetDataOut(true);
            return value;
        }

        private void WaitData(bool pulled, string what)
        {
            int ticks = 0;
            while (_lines.DataIn != pulled)
            {
                if (ticks++ >= StuckTicks)
                {
                    throw new TimeoutException("IEC: waited 4 seconds for " + what + ".");
                }
                _bus.Clock();
            }
        }

        private void WaitClock(bool pulled, string what)
        {
            int ticks = 0;
            while (_lines.ClockIn != pulled)
            {
                if (ticks++ >= StuckTicks)
                {
                    throw new TimeoutException("IEC: waited 4 seconds for " + what + ".");
                }
                _bus.Clock();
            }
        }
    }
}
