//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Hosting;
using RetroCore.Machines.C128;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Breakpoints panel shows which address space and which processor a break point is for.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class BreakpointPlaceListTests
    {
        [AvaloniaTest]
        public void TheList_ShowsTheSpaceAndTheProcessor()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new C128Machine());
            engine.Debug.EnableForPanel();
            DapSession dap = new DapSession(engine);
            try
            {
                SetInstructionBreakpointsRequest wanted = new SetInstructionBreakpointsRequest
                {
                    Breakpoints = new List<InstructionBreakpoint>
                    {
                        new InstructionBreakpoint { InstructionReference = "0x1300" },
                        new InstructionBreakpoint { InstructionReference = "phys:0x1400" },
                        new InstructionBreakpoint { InstructionReference = "z80/0x1500" },
                    },
                };
                DapResponse? answer = null;
                engine.Invoke(() => answer = engine.Debug.Session!.SendRequest(new DapRequest { Command = DapCommands.SetInstructionBreakpoints, Arguments = wanted }));
                Assert.That(answer!.Success, Is.True, answer.Message);

                dap.Refresh();

                Assert.That(dap.SourceBreakpoints, Has.Count.EqualTo(3));
                Assert.That(dap.SourceBreakpoints[0].Location, Is.EqualTo("0x1300"));
                Assert.That(dap.SourceBreakpoints[0].BoundTo, Is.EqualTo("virtual, 8502"));
                Assert.That(dap.SourceBreakpoints[1].Location, Is.EqualTo("phys:0x1400"));
                Assert.That(dap.SourceBreakpoints[1].BoundTo, Is.EqualTo("physical, 8502"));
                Assert.That(dap.SourceBreakpoints[2].BoundTo, Is.EqualTo("virtual, z80"));
            }
            finally
            {
                dap.Shutdown();
                engine.Debug.DisableForPanel();
                engine.DetachMachine();
            }
        }
    }
}
