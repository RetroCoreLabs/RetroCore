//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// ============================================================================
// ND-100 machine-specific DAP scopes.
//
// WHY THIS FILE EXISTS
// --------------------
// The generic DAP "Registers" scope enumerates the [Register] layout, which can
// only ever describe the CURRENTLY ACTIVE context. The ND-100 has SIXTEEN
// register banks - one per program level - plus a page control register per
// level. With only the generic scope, a debugger session cannot answer even the
// most basic ND-100 question: "which level is this, and what is the other level
// doing?" That gap cost a live debugging session on 2026-07-30, where the level
// had to be argued about from an instruction trace instead of simply read.
//
// The C port nd100x already solves this. It publishes (src/debugger/debugger.c):
//   SCOPE_ID_LEVELS      1002       "Interrupt levels" - PIL, PVL + 16 levels
//   SCOPE_ID_PIL_BASE    1300-1315  one expandable sub-scope per level
// with each level decoding its PCR into ring / PT / APT inline. This file is the
// C# equivalent, deliberately mirroring the same information so the two ports
// can be compared line for line during debugging.
//
// NOTE ON THREADS: nd100x models levels as SCOPES, not as DAP threads - its
// thread id is hard-coded to 1 and dap_server_send_thread_event is a stub. That
// is the right call and is copied here: DAP threads imply independent execution
// contexts, whereas ND-100 levels share one CPU and only one is ever running.
// ============================================================================

