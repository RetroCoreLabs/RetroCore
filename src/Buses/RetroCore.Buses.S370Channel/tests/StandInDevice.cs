//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.S370Channel.Tests
{
    /// <summary>A device whose answers the test sets, with the optional halt and signal interfaces.</summary>
    internal sealed class StandInDevice : IS370Device, IS370HaltableDevice, IS370SignalingDevice
    {
        public ushort DeviceType => 0x9999;

        public S370UnitStatus Pending { get; set; }

        public bool IsBusy { get; set; }

        /// <summary>Initial status for every command.</summary>
        public S370UnitStatus Initial { get; set; }

        /// <summary>When set, <see cref="Initial"/> is given once, then None.</summary>
        public bool InitialOnce { get; set; }

        public int LastCommand { get; private set; } = -1;

        public S370UnitStatus PendingStatus => Pending;

        public bool Busy => IsBusy;

        public int WantOut { get; set; }

        public byte[] ReadData { get; set; } = Array.Empty<byte>();

        public S370UnitStatus Ending { get; set; } = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

        public bool EndingOnce { get; set; }

        public byte[] Written { get; private set; } = Array.Empty<byte>();

        public string Commands { get; private set; } = "";

        public long Nanoseconds { get; set; }

        /// <summary>Execute answers "no end yet" and keeps the data path.</summary>
        public bool EndLater { get; set; }

        /// <summary>The data path of the last Execute.</summary>
        public IS370DataPath? Path { get; private set; }

        /// <summary>The signals the channel gave at Attach.</summary>
        public IS370DeviceSignals? Signals { get; private set; }

        /// <summary>Halt calls, as "T" (operation timed) or "F".</summary>
        public string Halts { get; private set; } = "";

        /// <summary>When set, a halt of a timed operation ends it with this status at once.</summary>
        public S370UnitStatus? HaltEnding { get; set; }

        public void ClearPendingStatus() => Pending = S370UnitStatus.None;

        public S370UnitStatus Select(byte command)
        {
            LastCommand = command;
            S370UnitStatus s = Initial;
            if (InitialOnce) Initial = S370UnitStatus.None;
            return s;
        }

        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
        {
            nanoseconds = EndLater ? IS370SignalingDevice.NoEndYet : Nanoseconds;
            Path = data;
            Commands += command.ToString("X2") + " ";
            if (EndLater) return S370UnitStatus.None;
            if ((command & 3) == 1)
            {
                byte[] got = new byte[WantOut];
                int n = 0;
                while (n < WantOut && data.TryTakeByte(out byte b)) got[n++] = b;
                Array.Resize(ref got, n);
                Written = got;
            }
            else if ((command & 3) == 2 || (command & 0x0F) == 0x0C)
            {
                for (int i = 0; i < ReadData.Length && data.TryPutByte(ReadData[i]); i++)
                {
                }
            }

            S370UnitStatus end = Ending;
            if (EndingOnce) Ending = S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            return end;
        }

        public bool Halt(bool operationTimed, out S370UnitStatus ending, out long nanoseconds)
        {
            Halts += operationTimed ? "T" : "F";
            nanoseconds = 0;
            ending = HaltEnding ?? S370UnitStatus.None;
            return operationTimed && HaltEnding.HasValue;
        }

        public void Connect(IS370DeviceSignals signals) => Signals = signals;
    }
}
