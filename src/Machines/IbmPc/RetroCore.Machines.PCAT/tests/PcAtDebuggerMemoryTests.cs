//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Intelx86;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Server;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The debugger's memory view on a PC with paging on: a plain address is the program's, <c>phys:</c> is
    /// the board's.
    /// </summary>
    [TestFixture]
    public class PcAtDebuggerMemoryTests
    {
        /// <summary>
        /// Linear 00005000 is mapped to the page at 00006000; the debugger shows either on request.
        /// </summary>
        [Test]
        public void ReadMemory_WithPaging_ShowsTheProgramsPageOrThePhysicalOne()
        {
            PcAt386Machine machine = new PcAt386Machine();
            DapDebugSession session = new DapDebugSession();
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            try
            {
                session.Attach(machine);
                transport.Open();
                WriteDword(machine, 0x1000, 0x2000 | 3);
                WriteDword(machine, 0x2000 + 5 * 4, 0x6000 | 3);
                machine.Bus.WriteMemory(0x5000, 0x55);
                machine.Bus.WriteMemory(0x6000, 0x66);
                Cpu8086 cpu = machine.Cpu80x86;
                cpu.Registers.State.CR3 = 0x1000;
                cpu.Registers.State.CR0 |= 0x8000_0001u;
                cpu.OnCr0Changed();

                Assert.That(ReadOne(client, "0x5000"), Is.EqualTo(0x66), "as the program sees it");
                Assert.That(ReadOne(client, "phys:0x5000"), Is.EqualTo(0x55), "physical");
            }
            finally
            {
                client.Dispose();
                transport.Dispose();
                session.Dispose();
                machine.Dispose();
            }
        }

        private static byte ReadOne(DapClient client, string reference)
            => Convert.FromBase64String(client.ReadMemory(reference, count: 1).Data!)[0];

        private static void WriteDword(PcAt386Machine machine, uint address, uint value)
        {
            for (int i = 0; i < 4; i++) machine.Bus.WriteMemory(address + (uint)i, (byte)(value >> (8 * i)));
        }
    }
}
