//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Adapters.Console.Zilog
{
    /// <summary>
    /// Which output of the modem reaches one modem input of the SCC through the machine's modem
    /// cable.
    /// </summary>
    public enum Z8530ModemSignal
    {
        /// <summary>The cable leaves the SCC input unconnected: the modem does not drive it.</summary>
        None = 0,

        /// <summary>The modem's carrier detect (DCD, RS-232 pin 8).</summary>
        CarrierDetect = 1,

        /// <summary>The modem's clear to send (CTS, RS-232 pin 5).</summary>
        ClearToSend = 2,
    }

    /// <summary>
    /// Gives the emulated time in nanoseconds (the machine's scheduler time).
    /// </summary>
    /// <returns>Nanoseconds of emulated time since the machine started.</returns>
    public delegate long Z8530EmulatedTime();

    /// <summary>
    /// How a machine puts a Hayes modem on one of its SCC serial ports: which modem outputs reach
    /// the SCC's CTS and DCD inputs through its modem cable, the clocks the SCC's speed is made
    /// from, and the machine's time.
    /// </summary>
    /// <remarks>
    /// <para>The machine supplies only this data; the modem, its phone line and its phone book are
    /// the shared ones (<c>HayesSmartmodem2400</c>, <c>TcpPhoneLine</c>, <c>ModemPhoneBook</c>),
    /// the same as on the PC's serial ports.</para>
    /// <para>The speed the modem sees is the channel's transmit bit rate, worked out from the
    /// registers the guest wrote, as the SCC itself makes it: rate = clock / (2 x clock mode x
    /// (time constant + 2)), the time-constant formula of Zilog's SCC manuals (the "+ 2" is the
    /// same reload the chip model's generator uses, Channel.BrgReload; the page in the Zilog
    /// manual was not checked against a scan for this class); WR4 bits 7-6 the clock mode x1, x16, x32, x64; WR11 bits 4-3 the
    /// transmit clock, 00 the RTxC pin, 01 the TRxC pin, 10 the generator, 11 the DPLL; WR14 bit 1
    /// the generator's source, 1 PCLK, 0 RTxC). A transmit clock this model has no frequency for
    /// (the TRxC pin, the DPLL, a clock of 0) fails loudly instead of giving the modem a made-up
    /// speed.</para>
    /// </remarks>
    public sealed class Z8530ModemCable
    {
        /// <summary>
        /// Builds a cable description.
        /// </summary>
        /// <param name="toCts">The modem output that reaches the SCC's CTS input.</param>
        /// <param name="toDcd">The modem output that reaches the SCC's DCD input.</param>
        /// <param name="pclkHz">The frequency on the SCC's PCLK pin, in Hz (0 when not known).</param>
        /// <param name="rtxcHz">The frequency on the RTxC pin of both channels, in Hz (0 when not known).</param>
        /// <param name="time">The machine's emulated time.</param>
        /// <exception cref="ArgumentNullException"><paramref name="time"/> is null.</exception>
        public Z8530ModemCable(Z8530ModemSignal toCts, Z8530ModemSignal toDcd, double pclkHz, double rtxcHz, Z8530EmulatedTime time)
            : this(toCts, toDcd, pclkHz, rtxcHz, rtxcHz, time)
        {
        }

        /// <summary>
        /// Builds a cable description for an SCC whose two channels have different RTxC clocks
        /// (the Macintosh IIci: RTxCA 3.672 MHz, RTxCB tied to PCLK).
        /// </summary>
        /// <param name="toCts">The modem output that reaches the SCC's CTS input.</param>
        /// <param name="toDcd">The modem output that reaches the SCC's DCD input.</param>
        /// <param name="pclkHz">The frequency on the SCC's PCLK pin, in Hz (0 when not known).</param>
        /// <param name="rtxcHzChannelA">The frequency on channel A's RTxC pin, in Hz (0 when not known).</param>
        /// <param name="rtxcHzChannelB">The frequency on channel B's RTxC pin, in Hz (0 when not known).</param>
        /// <param name="time">The machine's emulated time.</param>
        /// <exception cref="ArgumentNullException"><paramref name="time"/> is null.</exception>
        public Z8530ModemCable(Z8530ModemSignal toCts, Z8530ModemSignal toDcd, double pclkHz, double rtxcHzChannelA, double rtxcHzChannelB, Z8530EmulatedTime time)
        {
            ToCts = toCts;
            ToDcd = toDcd;
            PclkHz = pclkHz;
            RtxcHzChannelA = rtxcHzChannelA;
            RtxcHzChannelB = rtxcHzChannelB;
            Time = time ?? throw new ArgumentNullException(nameof(time));
        }

        /// <summary>Gets the modem output that reaches the SCC's CTS input.</summary>
        public Z8530ModemSignal ToCts { get; }

        /// <summary>Gets the modem output that reaches the SCC's DCD input.</summary>
        public Z8530ModemSignal ToDcd { get; }

        /// <summary>Gets the PCLK frequency in Hz, or 0 when not known.</summary>
        public double PclkHz { get; }

        /// <summary>Gets channel A's RTxC frequency in Hz, or 0 when not known.</summary>
        public double RtxcHzChannelA { get; }

        /// <summary>Gets channel B's RTxC frequency in Hz, or 0 when not known.</summary>
        public double RtxcHzChannelB { get; }

        /// <summary>Gets the machine's emulated time.</summary>
        public Z8530EmulatedTime Time { get; }

        /// <summary>
        /// Gets the machine's network (<c>MachineBase.Ethernet</c>), which moves the emulated ISP
        /// along once a frame while a port is set to <c>isp</c> or <c>isp-slip</c>; null where the
        /// machine gives none (those choices are then refused).
        /// </summary>
        public RetroCore.Machines.Base.Network.EthernetManager? Network { get; init; }

        /// <summary>
        /// Works out the transmit bit rate of a channel from its WR4, WR11, WR12, WR13 and WR14.
        /// </summary>
        /// <param name="channelA">True for channel A, false for channel B (they may have different RTxC clocks).</param>
        /// <param name="wr4">WR4 (clock mode in bits 7-6).</param>
        /// <param name="wr11">WR11 (transmit clock source in bits 4-3).</param>
        /// <param name="wr12">WR12, the time constant's low byte.</param>
        /// <param name="wr13">WR13, the time constant's high byte.</param>
        /// <param name="wr14">WR14 (bit 1: generator source).</param>
        /// <returns>The bit rate, rounded to the nearest whole bit per second.</returns>
        /// <exception cref="NotSupportedException">The transmit clock is one this cable has no frequency for.</exception>
        public int TransmitBitRate(bool channelA, byte wr4, byte wr11, byte wr12, byte wr13, byte wr14)
        {
            int mode;
            switch ((wr4 >> 6) & 0x03)
            {
                case 0: mode = 1; break;
                case 1: mode = 16; break;
                case 2: mode = 32; break;
                default: mode = 64; break;
            }
            double rtxc = channelA ? RtxcHzChannelA : RtxcHzChannelB;
            double clock;
            switch ((wr11 >> 3) & 0x03)
            {
                case 0:
                    clock = rtxc;
                    if (clock <= 0) throw new NotSupportedException("The SCC transmits on its RTxC pin, whose frequency this machine does not give.");
                    break;
                case 2:
                    double source = (wr14 & 0x02) != 0 ? PclkHz : rtxc;
                    if (source <= 0) throw new NotSupportedException("The SCC's baud-rate generator runs from " + ((wr14 & 0x02) != 0 ? "PCLK" : "RTxC") + ", whose frequency this machine does not give.");
                    int timeConstant = (wr13 << 8) | wr12;
                    clock = source / (2.0 * (timeConstant + 2));
                    break;
                case 1:
                    throw new NotSupportedException("The SCC transmits on its TRxC pin; a clock on that pin is not modeled.");
                default:
                    throw new NotSupportedException("The SCC transmits on its DPLL output; the DPLL is not modeled.");
            }
            return (int)Math.Round(clock / mode);
        }
    }
}
