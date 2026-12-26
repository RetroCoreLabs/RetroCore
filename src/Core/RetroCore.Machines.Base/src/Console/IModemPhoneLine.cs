//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// Where a call stands, as the telephone line sees it.
    /// </summary>
    public enum ModemCallState
    {
        /// <summary>
        /// An outgoing call is ringing at the far end, or an incoming call rings here and has not
        /// been answered.
        /// </summary>
        Ringing = 0,

        /// <summary>
        /// Both ends are on the line and the far end's carrier is present.
        /// </summary>
        Connected = 1,

        /// <summary>
        /// The call is over: refused, never answered, or one end hung up.
        /// </summary>
        Ended = 2,
    }

    /// <summary>
    /// The telephone line a modem is plugged into: the exchange that places its calls and rings it
    /// for incoming ones.
    /// </summary>
    /// <remarks>
    /// <para>The line belongs to the outside world, not to the modem, so its own threads may move
    /// a call along at any time; the modem looks at it from the machine thread. Every member must
    /// be safe for that.</para>
    /// </remarks>
    public interface IModemPhoneLine
    {
        /// <summary>
        /// Places a call.
        /// </summary>
        /// <param name="number">
        /// What the modem dialled, without the dial modifiers the modem itself acts on.
        /// </param>
        /// <returns>
        /// The call; it starts <see cref="ModemCallState.Ringing"/> and moves to
        /// <see cref="ModemCallState.Connected"/> or <see cref="ModemCallState.Ended"/>.
        /// </returns>
        IModemCall Dial(string number);

        /// <summary>
        /// Gets the incoming call ringing on the line now, or null when the line is quiet.
        /// </summary>
        /// <remarks>
        /// A call stays here, ringing, until it is answered or its caller gives up.
        /// </remarks>
        IModemCall? RingingCall { get; }

        /// <summary>
        /// Tells the line whether the modem is off the hook: while it is, a new caller is refused.
        /// </summary>
        /// <param name="offHook">
        /// True while the modem holds a call or is dialling.
        /// </param>
        void SetOffHook(bool offHook);
    }

    /// <summary>
    /// One telephone call, outgoing or incoming.
    /// </summary>
    public interface IModemCall
    {
        /// <summary>
        /// Gets where the call stands.
        /// </summary>
        ModemCallState State { get; }

        /// <summary>
        /// Answers an incoming call that is ringing.
        /// </summary>
        void Answer();

        /// <summary>
        /// Sends one byte to the far end.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// False when the call cannot take it now (the line's own buffer is full).
        /// </returns>
        bool TrySend(byte value);

        /// <summary>
        /// Takes the next byte that arrived from the far end.
        /// </summary>
        /// <param name="value">
        /// The byte, when one is waiting.
        /// </param>
        /// <returns>
        /// True when a byte was waiting.
        /// </returns>
        bool TryReceive(out byte value);

        /// <summary>
        /// Hangs up: the call is over at both ends.
        /// </summary>
        void HangUp();
    }
}
