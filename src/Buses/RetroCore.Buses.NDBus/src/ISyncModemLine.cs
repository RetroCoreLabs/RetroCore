//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The modem side of an <see cref="NDBusSyncModem"/>: what a synchronous modem gives the card
    /// on its V.24 / RS-232 plug, and what the card gives it.
    /// </summary>
    /// <remarks>
    /// A synchronous modem supplies the bit clocks (transmitter timing, receiver timing), so the
    /// line, not the card, decides the bit rate. With no line attached the card gets no clock
    /// and nothing moves, as on a card with nothing plugged in.
    ///
    /// The card works bit by bit because its USRT hunts for sync one bit at a time. A transport
    /// that carries characters (TCP byte streams, a link to another emulator) turns them into
    /// bits here, and gets the character boundaries from <see cref="TransmitCharacterStarted"/>.
    ///
    /// Pin numbers are the V.24 / RS-232 pins written on the 1050 card drawing (sheet 2A50).
    /// </remarks>
    public interface ISyncModemLine
    {
        /// <summary>
        /// Bit rate of both modem clocks in bits per second; 0 = no clock.
        /// </summary>
        int BitRate { get; }

        /// <summary>
        /// Received line signal detector, "carrier" (pin 8).
        /// </summary>
        bool Carrier { get; }

        /// <summary>
        /// Data set ready (pin 6).
        /// </summary>
        bool DataSetReady { get; }

        /// <summary>
        /// Ready for sending, "clear to send" (pin 5).
        /// </summary>
        bool ReadyForSending { get; }

        /// <summary>
        /// Calling indicator, "ring" (pin 22).
        /// </summary>
        bool CallingIndicator { get; }

        /// <summary>
        /// The card's "connect data set to line", data terminal ready (pin 20).
        /// </summary>
        /// <param name="on">
        /// True when the card asserts it.
        /// </param>
        void SetDataTerminalReady(bool on);

        /// <summary>
        /// The card's request to send (pin 4).
        /// </summary>
        /// <param name="on">
        /// True when the card asserts it.
        /// </param>
        void SetRequestToSend(bool on);

        /// <summary>
        /// One transmitter bit time: the level on transmitted data (pin 2).
        /// </summary>
        /// <param name="bit">
        /// 0 or 1.
        /// </param>
        void TransmitBit(int bit);

        /// <summary>
        /// The card's USRT has just chosen the next character to send. Called before its first
        /// bit reaches <see cref="TransmitBit"/>. For transports that carry characters.
        /// </summary>
        /// <param name="character">
        /// The character, data bits only.
        /// </param>
        /// <param name="isFill">
        /// True when it came from the transmitter sync register because the
        /// program wrote nothing in time (idle fill, SCT), false for a written data character.
        /// </param>
        void TransmitCharacterStarted(byte character, bool isFill);

        /// <summary>
        /// One receiver bit time: the level on received data (pin 3).
        /// </summary>
        /// <returns>
        /// 0 or 1.
        /// </returns>
        int ReceiveBit();
    }
}
