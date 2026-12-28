//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Machines.Base
{
    public abstract partial class MachineBase
    {
        /// <summary>
        /// Makes the ROM report of a machine that gets its ROM after it is built, so that a missing file
        /// is said on the screen and the ROM button has its slots.
        /// </summary>
        /// <remarks>
        /// The machine session calls this after the load. A machine that made its own report keeps it.
        /// </remarks>
        /// <param name="machineHome">
        /// The machine's folder, where the ROM was looked for.
        /// </param>
        /// <param name="loaded">
        /// True when the machine took a ROM.
        /// </param>
        public void ReportDeferredRom(string machineHome, bool loaded)
        {
            if (_romReport.Count > 0) return;

            IReadOnlyList<RomSlotResult> found = RomManager.Resolve(GetType(), null, machineHome);
            List<RomSlotResult> report = new List<RomSlotResult>(found.Count);
            for (int i = 0; i < found.Count; i++)
            {
                RomSlotResult slot = found[i];
                if (loaded && slot.IsCritical)
                {
                    // The machine can know its ROM by the contents, whatever the file is called.
                    slot = new RomSlotResult(slot.Slot, RomSlotState.Resolved, slot.Required, slot.Description,
                        null, slot.Data, null, "loaded by the machine");
                }
                else if (!loaded && slot.Required && slot.IsSatisfied)
                {
                    slot = new RomSlotResult(slot.Slot, RomSlotState.ReadError, slot.Required, slot.Description,
                        slot.ResolvedPath, slot.Data, slot.Md5, "the machine did not take " + slot.ResolvedPath);
                }
                report.Add(slot);
            }
            SetRomReport(report);
        }
    }
}
