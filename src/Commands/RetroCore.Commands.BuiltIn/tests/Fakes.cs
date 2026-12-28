//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Scriptable <see cref="IDapRequestSink"/> for tests. Records every
    /// request that <see cref="DebugCommandModule"/> sends and returns whatever
    /// canned response the test arranged. If the test didn't stub a specific
    /// command, <see cref="Default"/> is used (success=true by default).
    /// </summary>
    internal sealed class FakeDapSink : IDapRequestSink
    {
        public readonly List<DapRequest> Requests = new List<DapRequest>();
        public readonly Dictionary<string, Func<DapRequest, DapResponse>> Handlers
            = new Dictionary<string, Func<DapRequest, DapResponse>>(StringComparer.Ordinal);

        public DapResponse Default { get; set; } = new DapResponse { Success = true };

        public event DapEventEmittedHandler? EventEmitted;
        public event DapReverseRequestEmittedHandler? ReverseRequestEmitted;

        public DapResponse SendRequest(DapRequest request)
        {
            Requests.Add(request);
            if (Handlers.TryGetValue(request.Command, out Func<DapRequest, DapResponse>? h))
            {
                DapResponse r = h(request);
                r.Command = request.Command;
                r.RequestSeq = request.Seq;
                return r;
            }
            return new DapResponse
            {
                Success = Default.Success,
                Message = Default.Message,
                Body = Default.Body,
                Command = request.Command,
                RequestSeq = request.Seq,
            };
        }

        public void DeliverReverseResponse(DapResponse response) { }

        public void RaiseEvent(DapEvent evt) { EventEmitted?.Invoke(evt); }
        public void RaiseReverseRequest(DapRequest req) { ReverseRequestEmitted?.Invoke(req); }

        public DapRequest? FirstFor(string command)
        {
            for (int i = 0; i < Requests.Count; i++) if (Requests[i].Command == command) return Requests[i];
            return null;
        }

        public int CountFor(string command)
        {
            int n = 0;
            for (int i = 0; i < Requests.Count; i++) if (Requests[i].Command == command) n++;
            return n;
        }
    }

    /// <summary>In-memory <see cref="IMachineCatalogue"/> for tests — mutate <see cref="Entries"/> directly.</summary>
    internal sealed class FakeCatalogue : IMachineCatalogue
    {
        private readonly List<MachineCatalogueEntry> _entries = new List<MachineCatalogueEntry>();

        public int RescanCount;

        public IReadOnlyList<MachineCatalogueEntry> Entries => _entries;
        public event CatalogueChanged? OnChanged;

        public void Add(MachineCatalogueEntry entry) { _entries.Add(entry); }

        public void Rescan()
        {
            RescanCount++;
            CatalogueChanged? h = OnChanged;
            if (h != null) h(this);
        }

        public MachineCatalogueEntry? FindById(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Id, id, StringComparison.OrdinalIgnoreCase)) return _entries[i];
            }
            return null;
        }

        public MachineCatalogueEntry? FindByDisplayName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].DisplayName, name, StringComparison.OrdinalIgnoreCase)) return _entries[i];
            }
            return null;
        }
    }

    /// <summary>Scriptable <see cref="IMachineSession"/> for tests — tracks attach/detach/switch calls.</summary>
    internal sealed class FakeSession : IMachineSession
    {
        private object? _current;
        private MachineCatalogueEntry? _currentEntry;

        public int AttachCount;
        public int DetachCount;
        public int SwitchCount;
        public Exception? AttachThrows;

        /// <summary>When non-null, <see cref="Attach"/> uses this object as the attached machine instead of <c>new object()</c>. Lets tests inject a specific fake machine (matrix / latch) so routing assertions work.</summary>
        public object? MachineToAttach;

        public object? Current => _current;
        public MachineCatalogueEntry? CurrentEntry => _currentEntry;
        public bool IsAttached => _current != null;

        public event MachineAttached? OnAttached;
        public event MachineDetached? OnDetached;

        public void Attach(MachineCatalogueEntry entry)
        {
            AttachCount++;
            if (AttachThrows != null) throw AttachThrows;
            if (_current != null) throw new InvalidOperationException("already attached");
            _current = MachineToAttach ?? new object();
            _currentEntry = entry;
            MachineAttached? h = OnAttached;
            if (h != null) h(_current, _currentEntry);
        }

        public void Detach()
        {
            DetachCount++;
            if (_current == null) return;
            object old = _current;
            MachineCatalogueEntry? oldEntry = _currentEntry;
            _current = null;
            _currentEntry = null;
            MachineDetached? h = OnDetached;
            if (h != null) h(old, oldEntry);
        }

        public void Switch(MachineCatalogueEntry entry)
        {
            SwitchCount++;
            object? old = _current;
            MachineCatalogueEntry? oldEntry = _currentEntry;
            _current = new object();
            _currentEntry = entry;

            if (old != null)
            {
                MachineDetached? dh = OnDetached;
                if (dh != null) dh(old, oldEntry);
            }
            MachineAttached? ah = OnAttached;
            if (ah != null) ah(_current, entry);
        }
    }

    /// <summary>
    /// Fake machine implementing <see cref="RetroCore.Abstractions.Iec.IIecTransportMachine"/>
    /// so the <c>machine.iec.mode</c> command can be exercised. <see cref="SupportsFastKernalTrap"/> is
    /// settable so a test can cover both the "supports both" and "bit-level only" machines.
    /// </summary>
    internal sealed class FakeIecTransportMachine : RetroCore.Abstractions.Iec.IIecTransportMachine
    {
        public bool SupportsFastKernalTrap { get; set; } = true;

        public RetroCore.Abstractions.Iec.IecTransportMode IecTransportMode { get; set; }
            = RetroCore.Abstractions.Iec.IecTransportMode.FastKernalTrap;
    }

    /// <summary>Recording <see cref="IDisplaySurface"/> for tests.</summary>
    internal sealed class FakeSurface : IDisplaySurface
    {
        private bool _open;

        public int OpenCount;
        public int CloseCount;
        public bool Availability = true;
        public Exception? OpenThrows;

        public bool IsAvailable => Availability;
        public bool IsOpen => _open;

        public event SurfaceOpened? OnOpened;
        public event SurfaceClosed? OnClosed;

        public void Open(object machine)
        {
            OpenCount++;
            if (OpenThrows != null) throw OpenThrows;
            _open = true;
            SurfaceOpened? h = OnOpened;
            if (h != null) h(this, machine);
        }

        public void Close()
        {
            CloseCount++;
            if (!_open) return;
            _open = false;
            SurfaceClosed? h = OnClosed;
            if (h != null) h(this);
        }
    }

    /// <summary>Context that records output from command handlers.</summary>
    internal sealed class RecordingContext : ICommandContext
    {
        public object? Host { get; set; }
        public RecordingSink Sink { get; } = new RecordingSink();
        public ICommandOutputSink Output => Sink;
        public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();
        public IServiceProvider Services { get; } = new NullServices();
        /// <summary>Whether the caller is the machine's thread. False: a console or window thread.</summary>
        public bool CallerIsMachineThread { get; set; } = true;
        public bool IsOnMachineThread => CallerIsMachineThread;
        public event ContextChanged? HostChanged;
        public void InvokeOnMachineThread(MachineThreadAction action)
        {
            bool before = CallerIsMachineThread;
            CallerIsMachineThread = true;
            try { action(); }
            finally { CallerIsMachineThread = before; }
            _ = HostChanged;
        }
        private sealed class NullServices : IServiceProvider { public object? GetService(Type serviceType) => null; }
    }

    internal sealed class RecordingSink : ICommandOutputSink
    {
        public readonly List<string> Lines = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public readonly List<ITableModel> Tables = new List<ITableModel>();

        public void WriteText(string text) { if (text != null) Lines.Add(text); }
        public void WriteLine(string line) { Lines.Add(line); }
        public void WriteError(string message) { Errors.Add(message); }
        public void WriteTable(ITableModel table) { Tables.Add(table); }
        public void WriteTree(ITreeModel tree) { }
        public void WriteProgress(IProgressModel progress) { }
    }

    /// <summary>Recording <see cref="IClipboardSource"/> for tests. Mutate <see cref="Text"/> to script the clipboard contents the next read returns.</summary>
    internal sealed class FakeClipboardSource : IClipboardSource
    {
        public string Text = string.Empty;
        public int GetCount;
        public int SetCount;

        public bool HasText => !string.IsNullOrEmpty(Text);

        public string GetText()
        {
            GetCount++;
            return Text ?? string.Empty;
        }

        public void SetText(string text)
        {
            SetCount++;
            Text = text ?? string.Empty;
        }
    }

    /// <summary>
    /// Recording matrix-keyboard machine for tests. Exposes BOTH
    /// <see cref="RetroCore.Machines.Base.IInputMachine"/> and
    /// <see cref="RetroCore.Machines.Base.IMatrixKeyboardMachine"/>
    /// so <c>MachineInputHelper.InjectLive</c> /
    /// <c>InjectBatch</c> route through <see cref="QueuedChars"/>. The
    /// <see cref="TextChars"/> / <see cref="KeyDowns"/> /
    /// <see cref="KeyUps"/> lists stay empty for this fake (matrix
    /// machines don't use the latch path) — present so the test can
    /// assert the CORRECT path was taken.
    /// </summary>
    internal sealed class FakeMatrixMachine
        : RetroCore.Machines.Base.IInputMachine,
          RetroCore.Machines.Base.IMatrixKeyboardMachine
    {
        public readonly List<char> QueuedChars = new List<char>();
        public readonly List<char> TextChars = new List<char>();
        public readonly List<RetroCore.Abstractions.Input.HostKey> KeyDowns
            = new List<RetroCore.Abstractions.Input.HostKey>();
        public readonly List<RetroCore.Abstractions.Input.HostKey> KeyUps
            = new List<RetroCore.Abstractions.Input.HostKey>();

        public void QueueChar(char c) => QueuedChars.Add(c);
        public void TextInput(char c) => TextChars.Add(c);
        public void KeyDown(RetroCore.Abstractions.Input.HostKey key) => KeyDowns.Add(key);
        public void KeyUp(RetroCore.Abstractions.Input.HostKey key) => KeyUps.Add(key);
    }

    /// <summary>
    /// Recording latch-keyboard machine for tests. Implements
    /// <see cref="RetroCore.Machines.Base.IInputMachine"/> only
    /// (no matrix) so <c>MachineInputHelper.InjectBatch</c> picks the
    /// drip-feed path and feeds through the supplied <c>PasteQueue</c>.
    /// </summary>
    internal sealed class FakeLatchMachine
        : RetroCore.Machines.Base.IInputMachine
    {
        public readonly List<char> TextChars = new List<char>();
        public readonly List<RetroCore.Abstractions.Input.HostKey> KeyDowns
            = new List<RetroCore.Abstractions.Input.HostKey>();
        public readonly List<RetroCore.Abstractions.Input.HostKey> KeyUps
            = new List<RetroCore.Abstractions.Input.HostKey>();

        public void TextInput(char c) => TextChars.Add(c);
        public void KeyDown(RetroCore.Abstractions.Input.HostKey key) => KeyDowns.Add(key);
        public void KeyUp(RetroCore.Abstractions.Input.HostKey key) => KeyUps.Add(key);
    }

    /// <summary>
    /// A <see cref="RetroCore.Machines.Base.MachineBase"/> with its own file loader
    /// and a matrix keyboard, for <c>machine.load</c> and <c>kb.load</c>. The loader takes
    /// <c>.prg</c>, throws on <c>.bad</c> (a file type it knows but a file it cannot use), and
    /// declines everything else. Every call to the loader is recorded, so a test can show that
    /// <c>kb.load</c> never asks it.
    /// </summary>
    internal class FakeLoaderMachine
        : RetroCore.Machines.Base.MachineBase,
          RetroCore.Machines.Base.IInputMachine,
          RetroCore.Machines.Base.IMatrixKeyboardMachine
    {
        public readonly List<string> LoaderCalls = new List<string>();
        public readonly List<string> Loaded = new List<string>();

        /// <summary>When set: the context that knows whether a load runs on the machine's thread.</summary>
        public RecordingContext? Context;
        public bool LoadedBesideTheMachine;
        public readonly List<char> QueuedChars = new List<char>();

        public FakeLoaderMachine() : this(new RetroCore.SystemBus.SystemBus())
        {
        }

        private FakeLoaderMachine(RetroCore.SystemBus.SystemBus bus) : base(bus, new IdleCpu(bus))
        {
        }

        public override bool TryLoadFile(string path)
        {
            LoaderCalls.Add(path);
            LoadedBesideTheMachine |= Context != null && !Context.IsOnMachineThread;
            if (path.EndsWith(".bad", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The file is for RV64, the machine is Rv32.");
            }
            if (!path.EndsWith(".prg", StringComparison.OrdinalIgnoreCase)) return false;
            Loaded.Add(path);
            return true;
        }

        public override long Run(int maxInstructions) => 0;

        public override void Reset()
        {
        }

        public void QueueChar(char c) => QueuedChars.Add(c);
        public void TextInput(char c) { }
        public void KeyDown(RetroCore.Abstractions.Input.HostKey key) { }
        public void KeyUp(RetroCore.Abstractions.Input.HostKey key) { }

        // Runs one traced "instruction" at pc through the CPU trace, as a real CPU's execute loop
        // does: a tracer that writes "PC=xxxx OP=yy" and the CPU's ring of 16 entries.
        public void TraceOneInstruction(uint pc, uint opCode)
        {
            IdleCpu cpu = (IdleCpu)Cpu;
            if (cpu.Tracer == null)
            {
                cpu.Tracer = new LineTracer();
                cpu.TracingEnabled = true;
                cpu.EnableTraceRingBuffer(16);
            }
            cpu.Pulse(pc, opCode);
        }

        private sealed class IdleCpu : RetroCore.CPU.Base.CpuBase
        {
            public IdleCpu(RetroCore.Abstractions.ISystemBus bus) : base(bus)
            {
            }

            public void Pulse(uint pc, uint opCode)
            {
                RetroCore.CPU.Base.CpuTraceEvent evt = new RetroCore.CPU.Base.CpuTraceEvent(
                    pc, opCode, instructionSize: 1, flags: RetroCore.Debugger.Abstractions.InstructionFlags.None, cpu: this);
                TraceInstruction(in evt, RetroCore.CPU.Base.CpuTraceStage.BeforeExecution);
                TraceInstruction(in evt, RetroCore.CPU.Base.CpuTraceStage.AfterExecution);
            }
        }

        private sealed class LineTracer : RetroCore.CPU.Base.ICpuTracer
        {
            public void Trace(in RetroCore.CPU.Base.CpuTraceEvent evt, RetroCore.CPU.Base.CpuTraceStage stage, System.Text.StringBuilder output)
            {
                if (stage == RetroCore.CPU.Base.CpuTraceStage.AfterExecution)
                {
                    output.Append("PC=").Append(evt.Pc.ToString("X4")).Append(" OP=").Append(evt.OpCode.ToString("X2"));
                }
            }
        }
    }
}
