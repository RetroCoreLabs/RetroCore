//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Does the compact Macintosh's cursor actually move when the host moves the mouse?
    /// </summary>
    /// <remarks>
    /// <para><b>Why this reads GUEST memory rather than chip pins</b></para>
    /// The existing MacQuadratureMouseTests prove the machine toggles VIA PB4/PB5 and the SCC's
    /// DCD lines. That is necessary and it is not sufficient: reported 2026-09-08, the 128K and
    /// 512K take mouse CLICKS but the pointer does not move, with those chip-level tests passing.
    ///
    /// <para>Button and movement travel by different routes, which is exactly why one can work
    /// while the other does not. The button is a level on VIA PB3 that the ROM polls. Movement is
    /// a pair of quadrature lines whose transitions raise an SCC external/status interrupt; the
    /// handler then reads PB4/PB5 for direction. So a test that stops at the pins cannot tell
    /// "the lines wiggled" from "the System moved its cursor".</para>
    ///
    /// <para>The Mac keeps its pointer in low memory: MTemp at $0828, RawMouse at $082C and Mouse
    /// at $0830, each a Point of vertical word then horizontal word, big-endian. Watching those is
    /// watching the thing the user actually sees.</para>
    /// </remarks>
    [TestFixture]
    public class MacCompactMouseTrackingTests
    {
        /// <summary>Low-memory MTemp — the raw position the interrupt path writes.</summary>
        private const uint MTemp = 0x0828;

        /// <summary>Low-memory RawMouse — the position before jerk/acceleration.</summary>
        private const uint RawMouse = 0x082C;

        /// <summary>Low-memory Mouse — the position the OS has accepted.</summary>
        private const uint MouseLoc = 0x0830;

        /// <summary>Reads a Mac Point out of guest memory as a packed value.</summary>
        /// <param name="machine">The machine to read.</param>
        /// <param name="address">Low-memory address of the Point.</param>
        /// <returns>The four bytes, big-endian, as one value.</returns>
        private static uint ReadPoint(MacClassicMachine machine, uint address)
        {
            uint v = 0;
            for (int b = 0; b < 4; b++)
            {
                v = (v << 8) | machine.Bus.ReadMemory(address + (uint)b);
            }
            return v;
        }

        /// <summary>Renders a packed Mac Point as "v,h".</summary>
        /// <param name="packed">The packed point.</param>
        /// <returns>Readable coordinates.</returns>
        private static string Show(uint packed)
        {
            int v = (short)((packed >> 16) & 0xFFFF);
            int h = (short)(packed & 0xFFFF);
            return "(" + v + "," + h + ")";
        }

        /// <summary>Builds a compact Mac with its real ROM and runs it to a settled state.</summary>
        /// <param name="configId">Model id, such as "128" or "Plus".</param>
        /// <returns>The booted machine, or null when its ROM is not installed.</returns>
        private static MacClassicMachine? Booted(string configId)
        {
            string romsDir = RetroCorePaths.GetMachineRomsRoot("Macintosh");
            uint expected = MacRomLoader.GetExpectedChecksum(configId);
            if (!MacRomLoader.TryLoadRomByChecksum(romsDir, expected, out byte[] rom)) return null;

            // The Plus boots System Tools through the patched ROM path; the 128K and 512K have the
            // chip path only (their 64 KB ROM has no driver the patch knows) and boot System 1.1
            // from a 400K image through the IWM.
            bool chipOnly = configId == "128" || configId == "512";
            MacClassicMachine machine = new MacClassicMachine(configId, chipOnly ? MacFloppyMode.EmulatedChip : MacFloppyMode.PatchedRom);
            if (!machine.LoadRom(rom)) return null;
            machine.Reset();

            // BOOT IT. A bare ROM sits at the insert-disk prompt, and the first measurement taken
            // that way showed the cursor globals frozen and zero SCC interrupts - which could
            // equally have meant "the ROM has not enabled mouse interrupts yet". Booting the
            // System removes that ambiguity, because the Finder certainly tracks a mouse.
            string disks = Path.Combine(RetroCorePaths.GetMachineHome("Macintosh"), "Media", "Disks");
            string image = Path.Combine(disks, chipOnly ? "System 1.1g (400K).img" : "SystemTools.img");
            if (File.Exists(image))
            {
                if (chipOnly)
                {
                    using FileStream fs = new FileStream(image, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(image), readOnly: true);
                }
                else
                {
                    machine.HostFloppyDriver.LoadFloppyImage(0, File.ReadAllBytes(image), readOnly: false);
                }
            }

            // Measured earlier: the 128K reaches the Finder desktop by about 4M instructions.
            for (int i = 0; i < 400; i++) machine.Run(130_560);
            return machine;
        }

        /// <summary>
        /// Dumps the three gates a DCD transition must pass to become an interrupt.
        /// </summary>
        /// <param name="machine">The machine whose SCC to inspect.</param>
        /// <remarks>
        /// Read by reflection because the register block is private, which is right for shipping
        /// code. CheckIrq needs all three: WR1 external/status interrupts per channel, WR15 DCD
        /// interrupt enable per channel, and WR9 master interrupt enable. Whichever is clear is
        /// the reason the mouse lines wiggle and the CPU never hears about it.
        /// </remarks>
        private static void DumpSccGates(MacClassicMachine machine)
        {
            object scc = machine.SCC;
            System.Reflection.FieldInfo? regsField = scc.GetType().GetField("regs",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (regsField == null) { TestContext.Out.WriteLine("  (no regs field)"); return; }

            object? regs = regsField.GetValue(scc);
            if (regs == null) { TestContext.Out.WriteLine("  (regs null)"); return; }

            TestContext.Out.WriteLine("  MIE(WR9)=" + Member(regs, "MasterInterruptControl")
                + "  IP(RR3)=" + Member(regs, "InterruptPending"));

            foreach (string ch in new[] { "ChannelA", "ChannelB" })
            {
                object? channel = regs.GetType().GetProperty(ch)?.GetValue(regs)
                                  ?? regs.GetType().GetField(ch)?.GetValue(regs);
                if (channel == null) { TestContext.Out.WriteLine("  " + ch + ": (not found)"); continue; }

                TestContext.Out.WriteLine("  " + ch
                    + "  WR1=" + Member(channel, "WriteRegister1")
                    + "  WR15=" + Member(channel, "InterruptEnable")
                    + "  DcdChanged=" + Member(channel, "DcdChanged")
                    + "  RR0=" + Member(channel, "ReadRegister0"));
            }
        }

        /// <summary>Reads a property or field by name, whatever its visibility.</summary>
        /// <param name="target">Object to read from.</param>
        /// <param name="name">Member name.</param>
        /// <returns>The value rendered as text, or a marker when absent.</returns>
        private static string Member(object target, string name)
        {
            const System.Reflection.BindingFlags Flags =
                System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic;

            object? v = target.GetType().GetProperty(name, Flags)?.GetValue(target)
                        ?? target.GetType().GetField(name, Flags)?.GetValue(target);
            return v == null ? "?" : v.ToString() ?? "?";
        }

        /// <summary>
        /// Reports whether injected movement reaches the System's cursor globals.
        /// </summary>
        /// <param name="configId">Model to check.</param>
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [Category("Diagnostic")]
        [Explicit("Boots a real ROM and injects motion; run by name.")]
        public void Report_DoesTheCursorMove(string configId)
        {
            MacClassicMachine? machine = Booted(configId);
            if (machine == null)
            {
                TestContext.Out.WriteLine(configId + ": ROM not installed — nothing measured.");
                Assert.Pass("No ROM.");
                return;
            }

            // Where in the funnel does it stop? A DCD transition only becomes an interrupt when
            // the ROM has enabled external/status interrupts, DCD interrupts and the master
            // enable. Counting the SCC's own interrupt event separates "the lines wiggled" from
            // "the CPU was told", which is the join the button path does not use.
            int sccInterrupts = 0;
            machine.SCC.OnInterruptChanged += asserted => { if (asserted) sccInterrupts++; };

            uint mtempBefore = ReadPoint(machine, MTemp);
            uint rawBefore = ReadPoint(machine, RawMouse);
            uint mouseBefore = ReadPoint(machine, MouseLoc);

            // A steady drag, the way a hand moves: many small steps, with the machine running
            // between them so the interrupt path has somewhere to run.
            for (int step = 0; step < 400; step++)
            {
                machine.MovePointer(3, 2, false, false);
                machine.Run(20_000);
            }

            uint mtempAfter = ReadPoint(machine, MTemp);
            uint rawAfter = ReadPoint(machine, RawMouse);
            uint mouseAfter = ReadPoint(machine, MouseLoc);

            TestContext.Out.WriteLine(configId + ":  SCC interrupts during the drag = " + sccInterrupts);
            DumpSccGates(machine);

            // Is the machine even at the Finder? A cursor that never moves means nothing if the
            // ROM is still sitting at the insert-disk prompt.
            uint[]? fb = machine.Video.GetDisplayBuffer();
            int lit = 0;
            if (fb != null) { for (int i = 0; i < fb.Length; i++) if ((fb[i] & 0x00FFFFFFu) != 0) lit++; }
            TestContext.Out.WriteLine("  screen lit = " + lit + "/" + (fb == null ? 0 : fb.Length));

            // Does the write window actually route to the SCC now? Read the same register through
            // BOTH windows: if the mirror works they return the same byte; if the write window is
            // still unmapped the second read comes back as open bus.
            byte viaRead = machine.Bus.ReadMemory(0x80_0000u);
            byte viaWrite = machine.Bus.ReadMemory(0xA0_0000u);
            TestContext.Out.WriteLine("  SCC via $80_0000 = 0x" + viaRead.ToString("X2")
                + "   via $A0_0000 = 0x" + viaWrite.ToString("X2")
                + (viaRead == viaWrite ? "   (mirror routes)" : "   (MIRROR NOT ROUTING)"));
            TestContext.Out.WriteLine("  MTemp    " + Show(mtempBefore) + " -> " + Show(mtempAfter)
                + (mtempBefore != mtempAfter ? "   MOVED" : "   still"));
            TestContext.Out.WriteLine("  RawMouse " + Show(rawBefore) + " -> " + Show(rawAfter)
                + (rawBefore != rawAfter ? "   MOVED" : "   still"));
            TestContext.Out.WriteLine("  Mouse    " + Show(mouseBefore) + " -> " + Show(mouseAfter)
                + (mouseBefore != mouseAfter ? "   MOVED" : "   still"));

            Assert.Pass("Reported.");
        }
    }
}
