//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;

namespace RetroCore.Hosting.Machines.Tips
{
    /// <summary>
    /// Demo-only <c>tips</c> command — prints the long-form usage hints
    /// that used to flood the overlay at startup. Now hidden behind a
    /// command so the opening prompt stays readable.
    /// </summary>
    [CommandModule(Name = "tips", Category = CommandCategories.Program, Description = "Hints on keyboard, clipboard, drag-drop, debugging, and machine quirks.")]
    public sealed class TipsCommandModule
    {
        /// <summary>Print the tips block.</summary>
        [Command("tips", Description = "Show keyboard, clipboard, drag-drop, debugging, and machine-specific hints.")]
        public void ShowTips(ICommandContext ctx)
        {
            ctx.Output.WriteLine("── Machine lifecycle ──");
            ctx.Output.WriteLine("  machine.list                      browse every machine the catalogue found");
            ctx.Output.WriteLine("  machine.start <id>                attach + auto-run   (dragon32 / applei / appleiiplus / tiki100)");
            ctx.Output.WriteLine("  machine.create <id>               attach paused (pre-mount workflow)");
            ctx.Output.WriteLine("  machine.mount <slot> <path>       attach media before running");
            ctx.Output.WriteLine("  machine.run / machine.pause       gate the host auto-tick");
            ctx.Output.WriteLine("  machine.stop                      detach current machine");
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("── Debugging (DAP-routed) ──");
            ctx.Output.WriteLine("  cpu.pause / cpu.continue          pause / resume CPU  (aliases: p / c)");
            ctx.Output.WriteLine("  cpu.step / cpu.next / cpu.stepout single-step         (aliases: s / n / so)");
            ctx.Output.WriteLine("  cpu.regs / regs / r               dump registers");
            ctx.Output.WriteLine("  cpu.pc / cpu.reg <name>           show PC / one register");
            ctx.Output.WriteLine("  cpu.reg.set <name> <value>        write a register");
            ctx.Output.WriteLine("  cpu.disasm [--addr X] [--count N] disassemble          (aliases: d / u)");
            ctx.Output.WriteLine("  mem.dump <addr> [--count N]       hex+ASCII dump       (aliases: m / dm)");
            ctx.Output.WriteLine("  break.set / break.clear / break.list");
            ctx.Output.WriteLine("  watch.set / watch.clear / watch.list");
            ctx.Output.WriteLine("  trace.on [--ring N] / trace.off / trace  CPU execution tracing");
            ctx.Output.WriteLine("  dap.start [--port N] / dap.status        enable DAP TCP for external debuggers");
            ctx.Output.WriteLine("  radix hex|dec|oct|cmbhex                 change number display globally");
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("── Keyboard / clipboard in the overlay ──");
            ctx.Output.WriteLine("  Ctrl+V                paste clipboard into the editor line");
            ctx.Output.WriteLine("  Ctrl+C                copy selection (or editor line if no selection)");
            ctx.Output.WriteLine("  Mouse drag            select scrollback; right-click copies it");
            ctx.Output.WriteLine("  ↑ / ↓                 walk command history");
            ctx.Output.WriteLine("  mouse wheel           scroll the scrollback");
            ctx.Output.WriteLine("  End                   toggle machine display behind overlay (half / hidden)");
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("── Keyboard / drag-drop with overlay closed ──");
            ctx.Output.WriteLine("  right-click           paste clipboard into the attached machine (drip-fed)");
            ctx.Output.WriteLine("  drag a file          machine loads it (cart/tape) or types it through the keyboard");
            ctx.Output.WriteLine("  input.mode text|matrix   layout-correct chars vs physical-key-only (games)");
            ctx.Output.WriteLine("  kb.type / kb.paste / kb.load <path>   type text, the clipboard or a text file");
            ctx.Output.WriteLine("  machine.load <path>   load a program, snapshot, tape or disk with the machine's loader");
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("── Machine-specific notes ──");
            ctx.Output.WriteLine("  Apple I   ROM is embedded (Integer BASIC + WozMon + Krusader) — boots to \\");
            ctx.Output.WriteLine("  Apple II  needs a ROM: drop apple.rom / APPLE2E.ROM into");
            ctx.Output.WriteLine("            %UserProfile%\\Documents\\RetroCore\\Machines\\AppleII\\ROMs\\");
            ctx.Output.WriteLine("            or pass machine.start appleiiplus --args \"--rom=C:\\path\\to\\apple.rom\"");
        }
    }
}
