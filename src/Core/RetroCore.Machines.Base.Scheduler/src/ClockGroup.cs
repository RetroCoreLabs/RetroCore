//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Scheduler
{
    /// <summary>
    /// Devices that never sleep and always fire together: the same interval and the same due time.
    /// They share one due time, so a firing is a plain walk through <see cref="Members"/>.
    /// </summary>
    /// <remarks>
    /// The due time is kept in the first member's entry. The entries of the others are not kept up to
    /// date; <see cref="Dissolve"/> writes it back to them before anything looks at them one by one.
    /// </remarks>
    internal sealed class ClockGroup
    {
        // The due time the running pass came for, before it was moved on.
        private long _firedWhole;
        private uint _firedFraction;

        /// <summary>
        /// Makes a group.
        /// </summary>
        /// <param name="members">
        /// The devices, in the order of the scheduler's list, all due at the same time.
        /// </param>
        public ClockGroup(TickScheduledDevice[] members)
        {
            Members = members;
            for (int i = 0; i < members.Length; i++)
            {
                members[i].Group = this;
                members[i].Queue = TickScheduledDevice.InGroup;
            }
        }

        /// <summary>
        /// The devices, in the order of the scheduler's list.
        /// </summary>
        public TickScheduledDevice[] Members { get; }

        /// <summary>
        /// The tick on which the group is due.
        /// </summary>
        public long NextTick => Members[0].NextTick;

        /// <summary>
        /// The tick of the last pass in which the group fired, or -1.
        /// </summary>
        public long FiredOn { get; private set; } = -1;

        /// <summary>
        /// Moves the due time on, at the start of the pass in which the group fires.
        /// </summary>
        /// <param name="now">
        /// The scheduler tick of the pass.
        /// </param>
        public void BeginPass(long now)
        {
            TickScheduledDevice first = Members[0];
            _firedWhole = first.DueWhole;
            _firedFraction = first.DueFraction;
            first.Advance(now);
            FiredOn = now;
        }

        /// <summary>
        /// Ends the group: every member has its own due time again.
        /// </summary>
        /// <param name="firing">
        /// Whether the group fires in a pass that has not ended.
        /// </param>
        /// <param name="passPosition">
        /// The list position of the device being clocked in that pass. A member there or later has not
        /// had its clock yet, so it is still due at the time the pass came for.
        /// </param>
        public void Dissolve(bool firing, int passPosition)
        {
            long nextWhole = Members[0].DueWhole;
            uint nextFraction = Members[0].DueFraction;
            for (int i = 0; i < Members.Length; i++)
            {
                TickScheduledDevice member = Members[i];
                if (firing && member.Position >= passPosition) member.SetDue(_firedWhole, _firedFraction);
                else member.SetDue(nextWhole, nextFraction);
                member.Group = null;
                member.Queue = TickScheduledDevice.InNoQueue;
            }
        }
    }
}
