//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// One I/O device as the channel sees it. Each device package implements it; the channel
    /// code never names a device type. All calls come on the machine thread.
    /// </summary>
    /// <remarks>
    /// This is the selection-level part (GA22-7000-4 "Input/Output Operations": initial
    /// selection, pending status, busy). Data transfer and ending status are added with the
    /// channel-program work.
    /// <para><b>Immediate operations</b> (GA22-7000-4 page 222): a device that carries out a
    /// command at once returns status holding channel end (normally channel end and device end)
    /// from <see cref="Select"/>; <see cref="Execute"/> is then not called and no data moves.
    /// Status without channel end from <see cref="Select"/> is a refused command.</para>
    /// <para><b>Channel end now, device end later</b> (pages 189, 205, 214, 222; a 3270 Erase
    /// All Unprotected or Select, for example): <see cref="Select"/> (or
    /// <see cref="Execute"/>) returns channel end without device end. The device stays
    /// <see cref="Busy"/> and, when it finishes, sets <see cref="PendingStatus"/> to device end
    /// (plus status modifier, unit check, ... as it decides) and calls
    /// <see cref="IS370DeviceSignals.StatusPending"/>. When the CCW chains commands, the
    /// subchannel stays working and that device end decides the chaining; otherwise channel
    /// end goes to the program at once and the device end becomes its own interruption
    /// condition. A device doing this in a command chain must implement
    /// <see cref="IS370SignalingDevice"/>.</para>
    /// <para><b>Halt</b>: a device that reacts to HALT I/O / HALT DEVICE also implements
    /// <see cref="IS370HaltableDevice"/>.</para>
    /// </remarks>
    public interface IS370Device
    {
        /// <summary>Gets the device type, for example 0x3215 or 0x3330 (sense ID, configuration lists).</summary>
        ushort DeviceType { get; }

        /// <summary>
        /// Gets the status the device is holding for the program (an interruption condition not
        /// yet accepted; status the device raised on its own stays here until the CPU accepts
        /// the interruption, see <see cref="IS370DeviceSignals.StatusPending"/>), or
        /// <see cref="S370UnitStatus.None"/>.
        /// </summary>
        S370UnitStatus PendingStatus { get; }

        /// <summary>Gets a value indicating whether the device is running an earlier operation.</summary>
        bool Busy { get; }

        /// <summary>Clear the pending status: TEST I/O and START I/O cleared it (pages 204, 208).</summary>
        void ClearPendingStatus();

        /// <summary>
        /// Initial selection: offer a command. Returns the initial status: None when the command
        /// is accepted; otherwise the status to report (unit check with sense set, for example).
        /// </summary>
        /// <param name="command">The CCW command code.</param>
        /// <returns>The initial status.</returns>
        S370UnitStatus Select(byte command);

        /// <summary>
        /// Carry out an accepted command, moving data through <paramref name="data"/>, and return
        /// the ending status (normally channel end and device end, plus unit check, unit
        /// exception or status modifier as the device decides).
        /// </summary>
        /// <param name="command">The command code (all eight bits, modifiers included).</param>
        /// <param name="data">The channel's data path for this operation.</param>
        /// <param name="nanoseconds">
        /// How long the operation takes in machine time; the channel presents the ending status
        /// that much later (0 = at the next scheduler tick).
        /// </param>
        /// <returns>The ending status.</returns>
        S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds);
    }

    /// <summary>
    /// The channel side of one data transfer. The channel follows the CCW count, data chaining,
    /// skip and read backward behind these calls; the device only moves bytes.
    /// </summary>
    public interface IS370DataPath
    {
        /// <summary>Take the next byte of an output (write, control) operation from storage.</summary>
        /// <param name="value">The byte.</param>
        /// <returns>False when the channel has no more data (count exhausted, or an error stopped it).</returns>
        bool TryTakeByte(out byte value);

        /// <summary>Give the next byte of an input (read, read backward, sense) operation.</summary>
        /// <param name="value">The byte.</param>
        /// <returns>False when the channel takes no more data.</returns>
        bool TryPutByte(byte value);
    }
}
