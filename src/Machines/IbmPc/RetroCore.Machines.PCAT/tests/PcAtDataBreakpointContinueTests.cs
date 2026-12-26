//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// BUGS.md "DAP: continue from a data breakpoint stops again at the same instruction for
    /// ever": seen 2026-11-11 in the app on the 486 CS4031 board, OS/2 Warp 3 kernel, write
    /// watch on physical 0xA0DE0 stopped at EIP FFF7D657 and every continue stopped there again
    /// with all registers unchanged. This boots the installed OS/2 disk with a DAP session
    /// attached and the same watch, and records each stop: its CS:EIP, the instruction count and
    /// the registers. It fails when two stops in a row show no instruction retired between them.
    /// Measured 2026-11-22 (26 stops in 800 million instructions): continue always moves on. The four
    /// stops at 0160:FFF7D655 have identical registers but are about 135,000 cycles apart: OS/2 runs the
    /// same code with the same values again (ECX = 4 at each, one pass per VGA plane), and the stops
    /// then end. That is what looked like stopping for ever in the app; it is the guest, not the debugger.
    /// </summary>
    [TestFixture]
    public class PcAtDataBreakpointContinueTests
    {
        [Test]
        [Explicit("OS/2 boot of up to 400 million instructions; needs unittest-os2-warp3.img in the PC/AT HardDisks folder")]
        public void Os2Warp3_WriteWatchOnVgaRam_ContinueMovesOn()
        {
            string image = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks", "unittest-os2-warp3.img");
            string copy = Path.Combine(Path.GetTempPath(), "retrocore-os-databp-" + Guid.NewGuid().ToString("N") + ".img");
            File.Copy(image, copy);
            File.SetAttributes(copy, FileAttributes.Normal);
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", image);
            DapDebugSession session = new DapDebugSession();
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            try
            {
                Assert.That(machine.MountHardDiskFile(0, copy), Is.True);
                machine.Reset();
                session.Attach(machine);
                transport.Open();
                string lastHit = string.Empty;
                client.Stopped += body => lastHit = body.Description ?? string.Empty;
                client.SetDataBreakpoints(new DataBreakpoint
                {
                    DataId = "phys:0xA0DE0",
                    AccessType = DapDataAccessType.Write,
                    AddressSpace = DapDataAddressSpace.Physical,
                });

                ulong lastCount = ulong.MaxValue;
                uint lastEip = 0;
                int stops = 0;
                int sameInARow = 0;
                for (int chunk = 0; chunk < 8000 && stops < 400; chunk++)
                {
                    machine.Run(100_000);
                    if (machine.Cpu80x86.StopMode == CPU.Base.StopMode.NONE) continue;

                    stops++;
                    ulong count = (ulong)machine.Cpu80x86.TotalCycles;
                    uint eip = machine.Cpu80x86.Registers.State.EIP;
                    ref CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    TestContext.Out.WriteLine("stop " + stops + ": CS:EIP " + machine.Cpu80x86.Registers.CS.ToString("X4")
                        + ":" + eip.ToString("X8") + " cycles " + count + " [" + lastHit + "]"
                        + " EAX=" + st.EAX.ToString("X8") + " ECX=" + st.ECX.ToString("X8") + " EDX=" + st.EDX.ToString("X8")
                        + " ESI=" + st.ESI.ToString("X8") + " EDI=" + st.EDI.ToString("X8") + " ESP=" + st.ESP.ToString("X8"));
                    // Same place, same cycle count: nothing ran between the two stops.
                    sameInARow = (count == lastCount && eip == lastEip) ? sameInARow + 1 : 0;
                    Assert.That(sameInARow, Is.LessThan(3), "continue did not retire an instruction between stops");
                    lastCount = count;
                    lastEip = eip;
                    client.Continue();
                }
                TestContext.Out.WriteLine("stops: " + stops);
            }
            finally
            {
                client.Dispose();
                transport.Dispose();
                session.Dispose();
                machine.UnmountHardDisk(0);
                machine.Dispose();
                File.Delete(copy);
            }
        }
    }
}
