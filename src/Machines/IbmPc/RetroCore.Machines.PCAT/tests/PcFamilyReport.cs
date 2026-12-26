//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.Isa;
using RetroCore.Machines.PcFamily;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Writes a PC-family machine's set-up into the OS/screen test report: the machine class and
    /// the card in each ISA slot. Shared by the PC/AT and PC/XT tests (the PC/XT project compiles
    /// this file in), so there is one copy.
    /// </summary>
    internal static class PcFamilyReport
    {
        // ── Public methods ──

        /// <summary>
        /// Records the machine and its cards in the report of the test running now; does nothing
        /// when no report is being written.
        /// </summary>
        /// <param name="machine">
        /// The machine of the run.
        /// </param>
        public static void Describe(PcFamilyMachineBase machine)
        {
            OsTestReport? report = OsTestReport.Current;
            if (report == null)
            {
                return;
            }
            report.Option("Machine class", machine.GetType().Name);
            IsaBus isa = machine.Isa;
            for (int slot = 1; slot <= isa.SlotCount; slot++)
            {
                IIsaCard? card = isa.CardIn(slot);
                if (card == null)
                {
                    continue;
                }
                IsaCardAttribute? identity = IsaBus.GetCardAttribute(card.GetType());
                report.Option("ISA slot " + slot, identity == null ? card.GetType().Name : identity.Name + " (" + identity.Id + ")");
            }
        }
    }
}
