//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// A device (or a control unit and its devices) that is reached through more than one
    /// channel path: a control unit with a two-channel switch (the 3803 two-channel switch, the
    /// 2821 two-channel switch) or with two interfaces of its own (the 2804). The paths may be two
    /// channels of one <see cref="S370ChannelSubsystem"/> or channels of two subsystems (two
    /// machines, or two processing units).
    /// </summary>
    /// <remarks>
    /// <para>GA22-7000-4 page 186: "Switching equipment is available to make some devices
    /// accessible to two or more channels by switching devices between control units and control
    /// units between channels"; page 191: "Input/output devices accessible through more than one
    /// channel have a distinct address for each path of communications". Each channel sees its
    /// own interruption conditions, busy and status from the device. The device decides what one path
    /// sees while the other path uses it (control unit busy, busy, status it holds for one path
    /// only); the channel only has to keep the paths apart.</para>
    /// <para>The machine attaches the device once per path with
    /// <see cref="S370ChannelSubsystem.Attach(ushort, IS370MultiPathDevice, int)"/>. The
    /// subsystem then gives each path its own <see cref="IS370DeviceSignals"/>
    /// (<see cref="ConnectOn"/>), its own subchannel and its own interruption conditions, and asks
    /// every question with the path number. Path numbers are the device's own (0 = the first
    /// interface, A; 1 = the second, B); the channel never compares them across subsystems.</para>
    /// <para>Each member is the per-path form of the <see cref="IS370Device"/> member or the
    /// optional interface member of the same name, with the same contract:
    /// <see cref="IS370SignalingDevice.Connect"/>, <see cref="IS370ChainAwareDevice.ChainEnded"/>,
    /// <see cref="IS370ResettableDevice.SystemReset"/> (a system reset reaches the device on the
    /// path whose channel was reset only), <see cref="IS370OperationalDevice.Operational"/>,
    /// <see cref="IS370StatusSelectingDevice.SelectsWithPendingStatus"/> and
    /// <see cref="IS370SelectionRefusedDevice.SelectionRefused"/>. A device on several paths
    /// therefore always gets the system-reset signal, the end of each chain and its signals: these
    /// are not optional for it.</para>
    /// <para>Existing single-path devices are unchanged: they implement <see cref="IS370Device"/>
    /// and are attached with <see cref="S370ChannelSubsystem.Attach(ushort, IS370Device)"/>.</para>
    /// </remarks>
    public interface IS370MultiPathDevice
    {
        /// <summary>Gets the device type (the same on every path).</summary>
        ushort DeviceType { get; }

        /// <summary>Gets the number of paths the device has (2 for a two-channel switch).</summary>
        int PathCount { get; }

        /// <summary>Gets the status the device holds for the channel on one path.</summary>
        /// <param name="path">The path.</param>
        /// <returns>The status, or <see cref="S370UnitStatus.None"/>.</returns>
        S370UnitStatus PendingStatusOn(int path);

        /// <summary>
        /// Gets a value indicating whether the device is busy as the channel on one path sees it
        /// before selecting it (running an operation that path started).
        /// </summary>
        /// <param name="path">The path.</param>
        /// <returns>True when busy.</returns>
        bool BusyOn(int path);

        /// <summary>
        /// Gets a value indicating whether the device answers to its address on one path (see
        /// <see cref="IS370OperationalDevice"/>; a control unit switched off one interface).
        /// </summary>
        /// <param name="path">The path.</param>
        /// <returns>True when operational there.</returns>
        bool OperationalOn(int path);

        /// <summary>The channel on one path took or cleared the status the device holds for it.</summary>
        /// <param name="path">The path.</param>
        void ClearPendingStatusOn(int path);

        /// <summary>Initial selection on one path (see <see cref="IS370Device.Select"/>).</summary>
        /// <param name="path">The path.</param>
        /// <param name="command">The command code.</param>
        /// <returns>The initial status.</returns>
        S370UnitStatus SelectOn(int path, byte command);

        /// <summary>Carry out a command accepted on one path (see <see cref="IS370Device.Execute"/>).</summary>
        /// <param name="path">The path.</param>
        /// <param name="command">The command code.</param>
        /// <param name="data">The channel's data path.</param>
        /// <param name="nanoseconds">How long the operation takes in machine time.</param>
        /// <returns>The ending status.</returns>
        S370UnitStatus ExecuteOn(int path, byte command, IS370DataPath data, out long nanoseconds);

        /// <summary>Called once per path by the subsystem the path is attached to.</summary>
        /// <param name="path">The path.</param>
        /// <param name="signals">Where the device reports late endings and its own status on this path.</param>
        void ConnectOn(int path, IS370DeviceSignals signals);

        /// <summary>The channel program that ran on this path has ended (see <see cref="IS370ChainAwareDevice"/>).</summary>
        /// <param name="path">The path.</param>
        void ChainEndedOn(int path);

        /// <summary>The channel on this path signals system reset (see <see cref="IS370ResettableDevice"/>).</summary>
        /// <param name="path">The path.</param>
        void SystemResetOn(int path);

        /// <summary>
        /// The device holds status for this path and is about to be offered a command there:
        /// should it get the command itself (see <see cref="IS370StatusSelectingDevice"/>)?
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="command">The command code.</param>
        /// <returns>True to have <see cref="SelectOn"/> called; false for busy plus the held status.</returns>
        bool SelectsWithPendingStatusOn(int path, byte command);

        /// <summary>
        /// The channel on this path refused a selection because of the device's busy answer
        /// (see <see cref="IS370SelectionRefusedDevice"/>).
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="answer">The status the program was given.</param>
        void SelectionRefusedOn(int path, S370UnitStatus answer);
    }
}
