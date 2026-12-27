//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Buses.SCSI;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// A SCSI target that plays a fixed list of bus phases, for what no real disk here does: a message
    /// in the middle of a command, a disconnect, a target that goes away.
    /// </summary>
    internal sealed class ScriptedTarget : SCSIDevice
    {
        private const SCSIControl Lines = SCSIControl.S_BSY | SCSIControl.S_REQ | SCSIControl.S_PHASE_MASK;

        private readonly struct Move
        {
            public readonly SCSIControl Phase;
            public readonly byte Value;

            public Move(SCSIControl phase, byte value)
            {
                Phase = phase;
                Value = value;
            }
        }

        private readonly SCSIBus _bus;
        private readonly List<Move> _moves = new List<Move>();
        private int _next;
        private bool _selected;
        private bool _acknowledged;

        public ScriptedTarget(SCSIBus bus, byte id)
            : base(bus, id)
        {
            _bus = bus;
            _bus.ControlWait(scsi_refid, SCSIControl.S_ALL, SCSIControl.S_ALL);
        }

        /// <summary>
        /// The bytes the initiator sent, in order.
        /// </summary>
        public List<byte> Received { get; } = new List<byte>();

        /// <summary>
        /// ATN as it was when each of those bytes was acknowledged.
        /// </summary>
        public List<bool> Attention { get; } = new List<bool>();

        /// <summary>
        /// After the last byte the target leaves the bus.
        /// </summary>
        public bool LeavesAtEnd { get; set; } = true;

        /// <summary>
        /// Adds bytes the target asks for.
        /// </summary>
        public ScriptedTarget Takes(SCSIControl phase, int count)
        {
            for (int i = 0; i < count; i++) _moves.Add(new Move(phase, 0));
            return this;
        }

        /// <summary>
        /// Adds bytes the target sends.
        /// </summary>
        public ScriptedTarget Sends(SCSIControl phase, params byte[] values)
        {
            for (int i = 0; i < values.Length; i++) _moves.Add(new Move(phase, values[i]));
            return this;
        }

        public override void DeviceStart()
        {
        }

        public override void DeviceReset()
        {
        }

        public override void scsi_ctrl_changed()
        {
            SCSIControl lines = (SCSIControl)_bus.ControlRead();
            bool select = (lines & SCSIControl.S_SEL) != 0;
            bool acknowledge = (lines & SCSIControl.S_ACK) != 0;
            if (!_selected)
            {
                if (!select || (lines & SCSIControl.S_BSY) != 0 || (_bus.DataRead() & (1 << scsi_id)) == 0) return;
                _selected = true;
                _bus.ControlWrite(scsi_refid, SCSIControl.S_BSY, SCSIControl.S_BSY);
                return;
            }
            if (select) return;
            if (acknowledge && !_acknowledged)
            {
                _acknowledged = true;
                Received.Add(_bus.DataRead());
                Attention.Add((lines & SCSIControl.S_ATN) != 0);
                _bus.ControlWrite(scsi_refid, 0, SCSIControl.S_REQ);
            }
            else if (!acknowledge && (_acknowledged || (lines & SCSIControl.S_REQ) == 0)) Ask();
        }

        internal override long ClocksUntilStep() => long.MaxValue;

        private void Ask()
        {
            _acknowledged = false;
            if (_next == _moves.Count)
            {
                _bus.DataWrite(scsi_refid, 0);
                if (LeavesAtEnd) _bus.ControlWrite(scsi_refid, 0, Lines);
                return;
            }
            Move move = _moves[_next++];
            _bus.DataWrite(scsi_refid, move.Value);
            _bus.ControlWrite(scsi_refid, move.Phase | SCSIControl.S_REQ, SCSIControl.S_REQ | SCSIControl.S_PHASE_MASK);
        }
    }
}
