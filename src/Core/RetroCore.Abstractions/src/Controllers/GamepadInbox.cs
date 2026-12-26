//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// The latest state of every host game pad, handed from the thread that reads the pads to the
    /// thread that runs the machine.
    /// </summary>
    /// <remarks>
    /// <para><b>Pad numbers.</b> Every pad plugged in gets the lowest free number, counted from 0
    /// here and shown to the user as pad 1, pad 2 and so on. The number stays with the pad (by the
    /// pad reader's instance id) until it is unplugged; a pad plugged in later takes the lowest
    /// number that is free then. Any number of pads is allowed.</para>
    /// <para><b>Virtual pads.</b> A virtual pad (<see cref="VirtualGamepads"/>, driven by the
    /// <c>controller.virtual.*</c> console commands, which MCP runs too) is written into the SAME
    /// slots through <see cref="ConnectVirtual"/>, <see cref="PublishVirtual"/> and
    /// <see cref="DisconnectVirtual"/>. It takes a pad number like a real pad, and the router reads
    /// it like a real pad; its ids are kept apart from the pad reader's, so the two never mix.</para>
    /// <para><b>Threads.</b> Two writers (the pad reader: <see cref="Connect"/>,
    /// <see cref="Publish"/>, <see cref="Disconnect"/>; and the virtual pads, from the thread that
    /// runs a command) and any number of readers. Only the newest
    /// state of a pad is kept; a reader that is slow simply sees the newest one, nothing queues up.
    /// A lock guards the slots. Its cost is a few hundred calls a second, far below anything that
    /// shows in a profile.</para>
    /// </remarks>
    public sealed class GamepadInbox
    {
        // ── Fields ──

        private readonly object _lock = new object();
        private readonly List<Slot> _slots = new List<Slot>();
        private int _version;

        // ── Properties ──

        /// <summary>
        /// Gets a number that changes whenever a pad is plugged in or unplugged, so a window can
        /// tell when to draw its pad list again.
        /// </summary>
        public int Version => Volatile.Read(ref _version);

        /// <summary>
        /// Gets the number of pad numbers in use or used before (a number freed by an unplugged
        /// pad still counts until the end of the list is free).
        /// </summary>
        public int SlotCount
        {
            get
            {
                lock (_lock)
                {
                    return _slots.Count;
                }
            }
        }

        /// <summary>
        /// Gets the number of pads plugged in now.
        /// </summary>
        public int ConnectedCount
        {
            get
            {
                lock (_lock)
                {
                    int count = 0;
                    for (int i = 0; i < _slots.Count; i++)
                    {
                        if (_slots[i].Connected)
                        {
                            count++;
                        }
                    }
                    return count;
                }
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Records a pad that was plugged in and gives it the lowest free pad number.
        /// </summary>
        /// <param name="instanceId">
        /// The pad reader's id for this pad, unique while it is plugged in.
        /// </param>
        /// <param name="name">
        /// The pad's name, as the pad reports it.
        /// </param>
        /// <returns>
        /// The pad number, counted from 0. A pad already recorded keeps its number.
        /// </returns>
        public int Connect(uint instanceId, string name)
        {
            return ConnectSlot(instanceId, isVirtual: false, name);
        }

        /// <summary>
        /// Records a virtual pad that was plugged in and gives it the lowest free pad number, the
        /// same way as <see cref="Connect"/> does for a real pad.
        /// </summary>
        /// <param name="virtualId">
        /// The virtual pad's id, unique among the virtual pads while it is plugged in.
        /// </param>
        /// <param name="name">
        /// The name shown for the pad.
        /// </param>
        /// <returns>
        /// The pad number, counted from 0. A pad already recorded keeps its number.
        /// </returns>
        public int ConnectVirtual(uint virtualId, string name)
        {
            return ConnectSlot(virtualId, isVirtual: true, name);
        }

        /// <summary>
        /// Records that a pad was unplugged; its number becomes free and it reads as let go.
        /// </summary>
        /// <param name="instanceId">
        /// The pad reader's id for the pad.
        /// </param>
        public void Disconnect(uint instanceId)
        {
            DisconnectSlot(instanceId, isVirtual: false);
        }

        /// <summary>
        /// Records that a virtual pad was unplugged; its number becomes free.
        /// </summary>
        /// <param name="virtualId">
        /// The virtual pad's id.
        /// </param>
        public void DisconnectVirtual(uint virtualId)
        {
            DisconnectSlot(virtualId, isVirtual: true);
        }

        /// <summary>
        /// Records the newest state of a pad.
        /// </summary>
        /// <param name="instanceId">
        /// The pad reader's id for the pad; a pad never connected is ignored.
        /// </param>
        /// <param name="state">
        /// What the pad is doing now.
        /// </param>
        public void Publish(uint instanceId, in GamepadState state)
        {
            PublishSlot(instanceId, isVirtual: false, state);
        }

        /// <summary>
        /// Records the newest state of a virtual pad.
        /// </summary>
        /// <param name="virtualId">
        /// The virtual pad's id; a pad never connected is ignored.
        /// </param>
        /// <param name="state">
        /// What the pad is doing now.
        /// </param>
        public void PublishVirtual(uint virtualId, in GamepadState state)
        {
            PublishSlot(virtualId, isVirtual: true, state);
        }

        /// <summary>
        /// Tells whether the pad with a number is a virtual pad.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <returns>
        /// True when a virtual pad has the number now; false for a real pad or a free number.
        /// </returns>
        public bool IsVirtual(int pad)
        {
            lock (_lock)
            {
                return (uint)pad < (uint)_slots.Count && _slots[pad].Connected && _slots[pad].Virtual;
            }
        }

        /// <summary>
        /// Reads the newest state of a pad.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <param name="state">
        /// The pad's newest state, or a let-go state when no pad has the number.
        /// </param>
        /// <returns>
        /// True when a pad with that number is plugged in.
        /// </returns>
        public bool TryRead(int pad, out GamepadState state)
        {
            lock (_lock)
            {
                if ((uint)pad < (uint)_slots.Count && _slots[pad].Connected)
                {
                    state = _slots[pad].State;
                    return true;
                }
            }
            state = default;
            return false;
        }

        /// <summary>
        /// Gets the name of the pad with a number.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <returns>
        /// The pad's name, or an empty string when no pad has the number now.
        /// </returns>
        public string NameOf(int pad)
        {
            lock (_lock)
            {
                if ((uint)pad < (uint)_slots.Count && _slots[pad].Connected)
                {
                    return _slots[pad].Name;
                }
            }
            return string.Empty;
        }

        // ── Private methods ──

        // Gives a pad the lowest free number (or the one it has).
        private int ConnectSlot(uint instanceId, bool isVirtual, string name)
        {
            lock (_lock)
            {
                int known = IndexOfInstance(instanceId, isVirtual);
                if (known >= 0)
                {
                    return known;
                }
                int free = -1;
                for (int i = 0; i < _slots.Count; i++)
                {
                    if (!_slots[i].Connected)
                    {
                        free = i;
                        break;
                    }
                }
                if (free < 0)
                {
                    _slots.Add(new Slot());
                    free = _slots.Count - 1;
                }
                Slot slot = _slots[free];
                slot.Connected = true;
                slot.Virtual = isVirtual;
                slot.InstanceId = instanceId;
                slot.Name = name ?? string.Empty;
                slot.State = default;
                _version++;
                return free;
            }
        }

        // Frees a pad's number; it reads as let go.
        private void DisconnectSlot(uint instanceId, bool isVirtual)
        {
            lock (_lock)
            {
                int index = IndexOfInstance(instanceId, isVirtual);
                if (index < 0)
                {
                    return;
                }
                Slot slot = _slots[index];
                slot.Connected = false;
                slot.State = default;
                _version++;
            }
        }

        // Keeps a pad's newest state.
        private void PublishSlot(uint instanceId, bool isVirtual, in GamepadState state)
        {
            lock (_lock)
            {
                int index = IndexOfInstance(instanceId, isVirtual);
                if (index >= 0)
                {
                    _slots[index].State = state;
                }
            }
        }

        // The slot of a connected pad by its id and kind, or -1. Called under the lock.
        private int IndexOfInstance(uint instanceId, bool isVirtual)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Connected && _slots[i].Virtual == isVirtual && _slots[i].InstanceId == instanceId)
                {
                    return i;
                }
            }
            return -1;
        }

        // ── Nested types ──

        // One pad number: whether a pad has it now, and that pad's newest state.
        private sealed class Slot
        {
            public bool Connected;
            public bool Virtual;
            public uint InstanceId;
            public string Name = string.Empty;
            public GamepadState State;
        }
    }
}
