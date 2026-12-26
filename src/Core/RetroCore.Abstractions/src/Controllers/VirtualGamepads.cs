//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// Game pads that exist only in software: plugged in, pressed and moved by commands (the
    /// <c>controller.virtual.*</c> console commands, which MCP runs too), so a test or a person can
    /// drive a machine's joystick without a pad on the desk.
    /// </summary>
    /// <remarks>
    /// <para><b>Same path as a real pad.</b> A virtual pad writes into the program's ONE
    /// <see cref="GamepadInbox"/>, the inbox the SDL3 pad reader writes. It takes the lowest free
    /// pad number like a real pad, and the <see cref="ControllerRouter"/> maps it onto the machine's
    /// ports like a real pad, with the same settings (<c>machine.controller.setup PORT
    /// source=padN</c>). There is no second way into a machine.</para>
    /// <para><b>Numbers.</b> Every method takes the pad number counted from 0, as the inbox counts
    /// (the commands show it from 1, as pad1, pad2). A number that is not a virtual pad plugged in
    /// now is refused (the method returns false), so a command can never press a real pad.</para>
    /// <para><b>Triggers.</b> A trigger is held as a position (0 to 32767). Its button bit is set
    /// from the position by the same half-way rule as a real pad
    /// (<see cref="GamepadState.TriggerPressed"/>); pressing <c>lt</c> or <c>rt</c> as a button
    /// pulls the trigger all the way in, releasing it lets it out.</para>
    /// <para><b>Threads.</b> Any thread; a lock guards the pads, and the inbox has its own.</para>
    /// </remarks>
    public sealed class VirtualGamepads
    {
        // ── Fields ──

        private readonly object _lock = new object();
        private readonly GamepadInbox _inbox;
        private readonly List<VirtualPad> _pads = new List<VirtualPad>();
        private uint _nextId = 1;

        // ── Constants ──

        /// <summary>
        /// The start of a virtual pad's name when none is given; its own number follows.
        /// </summary>
        public const string DefaultName = "Virtual pad";

        /// <summary>
        /// A trigger pulled all the way in.
        /// </summary>
        public const short TriggerFull = 32767;

        // The two trigger bits, which follow the trigger positions instead of being held.
        private const GamepadButtons TriggerBits = GamepadButtons.LeftTrigger | GamepadButtons.RightTrigger;

        // ── Constructors ──

        /// <summary>
        /// Builds the virtual pads of a program.
        /// </summary>
        /// <param name="inbox">
        /// The program's pad inbox, the one its pad reader fills and its router reads.
        /// </param>
        /// <exception cref="System.ArgumentNullException">
        /// Thrown when <paramref name="inbox"/> is null.
        /// </exception>
        public VirtualGamepads(GamepadInbox inbox)
        {
            _inbox = inbox ?? throw new System.ArgumentNullException(nameof(inbox));
        }

        // ── Properties ──

        /// <summary>
        /// Gets the inbox the virtual pads write into.
        /// </summary>
        public GamepadInbox Inbox => _inbox;

        /// <summary>
        /// Gets the number of virtual pads plugged in now.
        /// </summary>
        public int Count
        {
            get
            {
                lock (_lock)
                {
                    return _pads.Count;
                }
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Plugs in a new virtual pad, let go and centred.
        /// </summary>
        /// <param name="name">
        /// The name shown for the pad; null or empty gives "Virtual pad N".
        /// </param>
        /// <returns>
        /// The pad number it got, counted from 0 (pad1 is 0).
        /// </returns>
        public int Plug(string? name)
        {
            lock (_lock)
            {
                uint id = _nextId++;
                string shown = string.IsNullOrWhiteSpace(name)
                    ? DefaultName + " " + id.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : name.Trim();
                VirtualPad pad = new VirtualPad(id);
                pad.Number = _inbox.ConnectVirtual(id, shown);
                _pads.Add(pad);
                _inbox.PublishVirtual(id, pad.ToState());
                return pad.Number;
            }
        }

        /// <summary>
        /// Unplugs a virtual pad; its pad number becomes free, and a port it drove reads let go.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <returns>
        /// True when a virtual pad had the number.
        /// </returns>
        public bool Unplug(int pad)
        {
            lock (_lock)
            {
                int index = IndexOf(pad);
                if (index < 0)
                {
                    return false;
                }
                _inbox.DisconnectVirtual(_pads[index].Id);
                _pads.RemoveAt(index);
                return true;
            }
        }

        /// <summary>
        /// Unplugs every virtual pad.
        /// </summary>
        public void UnplugAll()
        {
            lock (_lock)
            {
                for (int i = 0; i < _pads.Count; i++)
                {
                    _inbox.DisconnectVirtual(_pads[i].Id);
                }
                _pads.Clear();
            }
        }

        /// <summary>
        /// Presses buttons and keeps them down until they are released.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <param name="buttons">
        /// The buttons; <see cref="GamepadButtons.LeftTrigger"/> and
        /// <see cref="GamepadButtons.RightTrigger"/> pull their trigger all the way in.
        /// </param>
        /// <returns>
        /// True when a virtual pad has the number.
        /// </returns>
        public bool Press(int pad, GamepadButtons buttons)
        {
            lock (_lock)
            {
                int index = IndexOf(pad);
                if (index < 0)
                {
                    return false;
                }
                VirtualPad p = _pads[index];
                p.Buttons |= buttons & ~TriggerBits;
                if ((buttons & GamepadButtons.LeftTrigger) != 0) p.LeftTrigger = TriggerFull;
                if ((buttons & GamepadButtons.RightTrigger) != 0) p.RightTrigger = TriggerFull;
                _inbox.PublishVirtual(p.Id, p.ToState());
                return true;
            }
        }

        /// <summary>
        /// Lets buttons go.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <param name="buttons">
        /// The buttons; <see cref="GamepadButtons.LeftTrigger"/> and
        /// <see cref="GamepadButtons.RightTrigger"/> let their trigger out.
        /// </param>
        /// <returns>
        /// True when a virtual pad has the number.
        /// </returns>
        public bool Release(int pad, GamepadButtons buttons)
        {
            lock (_lock)
            {
                int index = IndexOf(pad);
                if (index < 0)
                {
                    return false;
                }
                VirtualPad p = _pads[index];
                p.Buttons &= ~buttons;
                if ((buttons & GamepadButtons.LeftTrigger) != 0) p.LeftTrigger = 0;
                if ((buttons & GamepadButtons.RightTrigger) != 0) p.RightTrigger = 0;
                _inbox.PublishVirtual(p.Id, p.ToState());
                return true;
            }
        }

        /// <summary>
        /// Lets everything go: no button down, both sticks centred, both triggers out.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <returns>
        /// True when a virtual pad has the number.
        /// </returns>
        public bool ReleaseAll(int pad)
        {
            lock (_lock)
            {
                int index = IndexOf(pad);
                if (index < 0)
                {
                    return false;
                }
                VirtualPad p = _pads[index];
                p.Buttons = GamepadButtons.None;
                p.LeftX = 0;
                p.LeftY = 0;
                p.RightX = 0;
                p.RightY = 0;
                p.LeftTrigger = 0;
                p.RightTrigger = 0;
                _inbox.PublishVirtual(p.Id, p.ToState());
                return true;
            }
        }

        /// <summary>
        /// Puts a stick at a position, where it stays until moved again.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <param name="side">
        /// The left or the right stick.
        /// </param>
        /// <param name="x">
        /// Across, -32768 (full left) to 32767 (full right).
        /// </param>
        /// <param name="y">
        /// Up and down, -32768 (full up) to 32767 (full down): the one sign rule of
        /// <see cref="GamepadState"/>.
        /// </param>
        /// <returns>
        /// True when a virtual pad has the number.
        /// </returns>
        public bool SetStick(int pad, GamepadSide side, short x, short y)
        {
            lock (_lock)
            {
                int index = IndexOf(pad);
                if (index < 0)
                {
                    return false;
                }
                VirtualPad p = _pads[index];
                if (side == GamepadSide.Left)
                {
                    p.LeftX = x;
                    p.LeftY = y;
                }
                else
                {
                    p.RightX = x;
                    p.RightY = y;
                }
                _inbox.PublishVirtual(p.Id, p.ToState());
                return true;
            }
        }

        /// <summary>
        /// Pulls a trigger to a position, where it stays until moved again.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <param name="side">
        /// The left or the right trigger.
        /// </param>
        /// <param name="value">
        /// 0 (let out) to 32767 (all the way in); a negative value counts as 0. From
        /// <see cref="GamepadState.TriggerPressed"/> on, the trigger also counts as a pressed
        /// button.
        /// </param>
        /// <returns>
        /// True when a virtual pad has the number.
        /// </returns>
        public bool SetTrigger(int pad, GamepadSide side, short value)
        {
            lock (_lock)
            {
                int index = IndexOf(pad);
                if (index < 0)
                {
                    return false;
                }
                VirtualPad p = _pads[index];
                short v = value < 0 ? (short)0 : value;
                if (side == GamepadSide.Left)
                {
                    p.LeftTrigger = v;
                }
                else
                {
                    p.RightTrigger = v;
                }
                _inbox.PublishVirtual(p.Id, p.ToState());
                return true;
            }
        }

        /// <summary>
        /// Reads what a virtual pad is doing now, as it was written into the inbox.
        /// </summary>
        /// <param name="pad">
        /// The pad number, counted from 0.
        /// </param>
        /// <param name="state">
        /// The pad's state, or a let-go state when no virtual pad has the number.
        /// </param>
        /// <returns>
        /// True when a virtual pad has the number.
        /// </returns>
        public bool TryGetState(int pad, out GamepadState state)
        {
            lock (_lock)
            {
                int index = IndexOf(pad);
                if (index < 0)
                {
                    state = default;
                    return false;
                }
                state = _pads[index].ToState();
                return true;
            }
        }

        /// <summary>
        /// Lists the pad numbers of the virtual pads plugged in now, in the order they were plugged
        /// in.
        /// </summary>
        /// <param name="into">
        /// The list the pad numbers (counted from 0) are added to.
        /// </param>
        public void PadNumbers(List<int> into)
        {
            lock (_lock)
            {
                for (int i = 0; i < _pads.Count; i++)
                {
                    into.Add(_pads[i].Number);
                }
            }
        }

        // ── Private methods ──

        // The list index of the virtual pad with a pad number, or -1. Called under the lock.
        private int IndexOf(int pad)
        {
            for (int i = 0; i < _pads.Count; i++)
            {
                if (_pads[i].Number == pad)
                {
                    return i;
                }
            }
            return -1;
        }

        // ── Nested types ──

        // One virtual pad: its ids and what is held on it.
        private sealed class VirtualPad
        {
            public VirtualPad(uint id)
            {
                Id = id;
            }

            public uint Id { get; }

            public int Number { get; set; }

            // The held buttons, without the two trigger bits.
            public GamepadButtons Buttons { get; set; }

            public short LeftX { get; set; }

            public short LeftY { get; set; }

            public short RightX { get; set; }

            public short RightY { get; set; }

            public short LeftTrigger { get; set; }

            public short RightTrigger { get; set; }

            // The pad's state with the trigger bits set by the half-way rule.
            public GamepadState ToState()
            {
                GamepadButtons buttons = Buttons;
                if (LeftTrigger >= GamepadState.TriggerPressed) buttons |= GamepadButtons.LeftTrigger;
                if (RightTrigger >= GamepadState.TriggerPressed) buttons |= GamepadButtons.RightTrigger;
                return new GamepadState(buttons, LeftX, LeftY, RightX, RightY, LeftTrigger, RightTrigger);
            }
        }
    }
}
