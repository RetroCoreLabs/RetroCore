//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>
    /// A machine with two debugger views of its own: "Levels", whose first line opens two further
    /// lines, and "Lines". A third view uses a number that belongs to the debugger itself, to
    /// show that the session leaves such a view out.
    /// </summary>
    public sealed class MockMachineWithViews : MachineBase, IMachineDebugViews
    {
        /// <summary>The number of the "Levels" view.</summary>
        public const int LevelsReference = MachineDebugViewReferences.Base + 0;

        /// <summary>The number of the "Lines" view.</summary>
        public const int LinesReference = MachineDebugViewReferences.Base + 1;

        /// <summary>The number that opens the lines below "Level 3".</summary>
        public const int Level3Reference = MachineDebugViewReferences.Base + 103;

        /// <summary>When true the machine also hands in a view with a number below the machine range.</summary>
        public bool AlsoOfferViewWithDebuggerNumber { get; set; }

        /// <summary>How many times the session asked for the lines of a view.</summary>
        public int VariableRequests { get; private set; }

        private readonly MockCpu _mockCpu;
        private readonly MockMemoryBus _mockBus;

        private MockMachineWithViews(MockMemoryBus bus, MockCpu cpu) : base(bus, cpu)
        {
            _mockBus = bus;
            _mockCpu = cpu;
        }

        /// <summary>Factory — builds a fresh, zeroed machine.</summary>
        public static MockMachineWithViews Create()
        {
            MockMemoryBus bus = new MockMemoryBus();
            MockCpu cpu = new MockCpu(bus);
            return new MockMachineWithViews(bus, cpu);
        }

        /// <inheritdoc/>
        public void AddDebugViews(List<MachineDebugView> views)
        {
            views.Add(new MachineDebugView { Name = "Levels", VariablesReference = LevelsReference, Expensive = false });
            views.Add(new MachineDebugView { Name = "Lines", VariablesReference = LinesReference, Expensive = true });
            if (AlsoOfferViewWithDebuggerNumber)
            {
                views.Add(new MachineDebugView { Name = "Wrong number", VariablesReference = 1 });
            }
        }

        /// <inheritdoc/>
        public bool TryGetDebugVariables(int variablesReference, List<MachineDebugVariable> variables)
        {
            VariableRequests++;
            if (variablesReference == LevelsReference)
            {
                variables.Add(new MachineDebugVariable { Name = "Current level", Value = "3", Type = "level" });
                variables.Add(new MachineDebugVariable { Name = "Level 3", Value = "P=001234", VariablesReference = Level3Reference });
                return true;
            }
            if (variablesReference == Level3Reference)
            {
                variables.Add(new MachineDebugVariable { Name = "P", Value = "001234" });
                variables.Add(new MachineDebugVariable { Name = "A", Value = "000042" });
                return true;
            }
            if (variablesReference == LinesReference)
            {
                variables.Add(new MachineDebugVariable { Name = "Line 1", Value = "idle" });
                return true;
            }
            return false;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _mockCpu.Reset();
            _mockBus.Reset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => 0;
    }
}
