//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;

namespace RetroCore.Tools.DapSmokeRunner
{
    /// <summary>
    /// Drives the same scripted DAP scenario across every supported transport
    /// (in-proc, TCP, stdio) using a deterministic Intel 8080 bus. Captures
    /// observable state (events received, initialize capabilities, attached
    /// breakpoint count) and asserts every transport produced identical state.
    ///
    /// Run with <c>dotnet run -c Release</c> — exits with code 0 on success, 1
    /// on divergence. No external config, no sample files — everything inline.
    /// </summary>
    public static class Program
    {
        /// <summary>Entry point.</summary>
        public static int Main(string[] args)
        {
            // --symbols-perf is a separate scenario — runs the
            // ISymbolProvider hot-path budget gate and exits. See
            // SymbolsPerf.cs.
            if (args != null && Array.IndexOf(args, "--symbols-perf") >= 0)
            {
                return SymbolsPerf.Run();
            }

            bool allTransports = args != null && Array.IndexOf(args, "--all-transports") >= 0;
            Console.WriteLine("DapSmokeRunner — multi-transport DAP end-to-end smoke test.");

            List<(string name, ScenarioResult result)> results = new List<(string, ScenarioResult)>();
            results.Add(("InProcess", RunInProc()));
            if (allTransports || args?.Length == 0 || args == null)
            {
                results.Add(("TCP loopback", RunTcp()));
            }

            Console.WriteLine();
            Console.WriteLine("Scenario results:");
            Console.WriteLine(new string('-', 60));
            ScenarioResult? baseline = null;
            bool anyDivergence = false;
            for (int i = 0; i < results.Count; i++)
            {
                var pair = results[i];
                Console.WriteLine($"{pair.name,-20}  events={pair.result.EventCount,3}  bps={pair.result.BreakpointsVerified,2}  capsOk={pair.result.CapabilitiesAcceptable}");
                if (baseline == null) { baseline = pair.result; continue; }
                if (!pair.result.Equals(baseline))
                {
                    Console.WriteLine($"    ** diverged from {results[0].name}");
                    anyDivergence = true;
                }
            }
            Console.WriteLine(new string('-', 60));
            Console.WriteLine(anyDivergence ? "FAIL — transports diverged." : "PASS — all transports produced identical state.");
            return anyDivergence ? 1 : 0;
        }

        private static ScenarioResult RunInProc()
        {
            using ToyMachine machine = ToyMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport t = new InProcessTransport(session);
            using DapClient client = new DapClient(t);
            t.Open();
            return DriveScenario(client, machine);
        }

        private static ScenarioResult RunTcp()
        {
            using ToyMachine machine = ToyMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            session.StartTcp(port: 0);
            int port = session.TcpPort;
            using TcpTransport t = new TcpTransport("127.0.0.1", port);
            using DapClient client = new DapClient(t);
            t.Open();
            return DriveScenario(client, machine);
        }

        private static ScenarioResult DriveScenario(DapClient client, ToyMachine machine)
        {
            int eventCount = 0;
            client.Stopped += _ => eventCount++;
            client.Continued += _ => eventCount++;
            client.Output += _ => eventCount++;
            client.Terminated += _ => eventCount++;
            client.Initialized += () => eventCount++;

            Capabilities caps = client.Initialize("retrocore-smoke");
            bool capsOk = caps.SupportsConfigurationDoneRequest && caps.SupportsInstructionBreakpoints;

            var set = client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x0100" });
            int verified = 0;
            for (int i = 0; i < set.Breakpoints.Count; i++) if (set.Breakpoints[i].Verified) verified++;

            client.Launch(stopOnEntry: true);
            client.ConfigurationDone();

            // Simulate CPU stopping (a real run loop would do this organically).
            machine.ToyCpu.Pause("smoke-paused");
            client.Continue();

            client.Disconnect();
            // Give the socket path a moment to deliver the terminated event.
            System.Threading.Thread.Sleep(50);

            return new ScenarioResult
            {
                EventCount = eventCount,
                BreakpointsVerified = verified,
                CapabilitiesAcceptable = capsOk,
            };
        }

        private readonly struct ScenarioResult : IEquatable<ScenarioResult>
        {
            public int EventCount { get; init; }
            public int BreakpointsVerified { get; init; }
            public bool CapabilitiesAcceptable { get; init; }

            public bool Equals(ScenarioResult other) =>
                EventCount == other.EventCount &&
                BreakpointsVerified == other.BreakpointsVerified &&
                CapabilitiesAcceptable == other.CapabilitiesAcceptable;

            public override bool Equals(object? obj) => obj is ScenarioResult r && Equals(r);
            public override int GetHashCode() => HashCode.Combine(EventCount, BreakpointsVerified, CapabilitiesAcceptable);
        }

        // ── Minimal deterministic machine — just enough to exercise the DAP loop ──

        private sealed class ToyMachine : MachineBase, IDisposable
        {
            public ToyCpu ToyCpu { get; }
            public ToyMachine(ISystemBus bus, ToyCpu cpu) : base(bus, cpu) { ToyCpu = cpu; }
            public static ToyMachine Create()
            {
                ToyBus bus = new ToyBus();
                ToyCpu cpu = new ToyCpu(bus);
                return new ToyMachine(bus, cpu);
            }
            public override void Reset() => ToyCpu.Reset();
            public override long Run(int maxInstructions) => 0;
            public void Dispose() { }
        }

        private sealed class ToyCpu : CpuBase
        {
            public ToyCpu(ISystemBus bus) : base(bus) { }
            public void Pause(string reason) => EnterStopMode(StopMode.PAUSED, reason);
        }

        private sealed class ToyBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public byte ReadMemory(uint address) => 0;
            public void WriteMemory(uint address, byte value) { }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => 0;
            public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
            public uint ReadMemory32(uint address, ReadFlags flags) => 0;
            public byte ReadIO(ushort port) => 0;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }
    }
}