using System.Collections.Generic;
using Emulated.DAP;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100
{
    public partial class ND100Machine
    {
        // Variable references for the ND-100 scopes. All at or above
        // DAP_MACHINE_SCOPE_BASE so they cannot collide with the generic
        // Registers (1000) / Memory (2000/2001) references.
        private const int DAP_ND100_LEVELS = DAP_MACHINE_SCOPE_BASE + 0;      // 10000
        private const int DAP_ND100_STATUS_FLAGS = DAP_MACHINE_SCOPE_BASE + 1; // 10001

        // UART state of every terminal on the machine. Exists because typed characters can
        // be queued on a terminal and never handed to the CPU, and the only way to tell
        // which of the two gates in NDBusTerminal.Clock() is shut is to read the receiver
        // and transmitter status directly. See DOCS\BUG_ND100_CONSOLE_TCP_STALLS.md.
        private const int DAP_ND100_TERMINALS = DAP_MACHINE_SCOPE_BASE + 2;     // 10002

        // State of every HDLC card on the machine. Exists because D100's HDLC line went silent
        // until a restart (BUGS.md, 2026-12-06): the card took TCP bytes and answered nothing,
        // and nothing could tell whether the card stopped handing frames to the CPU or SINTRAN
        // stopped reading them.
        private const int DAP_ND100_HDLC = DAP_MACHINE_SCOPE_BASE + 3;          // 10003

        // One sub-scope per program level: 10100 + level, levels 0..15.
        private const int DAP_ND100_PIL_BASE = DAP_MACHINE_SCOPE_BASE + 100;   // 10100
        private const int DAP_ND100_PIL_END = DAP_ND100_PIL_BASE + 15;         // 10115

        // Kept so the handler can be detached again; subscribing twice would double every
        // captured character.
        private CharacterOutputHandler _dapConsoleHandler;

        /// <summary>
        /// Route ND-100 console output into the DAP console ring buffer.
        /// </summary>
        /// <remarks>
        /// The ConnectionManager already raises OnActiveConsoleOutput for every character the
        /// active console emits - the boot harness uses exactly this event. It was simply never
        /// connected to the DAP side, so "console read" returned empty forever.
        /// </remarks>
        protected override void DapHookConsoleOutput(bool enable)
        {
            if (ConnectionManager == null) return;

            if (enable)
            {
                if (_dapConsoleHandler != null) return;   // already hooked
                _dapConsoleHandler = (deviceId, ch) => OnConsoleCapturedChar((byte)ch);
                ConnectionManager.OnActiveConsoleOutput += _dapConsoleHandler;
            }
            else if (_dapConsoleHandler != null)
            {
                ConnectionManager.OnActiveConsoleOutput -= _dapConsoleHandler;
                _dapConsoleHandler = null;
            }
        }

        /// <summary>
        /// Send keyboard input to the ND-100 console over DAP.
        /// </summary>
        /// <remarks>
        /// Without this the base class answers "Console input not supported on this machine",
        /// so a headless session could READ the console but never TYPE at it - which makes
        /// unattended driving of SINTRAN (login, set-avail, the ND-500 monitor) impossible.
        /// The C port nd100x has had console write since its cmd_console_write.
        ///
        /// The escape handling matches the MCP client's documented contract: \r Enter, \n LF,
        /// \t Tab,  Escape - Escape being the one that actually matters here, since it is
        /// what wakes a SINTRAN terminal to the "ENTER" prompt.
        /// </remarks>
        protected override DapResponse WriteConsoleInput(string input)
        {
            if (input == null) input = string.Empty;

            int sent = 0;

            // "hex:1B0D" - raw bytes. This is how a client sends control characters that do not
            // survive JSON transport intact, and ESC (0x1B) is the important one: it is what
            // wakes a SINTRAN terminal to the "ENTER" prompt. DECODING IS THE SERVER'S JOB -
            // sending the literal text "hex:1B" to the terminal (which is what this did before)
            // types six harmless characters and looks exactly like a dead console.
            if (input.StartsWith("hex:", System.StringComparison.OrdinalIgnoreCase))
            {
                string hex = input.Substring(4);
                for (int i = 0; i + 1 < hex.Length; i += 2)
                {
                    if (byte.TryParse(hex.Substring(i, 2),
                        System.Globalization.NumberStyles.HexNumber, null, out byte b))
                    {
                        SerialDataOutput((char)b);
                        sent++;
                    }
                }
            }
            else
            {
                // Backslash escapes, per the client contract: \r Enter, \n LF, \t Tab,
                //  Escape, \\ a literal backslash.
                for (int i = 0; i < input.Length; i++)
                {
                    char c = input[i];
                    if (c == '\\' && i + 1 < input.Length)
                    {
                        char n = input[i + 1];
                        if (n == 'r') { SerialDataOutput('\r'); i++; sent++; continue; }
                        if (n == 'n') { SerialDataOutput('\n'); i++; sent++; continue; }
                        if (n == 't') { SerialDataOutput('\t'); i++; sent++; continue; }
                        if (n == '\\') { SerialDataOutput('\\'); i++; sent++; continue; }
                        if ((n == 'u' || n == 'U') && i + 5 < input.Length
                            && ushort.TryParse(input.Substring(i + 2, 4),
                                System.Globalization.NumberStyles.HexNumber, null, out ushort u))
                        {
                            SerialDataOutput((char)u);
                            i += 5;
                            sent++;
                            continue;
                        }
                    }
                    SerialDataOutput(c);
                    sent++;
                }
            }

            return new DapResponse
            {
                Success = true,
                Command = "consoleWrite",
                Body = new { sent }
            };
        }

        /// <summary>
        /// Publish the ND-100 specific scopes alongside the generic ones.
        /// </summary>
        protected override void DapAddMachineScopes(List<Scope> scopes)
        {
            scopes.Add(new Scope
            {
                Name = "Interrupt levels",
                VariablesReference = DAP_ND100_LEVELS,
                Expensive = false
            });
            scopes.Add(new Scope
            {
                Name = "Status flags",
                VariablesReference = DAP_ND100_STATUS_FLAGS,
                Expensive = false
            });
            scopes.Add(new Scope
            {
                Name = "Terminals",
                VariablesReference = DAP_ND100_TERMINALS,
                Expensive = false
            });
            scopes.Add(new Scope
            {
                Name = "HDLC",
                VariablesReference = DAP_ND100_HDLC,
                Expensive = false
            });
        }

        /// <summary>
        /// Resolve an ND-100 scope reference into variables.
        /// </summary>
        protected override bool DapTryGetMachineVariables(int variablesReference, List<Variable> variables)
        {
            // Terminal UART state does not need the CPU register file, so answer it before
            // the CpuND100 guard below.
            if (variablesReference == DAP_ND100_TERMINALS)
            {
                AddTerminalVariables(variables);
                return true;
            }

            // HDLC card state does not need the CPU register file either.
            if (variablesReference == DAP_ND100_HDLC)
            {
                AddHdlcVariables(variables);
                return true;
            }

            // The CPU may not be an ND-100 (this machine class is also used for ND-110/120
            // variants, which share the register file) - guard rather than cast blindly.
            var nd100 = cpu as CpuND100;
            if (nd100 == null) return false;
            var regs = nd100.regs;
            if (regs == null) return false;

            if (variablesReference == DAP_ND100_LEVELS)
            {
                AddLevelVariables(regs, variables);
                return true;
            }

            if (variablesReference == DAP_ND100_STATUS_FLAGS)
            {
                AddStatusFlagVariables(regs, variables);
                return true;
            }

            if (variablesReference >= DAP_ND100_PIL_BASE && variablesReference <= DAP_ND100_PIL_END)
            {
                AddPilRegisterVariables(regs, variablesReference - DAP_ND100_PIL_BASE, variables);
                return true;
            }

            return false;
        }

        /// <summary>
        /// One line per terminal with the UART state that decides whether typed characters
        /// ever reach the CPU.
        /// </summary>
        /// <remarks>
        /// NDBusTerminal.Clock() only hands a queued character to the CPU when BOTH
        ///   - the receiver is not already holding one (receiver bit 3 clear), and
        ///   - the transmitter is ready (transmitter bit 3 set)
        /// so a non-zero queue length together with those two flags names the exact gate
        /// that is shut. Bit numbering is the hardware's: bit 0 = interrupt enabled,
        /// bit 2 = active (receiver only), bit 3 = ready for transfer.
        /// </remarks>
        private void AddTerminalVariables(List<Variable> variables)
        {
            var deviceList = systemBus.GetIODevices16();
            if (deviceList == null)
            {
                variables.Add(new Variable
                {
                    Name = "(no devices)",
                    Value = "the machine has no 16-bit IO device list",
                    Type = "string",
                    VariablesReference = 0
                });
                return;
            }

            int shown = 0;
            for (int i = 0; i < deviceList.Count; i++)
            {
                var term = deviceList[i] as RetroCore.Buses.NDBus.NDBusTerminal;
                if (term == null) continue;

                int rx = term.DiagReceiverStatus;
                int tx = term.DiagTransmitterStatus;
                int queued = term.DiagInputQueueLength;
                long queuedTotal = term.DiagKeysQueuedTotal;   // cumulative - see DiagKeysQueuedTotal

                bool rxHolding = (rx & 0x08) != 0;    // receiver already holds a character
                bool txReady = (tx & 0x08) != 0;      // transmitter can accept data

                // Say plainly what the state means, so nobody has to re-derive the gate.
                string verdict;
                if (queued == 0)
                    verdict = "queue empty";
                else if (rxHolding && !txReady)
                    verdict = "STUCK: receiver still holds a character AND transmitter not ready";
                else if (rxHolding)
                    verdict = "STUCK: receiver still holds a character the CPU has not read";
                else if (!txReady)
                    verdict = "STUCK: transmitter never became ready";
                else
                    verdict = "should be draining";

                variables.Add(new Variable
                {
                    Name = term.MemoryName,
                    Value = $"queued={queued} everQueued={queuedTotal} " +
                            $"rxStatus=0o{System.Convert.ToString(rx, 8)} " +
                            $"txStatus=0o{System.Convert.ToString(tx, 8)} " +
                            $"rxHolding={rxHolding} txReady={txReady} - {verdict}",
                    Type = "string",
                    VariablesReference = 0
                });
                shown++;
            }

            if (shown == 0)
            {
                variables.Add(new Variable
                {
                    Name = "(none)",
                    Value = "no NDBusTerminal devices are registered",
                    Type = "string",
                    VariablesReference = 0
                });
            }
        }

        /// <summary>
        /// One line per HDLC card with the state that decides whether a received frame reaches
        /// the CPU.
        /// </summary>
        /// <remarks>
        /// A frame reaches SINTRAN only when the receiver is on (receiver control bit 2), receive
        /// DMA is on (bit 3) and the card has an empty receive block from the list. When the list
        /// runs out the card sets "list empty" (receiver status bit 11), stops the receiver and asks
        /// for level 13 - but only if "DMA module interrupt enable" (receiver control bit 4) is set
        /// (DMAReceiver.SetRXDMAFlag). Bytes that arrive while the receiver is stopped wait in the
        /// TCP buffer, shown as tcpWaiting. Bit numbers are the ones in HDLC\Enums.cs (RTCBits,
        /// RTSBits). Added 2026-12-06 for BUGS.md "D100's HDLC line 2 goes silent".
        /// </remarks>
        private void AddHdlcVariables(List<Variable> variables)
        {
            var deviceList = systemBus.GetIODevices16();
            if (deviceList == null)
            {
                variables.Add(new Variable
                {
                    Name = "(no devices)",
                    Value = "the machine has no 16-bit IO device list",
                    Type = "string",
                    VariablesReference = 0
                });
                return;
            }

            int shown = 0;
            for (int i = 0; i < deviceList.Count; i++)
            {
                var hdlc = deviceList[i] as RetroCore.Buses.NDBus.NDBusHDLC;
                if (hdlc == null) continue;

                int rxCtl = hdlc.DiagReceiverControl;
                int rxSts = hdlc.DiagReceiverStatus;
                int txCtl = hdlc.DiagTransmitterControl;
                int txSts = hdlc.DiagTransmitterStatus;
                int waiting = hdlc.DiagTcpBytesWaiting;

                bool receiverOn = (rxCtl & (1 << 2)) != 0;   // RTCBits.EnableReceiver
                bool rxDmaOn = (rxCtl & (1 << 3)) != 0;      // RTCBits.EnableReceiverDMA
                bool dmaIrqEnabled = (rxCtl & (1 << 4)) != 0; // RTCBits.DMAModuleIE
                bool listEmpty = (rxSts & (1 << 11)) != 0;   // RTSBits.ListEmpty
                bool dmaRequest = (rxSts & (1 << 4)) != 0;   // RTSBits.DMAModuleRequest
                bool overrun = (rxSts & (1 << 15)) != 0;     // RTSBits.ReceiverOverrun

                // Say plainly what the state means, as the Terminals view does.
                string verdict;
                if (!receiverOn || !rxDmaOn)
                    verdict = waiting > 0 ? "STOPPED: receiver or receive DMA off, bytes waiting" : "receiver or receive DMA off";
                else if (listEmpty)
                    verdict = "STOPPED: receive list empty";
                else if (waiting > 0)
                    verdict = "receiving (bytes waiting)";
                else
                    verdict = "receiving, nothing waiting";
                if (dmaRequest && !dmaIrqEnabled)
                    verdict += "; DMA request set but its interrupt is not enabled";

                variables.Add(new Variable
                {
                    Name = hdlc.MemoryName,
                    Value = $"receiverOn={receiverOn} rxDmaOn={rxDmaOn} dmaIrqEnabled={dmaIrqEnabled} " +
                            $"listEmpty={listEmpty} dmaRequest={dmaRequest} overrun={overrun} " +
                            $"rxCtl=0o{System.Convert.ToString(rxCtl, 8)} rxSts=0o{System.Convert.ToString(rxSts, 8)} " +
                            $"txCtl=0o{System.Convert.ToString(txCtl, 8)} txSts=0o{System.Convert.ToString(txSts, 8)} " +
                            $"rxList=0o{System.Convert.ToString((long)hdlc.DiagRxListPointer, 8)}+{hdlc.DiagRxListOffset} " +
                            $"rxBlockKey={(hdlc.DiagRxBlockKey < 0 ? "none" : "0o" + System.Convert.ToString(hdlc.DiagRxBlockKey, 8))} " +
                            $"rxBlockBytes={hdlc.DiagRxBlockByteCount} tcpWaiting={waiting} " +
                            $"irqBits=0o{System.Convert.ToString(hdlc.DiagInterruptBits, 8)} " +
                            $"framesIn={hdlc.DiagFramesCompleted} framesDelivered={hdlc.DiagFramesDelivered} " +
                            $"badFcs={hdlc.DiagFramesBadFcs} noBuffer={hdlc.DiagFramesNoBuffer} " +
                            $"droppedInactive={hdlc.DiagDropsReceiverInactive}x/{hdlc.DiagBytesDroppedReceiverInactive}B " +
                            $"framesSent={hdlc.DiagFramesSent} sender={hdlc.DiagSenderState} " +
                            $"txList=0o{System.Convert.ToString((long)hdlc.DiagTxListPointer, 8)}+{hdlc.DiagTxListOffset} " +
                            $"txBlockKey={(hdlc.DiagTxBlockKey < 0 ? "none" : "0o" + System.Convert.ToString(hdlc.DiagTxBlockKey, 8))} - {verdict}",
                    Type = "string",
                    VariablesReference = 0
                });
                shown++;
            }

            if (shown == 0)
            {
                variables.Add(new Variable
                {
                    Name = "(none)",
                    Value = "no NDBusHDLC devices are registered",
                    Type = "string",
                    VariablesReference = 0
                });
            }
        }

        /// <summary>
        /// PIL, PVL and one expandable entry per program level.
        /// </summary>
        /// <remarks>
        /// Values are shown in OCTAL as well as hex: ND-100 documentation, SINTRAN listings and
        /// the symbol tables are all octal, so a hex-only debugger forces a conversion on every
        /// single lookup. nd100x prints "%06o" for the same reason.
        /// </remarks>
        private static void AddLevelVariables(Registers regs, List<Variable> variables)
        {
            variables.Add(new Variable
            {
                Name = "PIL",
                Value = $"{regs.PIL} (0o{System.Convert.ToString(regs.PIL, 8)})",
                Type = "integer",
                VariablesReference = 0
            });
            variables.Add(new Variable
            {
                Name = "PVL",
                Value = $"{regs.PVL} (0o{System.Convert.ToString(regs.PVL, 8)})",
                Type = "integer",
                VariablesReference = 0
            });

            for (int level = 0; level < 16; level++)
            {
                ushort p = regs.generalRegisters[level].P;
                ushort pcr = regs.PCR[level];

                // PCR decode, same as nd100x add_level_variables:
                //   bits 1-0 = protection ring
                //   bit 2    = sixteen-page-table mode; when set, PT and APT are 4-bit fields
                int ring = pcr & 0x03;
                int pt = 0, apt = 0;
                if ((pcr & (1 << 2)) != 0)
                {
                    pt = (pcr >> 11) & 0x0F;
                    apt = (pcr >> 7) & 0x0F;
                }

                // Mark the running level so it is obvious at a glance which bank is live.
                string marker = (level == regs.PIL) ? " <- CURRENT" : "";

                variables.Add(new Variable
                {
                    Name = $"Level {level:00}",
                    Value = $"P=0o{System.Convert.ToString(p, 8)} PCR=0x{pcr:X4} ring={ring} PT={pt} APT={apt}{marker}",
                    Type = "level",
                    VariablesReference = DAP_ND100_PIL_BASE + level
                });
            }
        }

        /// <summary>
        /// The full register bank of ONE program level, live, regardless of which level is
        /// currently executing. This is the part the generic Registers scope cannot do.
        /// </summary>
        private static void AddPilRegisterVariables(Registers regs, int level, List<Variable> variables)
        {
            if (level < 0 || level > 15) return;

            var gr = regs.generalRegisters[level];

            AddWord(variables, "P", gr.P, "Program counter for this level");
            AddWord(variables, "A", gr.A, "Accumulator");
            AddWord(variables, "D", gr.D, "D - extension of A for double precision");
            AddWord(variables, "T", gr.T, "Temporary / floating point exponent");
            AddWord(variables, "L", gr.L, "Link - subroutine return address");
            AddWord(variables, "X", gr.X, "Index register");
            AddWord(variables, "B", gr.B, "Base register");

            ushort pcr = regs.PCR[level];
            AddWord(variables, "PCR", pcr, "Page control register (ring / PT / APT)");

            // Per-level status flags: these live in the level's own STS, NOT in the
            // currently-active one, which is exactly why reading them through the generic
            // scope gives the wrong level's answer.
            variables.Add(new Variable
            {
                Name = "STS flags",
                Value = $"PTM={(gr.STS.PTM ? 1 : 0)} M={(gr.STS.M ? 1 : 0)} TG={(gr.STS.TG ? 1 : 0)}"
                    + $" K={(gr.STS.K ? 1 : 0)} Z={(gr.STS.Z ? 1 : 0)} O={(gr.STS.O ? 1 : 0)}"
                    + $" Q={(gr.STS.Q ? 1 : 0)} C={(gr.STS.C ? 1 : 0)}",
                Type = "flags",
                VariablesReference = 0
            });
        }

        /// <summary>
        /// The system half of STS broken out, plus the assembled 16-bit value.
        /// </summary>
        private static void AddStatusFlagVariables(Registers regs, List<Variable> variables)
        {
            variables.Add(new Variable
            {
                Name = "STS",
                Value = $"0x{regs.STS16:X4} (0o{System.Convert.ToString(regs.STS16, 8)})",
                Type = "word",
                VariablesReference = 0
            });

            AddBool(variables, "IONI", regs.IONI, "Interrupt system ON (bit 15)");
            AddBool(variables, "PONI", regs.PONI, "Memory management ON (bit 14)");
            AddBool(variables, "SEXI", regs.SEXI, "Extended 24-bit addressing (bit 13)");
            AddBool(variables, "N100", regs.N100, "ND-100 machine indicator (bit 12)");
        }

        private static void AddWord(List<Variable> variables, string name, ushort value, string description)
        {
            variables.Add(new Variable
            {
                Name = name,
                // Octal first - it is what every ND listing uses - hex second.
                Value = $"0o{System.Convert.ToString(value, 8)} (0x{value:X4})",
                Type = "word",
                VariablesReference = 0
            });
        }

        private static void AddBool(List<Variable> variables, string name, bool value, string description)
        {
            variables.Add(new Variable
            {
                Name = name,
                Value = value ? "1" : "0",
                Type = "boolean",
                VariablesReference = 0
            });
        }
    }
}
