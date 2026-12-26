//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>What an operator panel shows of the channels; plain reads, nothing is changed. Machine thread only.</summary>
    public sealed partial class S370ChannelSubsystem
    {
        /// <summary>Gets what a channel is doing now.</summary>
        /// <param name="channel">The channel number.</param>
        /// <returns>Its state; <see cref="S370ChannelActivity.Installed"/> false for a channel that is not there.</returns>
        public S370ChannelActivity ActivityOf(int channel)
        {
            if ((uint)channel >= MaxChannels || !_installed[channel]) return default;
            bool working = false;
            byte command = 0, flags = 0;
            S370ChannelStatus status = S370ChannelStatus.None;
            for (int i = 0; i < _workingCount; i++)
            {
                ushort address = _working[i];
                if (address >> 8 != channel || _detached[address]) continue;
                working = true;
                S370ChannelProgram? p = _programs[address];
                if (p == null) continue;
                command = p.Command;
                flags = p.Flags;
                status |= p.Status;
            }

            bool pending = _caiPending[channel];
            for (int i = 0; i < _queue.Count && !pending; i++) pending = _queue[i].Address >> 8 == channel;
            return new S370ChannelActivity(working, command, flags, status, pending);
        }
    }

    /// <summary>What one channel is doing, for an operator panel.</summary>
    public readonly struct S370ChannelActivity
    {
        /// <summary>Make one for an installed channel.</summary>
        /// <param name="working">A channel program runs.</param>
        /// <param name="command">The command code of its current CCW.</param>
        /// <param name="flags">The flags of its current CCW (CCW bits 32-39).</param>
        /// <param name="status">The channel status so far.</param>
        /// <param name="interruptionPending">An interruption condition waits in the channel.</param>
        public S370ChannelActivity(bool working, byte command, byte flags, S370ChannelStatus status, bool interruptionPending)
        {
            Installed = true;
            Working = working;
            Command = command;
            Flags = flags;
            Status = status;
            InterruptionPending = interruptionPending;
        }

        /// <summary>Gets a value indicating whether the channel is installed.</summary>
        public bool Installed { get; }

        /// <summary>Gets a value indicating whether a channel program runs.</summary>
        public bool Working { get; }

        /// <summary>Gets the command code of the current CCW; 0 when none runs.</summary>
        public byte Command { get; }

        /// <summary>Gets the flags of the current CCW.</summary>
        public byte Flags { get; }

        /// <summary>Gets the channel status so far.</summary>
        public S370ChannelStatus Status { get; }

        /// <summary>Gets a value indicating whether an interruption condition waits.</summary>
        public bool InterruptionPending { get; }
    }
}
