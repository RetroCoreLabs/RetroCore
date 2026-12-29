//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// A synchronous controller-side driver for the CBM serial protocol — the
    /// computer's role on the bus, implemented in software the same way the C64
    /// KERNAL bit-bangs CIA2. It drives an <see cref="IecController"/>'s lines and
    /// pumps the bus clock until each handshake completes.
    /// </summary>
    /// <remarks>
    /// On a real machine the genuine KERNAL ROM plays this role (running on the
    /// emulated 6502, toggling the <see cref="IecController"/> lines), so a
    /// production C64 does NOT need this class. It exists for hosts without a
    /// KERNAL and, importantly, to exercise <see cref="IecSerialDevice"/> end to
    /// end: both sides implement the identical Butterfield handshake, so if they
    /// interoperate here they interoperate with the real KERNAL too.
    ///
    /// The methods block (pumping the bus) until the bus handshake for each byte
    /// completes; they are level-based and bounded by a safety iteration cap.
    /// </remarks>
    public sealed class IecSerialController
    {
        private const int HoldTicks = 2;
        private const int EoiTimeoutTicks = 200;
        private const int EoiAckHoldTicks = 80;
        private const int MaxPumps = 2_000_000;

        private readonly IECBus _bus;
        private readonly IecController _ctl;
        private bool _atnOn;

        /// <summary>Construct a controller driver over a bus and its line driver.</summary>
        /// <param name="bus">The IEC bus.</param>
        /// <param name="controller">The controller's line driver (already added to the bus).</param>
        public IecSerialController(IECBus bus, IecController controller)
        {
            _bus = bus;
            _ctl = controller;
        }

        // ── High-level operations ──

        /// <summary>
        /// Open a file on a device: LISTEN, OPEN-channel, the file name as data,
        /// then UNLISTEN (the drive opens the file on UNLISTEN).
        /// </summary>
        /// <param name="device">Device number (8-11).</param>
        /// <param name="channel">Secondary address / channel.</param>
        /// <param name="name">File name (use "$" for the directory).</param>
        public void Open(int device, int channel, string name)
        {
            Listen(device);
            SendByte((byte)(0xF0 | (channel & 0x0F)), false); // OPEN channel
            AtnOff();
            for (int i = 0; i < name.Length; i++)
            {
                SendByte((byte)name[i], i == name.Length - 1);
            }
            Unlisten();
        }

        /// <summary>
        /// TALK a device's channel and read every byte it sends, up to and
        /// including the EOI byte, then UNTALK.
        /// </summary>
        /// <param name="device">Device number (8-11).</param>
        /// <param name="channel">Secondary address / channel.</param>
        /// <returns>The bytes the device sent.</returns>
        public byte[] TalkAll(int device, int channel)
        {
            Talk(device);
            SendByte((byte)(0x60 | (channel & 0x0F)), false); // DATA channel
            Turnaround();

            List<byte> bytes = new List<byte>();
            bool eoi;
            int guard = 0;
            do
            {
                bytes.Add(ReceiveByte(out eoi));
            }
            while (!eoi && ++guard < 70000);

            Untalk();
            return bytes.ToArray();
        }

        // ── Command primitives ──

        /// <summary>Send a LISTEN command (ATN asserted) to a device. ATN stays asserted.</summary>
        /// <param name="device">Device number.</param>
        public void Listen(int device)
        {
            if (!_atnOn)
            {
                AtnOn();
            }
            SendByte((byte)(0x20 | (device & 0x1F)), false);
        }

        /// <summary>Send a TALK command (ATN asserted) to a device. ATN stays asserted.</summary>
        /// <param name="device">Device number.</param>
        public void Talk(int device)
        {
            if (!_atnOn)
            {
                AtnOn();
            }
            SendByte((byte)(0x40 | (device & 0x1F)), false);
        }

        /// <summary>Send UNLISTEN under ATN, then release ATN.</summary>
        public void Unlisten()
        {
            if (!_atnOn)
            {
                AtnOn();
            }
            SendByte(0x3F, false);
            AtnOff();
        }

        /// <summary>Send UNTALK under ATN, then release ATN.</summary>
        public void Untalk()
        {
            if (!_atnOn)
            {
                AtnOn();
            }
            SendByte(0x5F, false);
            AtnOff();
        }

        /// <summary>
        /// Send a raw command byte under ATN (e.g. a secondary address). ATN must
        /// already be asserted (via <see cref="Listen"/> / <see cref="Talk"/>).
        /// </summary>
        /// <param name="value">The command byte.</param>
        public void SendCommand(byte value) => SendByte(value, false);

        /// <summary>
        /// Reads one byte the way BASIC's GET# does: TALK and the channel, one byte, UNTALK.
        /// </summary>
        /// <param name="device">The device number.</param>
        /// <param name="channel">The secondary address of the open channel (0-15).</param>
        /// <param name="eoi">True when the device marked the byte as the last one.</param>
        /// <returns>The byte.</returns>
        public byte TalkOneByte(int device, int channel, out bool eoi)
        {
            Talk(device);
            SendCommand((byte)(0x60 | (channel & 0x0F)));
            Turnaround();
            byte value = ReceiveByte(out eoi);
            Untalk();
            return value;
        }

        /// <summary>Release the ATN line (end of the command sequence).</summary>
        public void AtnRelease() => AtnOff();

        /// <summary>
        /// Send a data byte to the addressed listener (ATN released). Set
        /// <paramref name="eoi"/> on the last byte of the transfer.
        /// </summary>
        /// <param name="value">The data byte.</param>
        /// <param name="eoi">True when this is the final byte.</param>
        public void SendData(byte value, bool eoi) => SendByte(value, eoi);

        // ── Bus phases ──

        private void AtnOn()
        {
            // Hold CLK true (talker) and release DATA BEFORE asserting ATN, so a
            // device entering command mode sees CLK already low and waits rather
            // than mistaking the idle line for "ready to send".
            _ctl.SetClockOut(true);
            _ctl.SetDataOut(false);
            _ctl.SetAtn(true);
            _atnOn = true;
            PumpUntil(() => _ctl.DataIn); // devices acknowledge ATN by pulling DATA
        }

        private void AtnOff()
        {
            _ctl.SetAtn(false);
            _atnOn = false;
        }

        // Send one byte as the talker (LSB first, EOI optional).
        private void SendByte(byte value, bool eoi)
        {
            _ctl.SetClockOut(false);          // ready to send (release CLK)
            PumpUntil(() => !_ctl.DataIn);    // listeners ready (DATA released)

            if (eoi)
            {
                PumpUntil(() => _ctl.DataIn);  // listener EOI ack (DATA pulse)
                PumpUntil(() => !_ctl.DataIn);
            }

            _ctl.SetClockOut(true);           // "not EOI" beat / hold CLK true
            PumpTicks(HoldTicks);

            for (int bit = 0; bit < 8; bit++)
            {
                bool one = (value & (1 << bit)) != 0;
                _ctl.SetDataOut(!one);        // logical 1 = DATA released
                _ctl.SetClockOut(false);      // data valid on CLK release
                PumpTicks(HoldTicks);
                _ctl.SetClockOut(true);
                _ctl.SetDataOut(false);
                PumpTicks(HoldTicks);
            }

            PumpUntil(() => _ctl.DataIn);     // listener frame acknowledge
        }

        // Hand the talker role to the device after a TALK command.
        private void Turnaround()
        {
            _ctl.SetDataOut(true);    // become listener (hold DATA true)
            _ctl.SetAtn(false);       // release ATN
            _atnOn = false;
            _ctl.SetClockOut(false);  // release CLK (device takes it)
            PumpUntil(() => _ctl.ClockIn); // device asserts CLK (now talker)
        }

        // Receive one byte as the listener.
        private byte ReceiveByte(out bool eoi)
        {
            eoi = false;
            PumpUntil(() => !_ctl.ClockIn);   // talker ready to send (CLK released)
            _ctl.SetDataOut(false);           // ready for data (release DATA)

            // Normal: talker asserts CLK quickly. EOI: it holds off ⇒ we time out.
            int t = 0;
            bool gotClk = false;
            while (t < EoiTimeoutTicks)
            {
                if (_ctl.ClockIn)
                {
                    gotClk = true;
                    break;
                }
                Pump();
                t++;
            }
            if (!gotClk)
            {
                eoi = true;
                _ctl.SetDataOut(true);        // EOI acknowledge
                PumpTicks(EoiAckHoldTicks);
                _ctl.SetDataOut(false);
                PumpUntil(() => _ctl.ClockIn);
            }

            byte value = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                PumpUntil(() => !_ctl.ClockIn); // bit valid on CLK release
                if (!_ctl.DataIn)               // DATA released = logical 1
                {
                    value |= (byte)(1 << bit);
                }
                PumpUntil(() => _ctl.ClockIn);  // CLK re-asserted between bits
            }

            _ctl.SetDataOut(true);              // frame acknowledge
            return value;
        }

        // ── Pump helpers ──

        private void Pump() => _bus.Clock();

        private void PumpTicks(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _bus.Clock();
            }
        }

        private void PumpUntil(Func<bool> condition)
        {
            int guard = 0;
            while (!condition() && guard++ < MaxPumps)
            {
                _bus.Clock();
            }
            if (guard >= MaxPumps)
            {
                throw new TimeoutException("IEC serial handshake did not complete (device not responding).");
            }
        }
    }
}
