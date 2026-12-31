//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;
using RetroCore.Common;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.CPU.Base
{
    /// <summary>Lean abstract base for every CPU emulator in the RetroCoreLabs ecosystem.</summary>
    /// <remarks>
    /// <para><b>Design goals</b>:</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description><b>Zero hot-path overhead.</b> The execute loop (<c>ExecuteOne</c> / fetch / decode / dispatch) stays non-virtual on the concrete CPU class so the JIT can inline through and no vtable lookup happens inside the instruction loop.</description>
    ///   </item>
    ///   <item>
    ///     <description><b>Real inheritance.</b> Bus + logger + stop-mode + cycle count + IRQ latch live on this base so every concrete CPU inherits them; cross-CPU tooling (debugger, scheduler, UI) can target this type.</description>
    ///   </item>
    ///   <item>
    ///     <description><b>No debugger bloat.</b> The concrete <c>BreakpointManager</c> / <c>DisassemblyResult</c> / DAP bits live in <c>RetroCore.Debugger.Abstractions</c>. Only a minimal <see cref="IDebuggerHost"/> hook is exposed here so CPU.Base itself stays free of DAP / debugger dependencies.</description>
    ///   </item>
    ///   <item>
    ///     <description><b>Logging via the purpose-built hardware logger.</b> CPUs call <c>RetroCore.Common.Logger.Log(...)</c> directly — log calls are not marshalled through <c>Microsoft.Extensions.Logging</c> because hardware debug output has different requirements (address context, partial-line writes, CPU / Device / Machine / Opcodes levels, branch-predictable hot-path filter).</description>
    ///   </item>
    /// </list>
    /// </remarks>
    public abstract partial class CpuBase
    {
        // The bits of _watchers: who looks at every instruction.
        private const int WatchBreakpoints = 1 << 0;       // the debugger has a breakpoint
        private const int WatchRegisters = 1 << 1;         // a register watch is armed
        private const int WatchResume = 1 << 2;            // the next check lets a breakpoint pass
        private const int WatchTrace = 1 << 3;             // a tracer is switched on
        private const int WatchRecentAddresses = 1 << 4;   // a client may want to see what ran

        // 0 while nobody looks. Every instruction reads it and only DebuggerNeedsChanged writes it, so a
        // debugger that is attached and idle costs one test.
        private int _watchers;
        private readonly object _watchersLock = new object();
        private IDebuggerHost? _debugger;
        private ICallStackTracker? _callStack;
        private ICpuTracer? _tracer;
        private bool _tracingEnabled;

        /// <summary>System bus the CPU reads memory / IO through. Set in the derived constructor.</summary>
        public ISystemBus Bus { get; protected set; }

        /// <summary>Endian-ness the CPU uses for multi-byte accesses. Read at construction time from the concrete CPU's mandatory <see cref="CpuDescriptionAttribute"/> and pushed to <see cref="Bus"/>'s <c>SetEndian</c> — concrete CPUs declare endian once on the attribute, never as a property assignment.</summary>
        public Endian Endian { get; protected set; } = Endian.LittleEndian;

        /// <summary>
        /// Resolved <see cref="CpuDescriptionAttribute"/> metadata for this CPU.
        /// Non-null on production CPUs (CpuBaseEndianContractTests + the per-production-CPU
        /// regression tests enforce that contract); may be null when a test stub
        /// subclasses <see cref="CpuBase"/> without the attribute. Host UIs / debugger
        /// panels / doc generators that read <c>AddressBits</c>, <c>NumericPresentation</c>,
        /// <c>StackRegister</c>, etc. should null-check.
        /// </summary>
        public CpuDescriptionAttribute? Description { get; }

        /// <summary>Registers container that backs debugger / UI introspection. Derived CPUs assign this in the constructor.</summary>
        public RegistersBase? CpuRegisters { get; protected set; }

        /// <summary>
        /// Optional disassembler exposed for debugger introspection. Concrete
        /// CPUs that own a <see cref="DisassemblerBase"/> instance override
        /// this to return it (covariant strongly-typed return via <c>new</c>
        /// shadowing is fine; this base property exists so cross-CPU tooling
        /// — DAP <c>disassemble</c>, listing renderers — can fetch a
        /// disassembler without knowing the concrete CPU type. Default
        /// implementation returns <see langword="null"/> so CPUs without a
        /// disassembler keep working with the caller's fallback path.
        /// </summary>
        public virtual DisassemblerBase? DebuggerDisassembler => null;

        /// <summary>
        /// Cold-path debugger read — returns the byte the CPU would CURRENTLY see at the
        /// given LOGICAL address, for inspection surfaces only (DAP <c>readMemory</c>, the
        /// <c>disassemble</c> BYTES column, <c>mem.dump</c>). This is NEVER called on the
        /// execution / boot path, so an override cannot change emulation behaviour.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this is a separate method and a normal CPU read cannot be reused.</b>
        /// A debugger is a pure observer that reads memory <i>between</i> instructions; it
        /// must perturb nothing. The CPU's execution read path does three things a debugger
        /// must not do:</para>
        /// <list type="number">
        ///   <item><description><b>It throws on unmapped memory</b> (a CPU bus / address
        ///   fault). A memory dump sweeps arbitrary, frequently-unmapped ranges and must
        ///   return a sentinel, not raise an exception that aborts the whole request.</description></item>
        ///   <item><description><b>It mutates live CPU state</b> — e.g. the 68K execution
        ///   read writes the function-code register on every access.</description></item>
        ///   <item><description><b>It uses the HOT translation verb</b>, which on a real
        ///   remapping MMU updates the page-table referenced / modified bits and the
        ///   ATC / TLB. Setting "accessed / dirty" on a page merely by looking at it would
        ///   corrupt the very state the debugger is trying to observe.</description></item>
        /// </list>
        /// <para><b>Override contract.</b> The default implementation reads the flat
        /// <see cref="Bus"/>, so non-MMU CPUs (8080 / 6502 / Z80 / 6809 / 8086) are
        /// byte-for-byte unchanged. A CPU that installs an address translator overrides this
        /// to translate the logical address and read the physical bus, and MUST:</para>
        /// <list type="bullet">
        ///   <item><description>use the translator's <b>cold</b> verb
        ///   (<c>IAddressTranslator.TranslateAtContext</c> / <c>TestAddress</c>) — never the
        ///   hot <c>Translate</c> — so no ref / mod / ATC state changes;</description></item>
        ///   <item><description><b>never throw</b>: return the <c>0xFF</c> sentinel for an
        ///   unmapped or faulting address;</description></item>
        ///   <item><description>leave every live CPU register (including the function code)
        ///   untouched;</description></item>
        ///   <item><description>read in the CURRENT translation context (current privilege /
        ///   page table), matching the user's expectation of "what the CPU sees right now".</description></item>
        /// </list>
        /// <para>Reference override: <c>MC68KCpu.ReadByteForDebugger</c>. Symmetric write:
        /// <see cref="WriteByteForDebugger"/>.</para>
        /// </remarks>
        /// <param name="address">Logical (CPU-visible) address to read.</param>
        /// <returns>The byte at <paramref name="address"/>, or <c>0xFF</c> when the address is unmapped.</returns>
        // ReadFlags.Debugger makes the bus peek: a device answers with its PeekByte, so dumping a
        // status or interrupt-claim register does not change it. A plain ReadMemory here used to
        // read devices for real.
        public virtual byte ReadByteForDebugger(uint address) => Bus.ReadMemory(address, ReadFlags.Debugger);

        /// <summary>
        /// Reads one byte of an instruction for a disassembler: what a fetch at <paramref name="address"/> would
        /// see now, without any effect on the machine.
        /// </summary>
        /// <remarks>
        /// The same rules as <see cref="ReadByteForDebugger"/>, which it is unless the CPU overrides it. A CPU that
        /// translates fetches in another way than loads (RISC-V with mstatus.MPRV set) overrides it.
        /// </remarks>
        /// <param name="address">
        /// Logical (CPU-visible) address.
        /// </param>
        /// <returns>
        /// The byte, or <c>0xFF</c> when the address is unmapped.
        /// </returns>
        public virtual byte ReadCodeByteForDebugger(uint address) => ReadByteForDebugger(address);

        /// <summary>
        /// Two bytes read with <see cref="ReadCodeByteForDebugger"/>, put together in the CPU's byte order.
        /// </summary>
        /// <param name="address">
        /// Logical (CPU-visible) address of the first byte.
        /// </param>
        /// <returns>
        /// The 16-bit number.
        /// </returns>
        public ushort ReadCode16ForDebugger(uint address)
        {
            byte first = ReadCodeByteForDebugger(address);
            byte second = ReadCodeByteForDebugger(address + 1);
            return Endian == Endian.LittleEndian ? (ushort)((second << 8) | first) : (ushort)((first << 8) | second);
        }

        /// <summary>
        /// Four bytes read with <see cref="ReadCodeByteForDebugger"/>, put together in the CPU's byte order.
        /// </summary>
        /// <param name="address">
        /// Logical (CPU-visible) address of the first byte.
        /// </param>
        /// <returns>
        /// The 32-bit number.
        /// </returns>
        public uint ReadCode32ForDebugger(uint address)
        {
            uint first = ReadCode16ForDebugger(address);
            uint second = ReadCode16ForDebugger(address + 2);
            return Endian == Endian.LittleEndian ? (second << 16) | first : (first << 16) | second;
        }

        /// <summary>
        /// Reads a byte for the debugger at a PHYSICAL address, past the address translation that
        /// <see cref="ReadByteForDebugger"/> goes through (DAP <c>readMemory</c> with <c>phys:</c>).
        /// </summary>
        /// <remarks>
        /// The same rules as <see cref="ReadByteForDebugger"/>: it changes nothing and never throws. A
        /// processor that has not said how its physical memory is read answers false, so the debugger can
        /// refuse the request instead of showing a wrong byte.
        /// </remarks>
        /// <param name="address">The physical address.</param>
        /// <param name="value">The byte there; 0xFF where nothing answers.</param>
        /// <returns>True when this processor can show physical memory.</returns>
        public virtual bool TryReadPhysicalByteForDebugger(uint address, out byte value)
        {
            value = 0xFF;
            return false;
        }

        /// <summary>
        /// Cold-path debugger write — the write counterpart of
        /// <see cref="ReadByteForDebugger"/>. Stores <paramref name="value"/> at the given
        /// LOGICAL address for debugger edit surfaces (DAP <c>writeMemory</c>); NEVER called
        /// on the execution path.
        /// </summary>
        /// <remarks>
        /// Same override contract as <see cref="ReadByteForDebugger"/>: a translator CPU
        /// translates through the <b>cold</b> verb (no ref / mod / ATC mutation, no live
        /// register changes) and writes the resulting physical byte, and MUST <b>never
        /// throw</b> — a write to an unmapped address is silently dropped. The default writes
        /// the flat <see cref="Bus"/>, so non-MMU CPUs are byte-for-byte unchanged.
        /// </remarks>
        /// <param name="address">Logical (CPU-visible) address to write.</param>
        /// <param name="value">The byte to store.</param>
        public virtual void WriteByteForDebugger(uint address, byte value) => Bus.WriteMemory(address, value);

        /// <summary>
        /// Optional debugger hook. The host program keeps one attached to every machine, so this alone
        /// does not mean that somebody debugs: what the CPU does before each instruction follows from
        /// <see cref="IDebuggerHost.HasBreakpoints"/> and <see cref="IDebuggerHost.WantsRecentAddresses"/>
        /// (see <see cref="DebuggerNeedsChanged"/>).
        /// </summary>
        public IDebuggerHost? Debugger
        {
            get => _debugger;
            set
            {
                _debugger = value;
                DebuggerNeedsChanged();
            }
        }

        /// <summary>
        /// Optional symbol-resolution oracle. When non-null, the CPU's
        /// disassembler renders <c>$F800 ; SYSMAIN</c>-style annotations and
        /// the call-stack tracker captures function names for the frames it
        /// pushes. Machines attach a provider in their construction; tests
        /// can install a <c>MutableSymbolProvider</c> directly.
        /// </summary>
        /// <remarks>
        /// CpuBase does not own the provider — it merely holds the reference
        /// and forwards <see cref="AddSymbol(uint, string)"/> when the
        /// installed provider implements the mutable surface. Concrete
        /// providers (frozen / file-backed) reject the forward by virtue of
        /// not implementing the mutable interface.
        /// </remarks>
        public ISymbolProvider? SymbolProvider { get; set; }

        /// <summary>
        /// Optional call-stack tracker. Concrete CPUs invoke
        /// <see cref="ICallStackTracker.OnCall"/> and
        /// <see cref="ICallStackTracker.OnReturn"/> from their CALL- and
        /// RET-like instruction handlers; when null, the calls are gated by
        /// a single null-check per CALL / RET — zero overhead when no
        /// debugger is attached. <see cref="Reset"/> clears the tracker.
        /// </summary>
        public ICallStackTracker? CallStack
        {
            get => _callStack;
            set
            {
                _callStack = value;
                CallStackChanged();
            }
        }

        /// <summary>
        /// Convenience forward for the legacy <c>cpu.AddSymbol(address, name)</c> ergonomics.
        /// Forwards to a mutable-surface symbol provider if one is attached;
        /// throws <see cref="InvalidOperationException"/> otherwise so the
        /// caller knows a real provider was needed.
        /// </summary>
        /// <param name="address">Address to label.</param>
        /// <param name="name">Symbol name.</param>
        public void AddSymbol(uint address, string name) => AddSymbol(address, name, SymbolKind.Label);

        /// <summary>
        /// As <see cref="AddSymbol(uint, string)"/>, and says what the symbol is.
        /// </summary>
        /// <param name="address">Address of the symbol.</param>
        /// <param name="name">Symbol name.</param>
        /// <param name="kind">What the symbol is: a function, a variable, a label.</param>
        public void AddSymbol(uint address, string name, SymbolKind kind)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (SymbolProvider is IMutableSymbolProvider mutable)
            {
                mutable.Add(address, name, kind);
                return;
            }
            throw new InvalidOperationException(
                "AddSymbol requires a mutable symbol provider (e.g. MutableSymbolProvider). " +
                "The currently attached SymbolProvider is " +
                (SymbolProvider == null ? "null." : SymbolProvider.GetType().FullName + "."));
        }

        /// <summary>Current stop mode (running, paused, stopped by instruction, halted, etc.).</summary>
        public StopMode StopMode { get; protected set; } = StopMode.NONE;

        /// <summary>Human-readable reason captured the last time <see cref="StopMode"/> transitioned away from NONE.</summary>
        public string LastStopReason { get; protected set; } = "";

        /// <summary>PC address at which the most recent fault was observed (before any increment).</summary>
        public uint LastFaultingPC { get; protected set; }

        /// <summary>What the CPU is currently blocked on, if anything. Used by the debugger when step requests don't advance.</summary>
        public BlockingState BlockingState { get; protected set; } = BlockingState.None;

        /// <summary>Free-form description of the blocking condition (e.g., "MON 503 DVINST - waiting for terminal input").</summary>
        public string BlockingDescription { get; protected set; } = "";

        /// <summary>Monotonic count of instructions retired since the last <see cref="Reset"/>.</summary>
        public long TotalInstructionsExecuted { get; protected set; }

        /// <summary>Monotonic cycle counter. Derived CPUs update this from their ExecuteOne loop.</summary>
        public long TotalCycles { get; protected set; }

        /// <summary>Address mask applied to PC / memory addresses. Typically 0xFFFF / 0xFFFFFF / 0xFFFFFFFF.</summary>
        public uint AddressMask { get; protected set; } = 0xFFFFFFFFu;

        /// <summary>
        /// Attachable trace sink. When null, the CPU skips the tracer call entirely —
        /// zero overhead on the hot path. Combined with <see cref="TracingEnabled"/>
        /// so a stateful tracer can pause without being detached.
        /// </summary>
        public ICpuTracer? Tracer
        {
            get => _tracer;
            set
            {
                _tracer = value;
                DebuggerNeedsChanged();
            }
        }

        /// <summary>
        /// Switches <see cref="Tracer"/> on and off. Concrete CPUs read <see cref="TraceActive"/>.
        /// </summary>
        public bool TracingEnabled
        {
            get => _tracingEnabled;
            set
            {
                _tracingEnabled = value;
                DebuggerNeedsChanged();
            }
        }

        /// <summary>Single-check fast gate for hot-path trace branches.</summary>
        /// <remarks>
        /// <para>
        /// True while there is a <see cref="Tracer"/> and <see cref="TracingEnabled"/> is set: one field,
        /// worked out when either changes. Concrete CPUs cache this into a local once per instruction and use the
        /// local to skip both trace-event construction and the before / after <c>TraceInstruction</c> calls
        /// when tracing is disabled — so the full off-path cost is one field read, one AND, one predictable
        /// branch.
        /// </para>
        /// <para>Canonical use site in a CPU's execute loop:</para>
        /// <code>
        /// bool trace = TraceActive;
        /// CpuTraceEvent evt = default;
        /// if (trace) { evt = new CpuTraceEvent(pc, op, sz, fl, this); TraceInstruction(in evt, CpuTraceStage.BeforeExecution); }
        /// // ... dispatch instruction ...
        /// if (trace) TraceInstruction(in evt, CpuTraceStage.AfterExecution);
        /// </code>
        /// </remarks>
        public bool TraceActive
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (_watchers & WatchTrace) != 0;
        }

        /// <summary>
        /// True when <see cref="CheckBreakpointAndHaltIfHit"/> can stop the CPU at some address: a
        /// register watch is armed, or the attached debugger has a breakpoint
        /// (<see cref="IDebuggerHost.HasBreakpoints"/>).
        /// </summary>
        /// <remarks>
        /// A CPU that has a faster way to run several instructions leaves it while this is true. It may
        /// become true at any moment, from another thread, so it is read before each part that runs
        /// without <see cref="CheckBreakpointAndHaltIfHit"/>.
        /// </remarks>
        public bool BreakpointChecksArmed
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (_watchers & (WatchBreakpoints | WatchRegisters)) != 0;
        }

        /// <summary>
        /// Gets one line that tells the user why the CPU runs without generated code although it was switched on, or
        /// null. The hosts show it when a machine starts.
        /// </summary>
        public string? GeneratedCodeProblem { get; private set; }

        /// <summary>
        /// Keeps <see cref="GeneratedCodeProblem"/> and writes it to the log.
        /// </summary>
        /// <param name="problem">
        /// The line, or null when generated code is there or not wanted.
        /// </param>
        protected void SetGeneratedCodeProblem(string? problem)
        {
            GeneratedCodeProblem = problem;
            if (problem != null) RetroCore.Common.Logger.Log(problem, RetroCore.Common.Logger.LogLevel.Warning);
        }

        /// <summary>
        /// True when something outside the CPU looks at every instruction: breakpoints, a register
        /// watch, a trace, a client that wants the recent addresses, or the first instruction after a
        /// breakpoint stop. While it is false a CPU can leave out
        /// <see cref="CheckBreakpointAndHaltIfHit"/> and the trace calls.
        /// </summary>
        /// <remarks>
        /// One field, worked out when a need changes (<see cref="DebuggerNeedsChanged"/>), so a CPU pays
        /// one test for all of them. The call-stack reports are not among them: each CPU makes those
        /// from its call and return instructions.
        /// </remarks>
        protected bool IsObserved
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _watchers != 0;
        }

        /// <summary>
        /// True while nothing but the recent addresses is wanted: the CPU can go its fast way after
        /// <see cref="NoteRecentAddress"/>.
        /// </summary>
        protected bool WantsOnlyRecentAddresses
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _watchers == WatchRecentAddresses;
        }

        /// <summary>
        /// Move the next instruction to <paramref name="address"/>, given in the debugger's
        /// address space (<see cref="BreakpointAddress"/>): the DAP <c>goto</c> request.
        /// </summary>
        /// <remarks>
        /// The default sets <see cref="RegistersBase.PC"/>, right on every CPU with a flat
        /// program counter. A segmented CPU overrides it to turn the address back into an
        /// offset in the current code segment (the x86: EIP = address - CS base), and refuses
        /// an address the current code segment cannot reach rather than guessing a segment.
        /// </remarks>
        /// <param name="address">The target, as <see cref="BreakpointAddress"/> names code.</param>
        /// <param name="error">Why the move was refused; null on success.</param>
        /// <returns>True when the program counter was moved.</returns>
        public virtual bool TryGotoAddress(uint address, out string? error)
        {
            RegistersBase? regs = CpuRegisters;
            if (regs == null)
            {
                error = "the CPU has no registers";
                return false;
            }
            regs.PC = address;
            error = null;
            return true;
        }

        /// <summary>
        /// Sets the program counter to the start of a program that was just loaded.
        /// </summary>
        /// <remarks>
        /// The same as <see cref="TryGotoAddress"/>, with one check more: an address that is too big for the
        /// program counter is refused.
        /// </remarks>
        /// <param name="address">
        /// The start, as <see cref="BreakpointAddress"/> names code.
        /// </param>
        /// <param name="codeSegment">
        /// The code segment when the program file names one. Only the x86 uses it.
        /// </param>
        /// <param name="error">
        /// Why the start was refused; null on success.
        /// </param>
        /// <returns>
        /// True when the program counter was set.
        /// </returns>
        public virtual bool TryStartAddress(uint address, ushort? codeSegment, out string? error)
        {
            uint old = CpuRegisters?.PC ?? 0;
            if (!TryGotoAddress(address, out error)) return false;
            if (BreakpointAddress == address) return true;
            CpuRegisters!.PC = old;
            error = "the program counter does not reach that far";
            return false;
        }

        /// <summary>
        /// Tells a debugger of every byte of data the program reads or writes, by the address the program uses. For
        /// data breakpoints on logical addresses.
        /// </summary>
        /// <remarks>
        /// Instruction fetches are not reported, and neither are the debugger's own looks. A CPU overrides this; it
        /// must cost nothing while there is no handler. Called from the debugger's thread too.
        /// </remarks>
        /// <param name="handler">
        /// Told of each byte after its access, or null to end it.
        /// </param>
        /// <returns>
        /// False when the CPU cannot report them, as here.
        /// </returns>
        public virtual bool WatchLogicalAccesses(MemoryAccessedHandler? handler) => false;

        /// <summary>
        /// Tells a debugger of every byte of data the program reads or writes that the CPU's cache answers, by its
        /// physical address. For data breakpoints on physical addresses.
        /// </summary>
        /// <remarks>
        /// The bus tells of all other accesses, and is not told of these: a trace of it goes on showing only what
        /// passes over it. A CPU with a cache in front of its bus overrides this; it must cost nothing while there is
        /// no handler. Called from the debugger's thread too.
        /// </remarks>
        /// <param name="handler">
        /// Told of each byte after its access, or null to end it.
        /// </param>
        public virtual void WatchCachedAccesses(MemoryAccessedHandler? handler)
        {
        }

        /// <summary>
        /// The bus a CPU without address translation does its data accesses on: <see cref="Bus"/> itself, or while
        /// a debugger watches one that reports each byte.
        /// </summary>
        /// <remarks>
        /// For an override of <see cref="WatchLogicalAccesses"/>. The CPU keeps the result in a field of its own and
        /// goes on fetching its instructions from <see cref="Bus"/>. Both reach the same memory, so the field may be
        /// changed from the debugger's thread while an instruction runs.
        /// </remarks>
        /// <param name="handler">
        /// Told of each byte after its access, or null.
        /// </param>
        /// <returns>
        /// The bus for data.
        /// </returns>
        protected ISystemBus DataBusFor(MemoryAccessedHandler? handler)
            => handler == null ? Bus : new LogicalAccessBus(Bus, handler, AddressMask);

        /// <summary>
        /// Where "step over" stops when the next instruction calls a subroutine: the address of the
        /// instruction after the call, as <see cref="BreakpointAddress"/> names code.
        /// </summary>
        /// <remarks>
        /// The default knows no calls, so step over runs one instruction, as step in does. A CPU
        /// overrides it by looking at the next opcode with <see cref="ReadByteForDebugger"/>.
        /// </remarks>
        /// <param name="address">
        /// The address after the call; 0 when there is no call.
        /// </param>
        /// <returns>
        /// True when the next instruction is a call.
        /// </returns>
        public virtual bool TryGetStepOverTarget(out uint address)
        {
            address = 0;
            return false;
        }

        /// <summary>
        /// The stack pointer that calls and returns use now, for a CPU whose stack grows down.
        /// </summary>
        /// <remarks>
        /// With it a debugger knows whether a subroutine has been left, however the program left it:
        /// the stack pointer is then above the place of its return address. The default is a CPU
        /// without such a stack.
        /// </remarks>
        /// <param name="address">
        /// The stack pointer; 0 when there is none.
        /// </param>
        /// <returns>
        /// True for a CPU with a stack that grows down.
        /// </returns>
        public virtual bool TryGetStackPointer(out uint address)
        {
            address = 0;
            return false;
        }

        /// <summary>
        /// Where "step out" stops, from the return address the call list holds.
        /// </summary>
        /// <remarks>
        /// The default is that address. A CPU overrides it when finding the right address takes a
        /// look at the program: done here it costs nothing while the program runs, done at each
        /// call it would slow the machine.
        /// </remarks>
        /// <param name="returnAddress">
        /// The return address reported with the call (<see cref="ICallStackTracker.OnCall"/>).
        /// </param>
        /// <returns>
        /// The address of the instruction the subroutine returns to.
        /// </returns>
        public virtual uint GetStepOutTarget(uint returnAddress) => returnAddress;

        /// <summary>
        /// The address of the next instruction as breakpoints name it: the value
        /// <see cref="CheckBreakpointAndHaltIfHit"/> hands to <see cref="IDebuggerHost.ShouldBreak"/>.
        /// </summary>
        /// <remarks>
        /// The default is <see cref="RegistersBase.PC"/>, which is the instruction address on
        /// every CPU with a flat program counter. A CPU whose program counter is an offset
        /// inside a segment overrides it: the x86 program counter is IP, the offset within CS,
        /// so the same IP value names a different instruction in every code segment, and the
        /// 16-bit IP cannot name an address above 64 KB at all. Only read once a debugger is
        /// attached, so it costs nothing in a run without one.
        /// </remarks>
        public virtual uint BreakpointAddress
        {
            get
            {
                RegistersBase? regs = CpuRegisters;
                return regs != null ? (uint)regs.PC : 0u;
            }
        }

        /// <summary>
        /// Create the architecture-specific <see cref="DisassemblyTracer"/> for this CPU.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The trace ring is a sink owned by <see cref="CpuBase"/>; the bound
        /// <see cref="Tracer"/> is what actually formats each line. A debugger host
        /// (the DAP server, a CLI, a test) calls this factory when the user enables
        /// tracing, assigns the result to <see cref="Tracer"/>, and clears it again on
        /// disable so the hot path stays free (<see cref="TraceActive"/> reads
        /// <see langword="false"/> the instant <see cref="Tracer"/> is null).
        /// </para>
        /// <para>
        /// The base returns <see langword="null"/> — a CPU with no concrete tracer simply
        /// produces an empty ring rather than a crash. Every concrete CPU in the
        /// <c>RetroCore.CPU.*</c> packages overrides this to return its own
        /// <see cref="DisassemblyTracer"/> subclass.
        /// </para>
        /// </remarks>
        /// <returns>
        /// A tracer bound to this CPU. The default is the shared
        /// <see cref="GenericDisassemblyTracer"/>, which traces the registers a CPU marks
        /// <see cref="Registers.RegisterAttribute.ShowInTrace"/>; never <see langword="null"/>.
        /// </returns>
        public virtual DisassemblyTracer CreateDisassemblyTracer()
        {
            GenericDisassemblyTracer tracer = new GenericDisassemblyTracer(this);
            SetTraceHeader(tracer.HeaderLine);
            return tracer;
        }

        /// <summary>
        /// Named delegate raised by <see cref="StopModeChanged"/> when the CPU's
        /// <see cref="StopMode"/> transitions. Passes the previous mode, the new mode,
        /// and the human-readable reason captured at the transition point. Named delegate
        /// (not <see cref="Action{T1,T2,T3}"/>) so subscribers and tracing tools see
        /// meaningful parameter names at the call site.
        /// </summary>
        public delegate void StopModeChangedHandler(StopMode oldMode, StopMode newMode, string reason);

        /// <summary>
        /// Raised whenever <see cref="StopMode"/> transitions — set by
        /// <see cref="EnterStopMode"/> (to a non-NONE value) or cleared by
        /// <see cref="ClearStopMode"/>. Attachable debuggers (DAP sessions, UI debuggers,
        /// perf dashboards) subscribe to observe breakpoint hits, halts, crashes, user
        /// pauses, and wait states without polling. Fires synchronously on the thread
        /// that triggered the transition, so handlers must be fast and non-blocking.
        /// </summary>
        public event StopModeChangedHandler? StopModeChanged;

        /// <summary>
        /// Construct the base. Derived CPUs pass their system bus in; the bus reference
        /// is never null after construction (callers must not pass null).
        /// </summary>
        /// <remarks>
        /// <para>The ctor reflects on the concrete CPU type for its mandatory
        /// <see cref="CpuDescriptionAttribute"/>, parses the endian string, sets
        /// <see cref="Endian"/>, and pushes the value to <paramref name="bus"/> via
        /// <see cref="ISystemBus.SetEndian"/>. Concrete CPUs therefore declare endian
        /// exactly once — on the attribute — and the bus is guaranteed to match the
        /// CPU after construction. No machine code needs to call <c>SetEndian</c>.</para>
        /// <para>Throws <see cref="InvalidOperationException"/> when the concrete type
        /// is missing the attribute or when the attribute's endian string can't be
        /// parsed. This makes silently-wrong endian (the class of bug that quietly
        /// fetched SPARC PROM bytes in little-endian word order) impossible.</para>
        /// </remarks>
        /// <param name="bus">
        /// The bus of the machine.
        /// </param>
        /// <param name="timings">
        /// The ways of counting clocks this CPU model has.
        /// </param>
        /// <param name="options">
        /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The options ask for a way of counting clocks that is not in <paramref name="timings"/>.
        /// </exception>
        protected unsafe CpuBase(ISystemBus bus, CpuTimings timings = CpuTimings.Fast, CpuOptions? options = null)
        {
            Timings = timings;
            Options = options ?? CpuOptions.Default;
            CheckTiming(Options.Timing);
            Bus = bus;
            _pcHistory = GC.AllocateUninitializedArray<uint>(PcHistoryCapacity, pinned: true);
            _pcHistoryFirst = (uint*)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_pcHistory));
            ClearRecentPcs();

            // Every concrete CPU that ships from the Nuget/RetroCore.CPU.*
            // packages declares [CpuDescription]; CpuBaseEndianContractTests +
            // a per-production-CPU regression test fixture verify that
            // contract. The base ctor itself stays permissive — test stubs
            // that subclass CpuBase without the attribute (and don't care
            // about bus endian) fall through to the LittleEndian default
            // rather than throwing at construction time.
            CpuDescriptionAttribute? desc =
                (CpuDescriptionAttribute?)Attribute.GetCustomAttribute(
                    GetType(), typeof(CpuDescriptionAttribute), inherit: true);
            Description = desc;
            Endian = desc != null ? ParseEndian(desc.Endian, GetType()) : Endian.LittleEndian;
            // Some legacy ctors (e.g. MC68KCpu's parameterless test-only
            // overload) deliberately pass null as the bus to instantiate
            // a CPU without a bound bus for tests that don't touch memory.
            // Skip the SetEndian push when the bus is null — the moment a
            // real bus is bound, the CPU's Endian property is still
            // available to consumers that want to forward it manually.
            if (bus != null)
            {
                bus.SetEndian(Endian);
            }
        }

        /// <summary>
        /// Parse the <see cref="CpuDescriptionAttribute.Endian"/> string into the
        /// canonical enum. Tolerates the historical short forms ("big", "little")
        /// and the modern full-enum names ("BigEndian", "LittleEndian"). Case-
        /// insensitive. Throws when the value can't be mapped — silently defaulting
        /// would re-introduce the bug class this attribute exists to prevent.
        /// </summary>
        private static Endian ParseEndian(string endianString, Type cpuType)
        {
            if (string.IsNullOrWhiteSpace(endianString))
            {
                throw new InvalidOperationException(
                    $"CPU type '{cpuType.FullName}' declares an empty [CpuDescription] Endian field.");
            }
            string normalised = endianString.Trim().ToLowerInvariant();
            switch (normalised)
            {
                case "little":
                case "littleendian":
                case "le":
                    return Endian.LittleEndian;
                case "big":
                case "bigendian":
                case "be":
                    return Endian.BigEndian;
                default:
                    throw new InvalidOperationException(
                        $"CPU type '{cpuType.FullName}' declares an unrecognised [CpuDescription] Endian value '{endianString}'. "
                        + $"Accepted: 'little' / 'big' / 'LittleEndian' / 'BigEndian' / 'le' / 'be'.");
            }
        }

        /// <summary>
        /// Hardware-reset the CPU to its power-on state. Derived CPUs override; base
        /// implementation clears counters and stop/blocking state.
        /// </summary>
        public virtual void Reset()
        {
            StopMode = StopMode.NONE;
            BlockingState = BlockingState.None;
            BlockingDescription = "";
            LastStopReason = "";
            LastFaultingPC = 0;
            _stoppedOnBreakpoint = false;
            _resumingFromBreakpoint = false;
            DebuggerNeedsChanged();
            TotalInstructionsExecuted = 0;
            TotalCycles = 0;
            CpuRegisters?.ClearAllIrqFlags();
        }

        /// <summary>
        /// Set when the last stop was a breakpoint, so that the next resume knows to run the
        /// instruction under it.
        /// </summary>
        private bool _stoppedOnBreakpoint;

        /// <summary>
        /// Set by <see cref="ClearStopMode"/> after a breakpoint stop: the first breakpoint
        /// check after the resume lets the instruction at <see cref="_breakpointStopPc"/> run.
        /// </summary>
        private bool _resumingFromBreakpoint;

        /// <summary>
        /// The PC the last breakpoint stop happened at.
        /// </summary>
        private uint _breakpointStopPc;

        /// <summary>How many instruction addresses <see cref="_pcHistory"/> keeps: as many as a byte can number, so that <see cref="_pcHistorySlot"/> wraps by itself.</summary>
        public const int PcHistoryCapacity = 256;

        /// <summary>
        /// Ring of the addresses (<see cref="BreakpointAddress"/>) of the last
        /// <see cref="PcHistoryCapacity"/> instructions that reached the breakpoint check,
        /// written only while a debugger is at work. Read with <see cref="CopyRecentPcs"/>.
        /// </summary>
        /// <remarks>
        /// A slot not written yet holds <see cref="NoAddress"/>. The array never moves, so
        /// <see cref="_pcHistoryFirst"/> can point into it.
        /// </remarks>
        private readonly uint[] _pcHistory;

        private readonly unsafe uint* _pcHistoryFirst;

        /// <summary>The slot of <see cref="_pcHistory"/> written last.</summary>
        private byte _pcHistorySlot;

        // Not a place where a program has an instruction: it would have to be one byte long and the last
        // of 4 GB. One there would be left out of the list, no more.
        private const uint NoAddress = uint.MaxValue;

        /// <summary>
        /// Per-instruction breakpoint check shared by every machine's Run loop.
        /// Returns <see langword="true"/> when the current PC has a verified
        /// breakpoint, after transitioning the CPU into <see cref="StopMode.PAUSED"/>.
        /// The machine's Run loop bails out on <see langword="true"/>, the
        /// DAP server's <c>StopModeChanged</c> handler then emits the <c>stopped</c>
        /// event with reason <c>breakpoint</c>.
        ///
        /// Costs one test of a field while nobody debugs, also with a debugger attached
        /// (<see cref="DebuggerNeedsChanged"/>), and one dictionary lookup per instruction while there
        /// are breakpoints.
        /// </summary>
        /// <returns><see langword="true"/> when a BP fired and the Run loop should return.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public bool CheckBreakpointAndHaltIfHit()
        {
            return _watchers != 0 && AskDebugger();
        }

        // What CheckBreakpointAndHaltIfHit does while a debugger is at work. Kept out of the run loops:
        // hardly any run needs it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool AskDebugger()
        {
            if (_watchers == WatchRecentAddresses)
            {
                NoteRecentAddress(BreakpointAddress);
                return false;
            }

            // Before the debugger is asked, so that register watches work without one.
            if (_registerWatchArmed && EvaluateRegisterWatches()) return true;

            // A breakpoint stops the CPU BEFORE the instruction at its address. Continue and
            // step resume at that same PC, so without this the check would stop there again
            // at once and the program could never move past a breakpoint. The first check
            // after resuming from a breakpoint lets that one instruction run, the way a
            // hardware debugger steps over the breakpoint it stopped on. The breakpoint stays
            // set and fires the next time execution reaches it. If the PC was changed while
            // stopped, the new PC is checked normally.
            bool resumed = _resumingFromBreakpoint;
            if (resumed)
            {
                _resumingFromBreakpoint = false;
                DebuggerNeedsChanged();
            }

            IDebuggerHost? dbg = _debugger;
            if (dbg == null || CpuRegisters == null) return false;
            // The address a breakpoint names. For most CPUs this is the program counter; a
            // segmented CPU (the x86) overrides BreakpointAddress to give the linear address
            // of CS:EIP.
            uint pc = BreakpointAddress;
            NoteRecentAddress(pc);
            if (resumed && pc == _breakpointStopPc) return false;
            // Left out while there is no breakpoint: only the recent addresses are wanted then.
            if ((_watchers & WatchBreakpoints) == 0) return false;
            if (!dbg.ShouldBreak(pc)) return false;
            _stoppedOnBreakpoint = true;
            _breakpointStopPc = pc;
            EnterStopMode(StopMode.PAUSED, "breakpoint at $" + pc.ToString("X4"));
            return true;
        }

        /// <summary>
        /// Puts the address of the instruction about to run in the recent-instruction history
        /// (<see cref="CopyRecentPcs"/>). <see cref="CheckBreakpointAndHaltIfHit"/> does this itself; a CPU
        /// that goes past that check calls this while <see cref="WantsOnlyRecentAddresses"/> is true.
        /// </summary>
        /// <remarks>
        /// A repeat of the same address (a REP string instruction checked once per repetition, a jump to
        /// itself, a step that did not move) is kept once.
        /// </remarks>
        /// <param name="address">
        /// The address, as <see cref="BreakpointAddress"/> gives it.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected unsafe void NoteRecentAddress(uint address)
        {
            // As short as it can be: with a client connected this is done for each instruction. A byte
            // cannot go past the PcHistoryCapacity (256) entries, so there is no bounds check, and it
            // wraps by itself.
            byte slot = _pcHistorySlot;
            if (_pcHistoryFirst[slot] == address) return;
            slot++;
            _pcHistorySlot = slot;
            _pcHistoryFirst[slot] = address;
        }

        /// <summary>
        /// Works out anew what has to be done before each instruction. The debugger calls it each time
        /// its answers to <see cref="IDebuggerHost.HasBreakpoints"/> or
        /// <see cref="IDebuggerHost.WantsRecentAddresses"/> change, after the change.
        /// </summary>
        /// <remarks>
        /// May be called from any thread while the CPU runs. The CPU sees the new answer at the next
        /// instruction it starts, so a breakpoint set in a running machine stops the next time its
        /// address is reached. The lock keeps two callers from leaving the older answer behind.
        /// </remarks>
        public void DebuggerNeedsChanged()
        {
            lock (_watchersLock)
            {
                int watchers = 0;
                if (_registerWatchArmed) watchers |= WatchRegisters;
                if (_resumingFromBreakpoint) watchers |= WatchResume;
                if (_tracer != null && _tracingEnabled) watchers |= WatchTrace;
                IDebuggerHost? debugger = _debugger;
                if (debugger != null)
                {
                    if (debugger.HasBreakpoints) watchers |= WatchBreakpoints;
                    if (debugger.WantsRecentAddresses) watchers |= WatchRecentAddresses;
                }
                _watchers = watchers;
            }
            WatchersChanged();
        }

        /// <summary>
        /// Called after what has to be done before each instruction (<see cref="IsObserved"/>) was worked out anew.
        /// A CPU that runs generated code tells it to leave.
        /// </summary>
        /// <remarks>
        /// May be called from any thread while the CPU runs, and by the constructor of this class.
        /// </remarks>
        protected virtual void WatchersChanged()
        {
        }

        /// <summary>
        /// Called when <see cref="CallStack"/> has changed, for a CPU that puts reporting call and return
        /// instructions in place of the ordinary ones.
        /// </summary>
        protected virtual void CallStackChanged()
        {
        }

        /// <summary>
        /// Copy the addresses of the most recent instructions, oldest first, into
        /// <paramref name="destination"/>. The newest entry is normally the current
        /// instruction, which has not run yet.
        /// </summary>
        /// <remarks>
        /// Filled by <see cref="CheckBreakpointAndHaltIfHit"/> while the debugger has a breakpoint or
        /// wants the addresses (<see cref="IDebuggerHost.WantsRecentAddresses"/>), one entry per
        /// instruction that reached the check, so it holds only addresses that really started an
        /// instruction. Used by
        /// <see cref="DisassemblyWindow"/> to show the code before the current line. A CPU
        /// whose run loop does not call <see cref="CheckBreakpointAndHaltIfHit"/> keeps it
        /// empty. Cold path; call it while the CPU is stopped.
        /// </remarks>
        /// <param name="destination">Where to copy; at most its length is copied (the newest ones).</param>
        /// <returns>The number of addresses copied.</returns>
        public int CopyRecentPcs(System.Span<uint> destination)
        {
            // Back from the newest one, to the end of what was written.
            int n = 0;
            while (n < destination.Length && n < PcHistoryCapacity && _pcHistory[(byte)(_pcHistorySlot - n)] != NoAddress)
            {
                n++;
            }

            for (int i = 0; i < n; i++)
            {
                destination[i] = _pcHistory[(byte)(_pcHistorySlot - n + 1 + i)];
            }
            return n;
        }

        /// <summary>Forget the recent-instruction history (see <see cref="CopyRecentPcs"/>).</summary>
        public void ClearRecentPcs()
        {
            System.Array.Fill(_pcHistory, NoAddress);
        }

        // ── Register watchpoints ────────────────────────────────────────────
        // Break when a CPU register changes, matches a value, or has a specific
        // bit flip — sampled at each instruction boundary by the shared
        // CheckBreakpointAndHaltIfHit seam above. The whole feature lives on
        // CpuBase so NO concrete CPU loop needs editing (base-classes-only).

        /// <summary>Backing storage for armed register watches. Slots [0.._registerWatchCount) are live.</summary>
        private RegisterWatch[] _registerWatches = System.Array.Empty<RegisterWatch>();

        /// <summary>Number of live entries in <see cref="_registerWatches"/>.</summary>
        private int _registerWatchCount;

        /// <summary>Cached "any watch armed" flag — the single bool the hot-path gate reads.</summary>
        private bool _registerWatchArmed;

        /// <summary>Monotonic id source so each armed watch gets a stable, unique hit id.</summary>
        private int _nextRegisterWatchId = 1;

        /// <summary>Reused buffer of hit ids filled by the most recent firing evaluation. Never null.</summary>
        private readonly List<int> _lastRegisterWatchHits = new List<int>(4);

        /// <summary>
        /// Ids of the register watches that fired at the most recent stop. The DAP server
        /// reads this to populate the <c>stopped</c> event's hit-breakpoint ids. Empty when
        /// the last stop was not a register watch.
        /// </summary>
        public IReadOnlyList<int> LastRegisterWatchHits => _lastRegisterWatchHits;

        /// <summary>
        /// Arm a register watch and return its assigned id. The watch's <c>Id</c> field is
        /// overwritten with the freshly allocated id; if the CPU has a register container the
        /// baseline value is primed immediately so the very first instruction after arming is
        /// evaluated against the value at arm time (no missed first-instruction change).
        /// </summary>
        /// <param name="watch">The watch to arm (its <see cref="RegisterWatch.Id"/> is assigned here).</param>
        /// <returns>
        /// The id assigned to the armed watch, or -1 when <paramref name="watch"/> carries no
        /// <see cref="RegisterWatch.Read"/> accessor and therefore cannot be sampled, or waits for a use
        /// of a register that this CPU does not report (<see cref="RegisterUseBit"/>).
        /// </returns>
        /// <remarks>
        /// A watch with a null <c>Read</c> is REJECTED here rather than stored. It used to be
        /// accepted: the priming step below skips a null accessor, so the unusable watch landed in
        /// the array and then threw a <see cref="NullReferenceException"/> out of
        /// <c>EvaluateRegisterWatches</c> on the next executed instruction -- i.e. inside the
        /// debugger's run loop, not at the call that caused it. The DAP server never hit this
        /// because it resolves the accessor with <c>RegistersBase.TryBuildLiveAccessor</c> first and
        /// rejects the request itself, but this method is public and cannot rely on that.
        /// </remarks>
        public int ArmRegisterWatch(in RegisterWatch watch)
        {
            // No accessor means nothing to sample. Refuse the watch instead of arming a live
            // per-instruction call through a null delegate.
            if (watch.Read == null) return -1;

            uint useBit = 0;
            if (watch.Access != RegisterWatchAccess.None)
            {
                useBit = RegisterUseBit(watch.RegisterName);
                if (useBit == 0) return -1;   // this CPU cannot tell
            }

            RegisterWatch w = watch;
            w.UseBit = useBit;
            w.Id = _nextRegisterWatchId++;
            if (w.Mask == 0UL)
            {
                // A zero mask would match nothing / never change — treat as "watch the
                // whole register" so callers that forget to set Mask still get sane behaviour.
                w.Mask = ulong.MaxValue;
            }

            // Prime the baseline now if we can read the register. Priming at arm time (rather
            // than on first evaluation) means a change on the very first executed instruction
            // is still caught. If no register container is attached yet, leave Primed=false and
            // let the first EvaluateRegisterWatches() capture the baseline.
            RegistersBase? regs = CpuRegisters;
            if (regs != null)
            {
                ulong current = w.Read(regs) & w.Mask;
                w.LastValue = current;
                w.Primed = true;
                if (w.Mode == RegisterWatchMode.ValueMatch)
                {
                    // Prime the edge tracker so an already-matching value at arm time does NOT
                    // immediately fire — only a fresh transition into the matching state fires.
                    w.WasMatched = EvaluateValueMatch(in w, current);
                }
            }

            // Grow the backing array by one slot (arming is rare — a debug-time action — so a
            // simple resize is fine; no pooling needed here).
            if (_registerWatchCount == _registerWatches.Length)
            {
                int newLen = _registerWatches.Length == 0 ? 4 : _registerWatches.Length * 2;
                RegisterWatch[] grown = new RegisterWatch[newLen];
                System.Array.Copy(_registerWatches, grown, _registerWatchCount);
                _registerWatches = grown;
            }
            _registerWatches[_registerWatchCount++] = w;
            RegisterWatchesChanged();
            return w.Id;
        }

        /// <summary>
        /// Remove the armed register watch with the given id.
        /// </summary>
        /// <param name="id">Id returned by <see cref="ArmRegisterWatch"/>.</param>
        /// <returns><see langword="true"/> when a watch with that id was found and removed.</returns>
        public bool RemoveRegisterWatch(int id)
        {
            for (int i = 0; i < _registerWatchCount; i++)
            {
                if (_registerWatches[i].Id == id)
                {
                    // Compact: shift the tail down one slot to keep the live range contiguous.
                    for (int j = i; j < _registerWatchCount - 1; j++)
                    {
                        _registerWatches[j] = _registerWatches[j + 1];
                    }
                    _registerWatches[--_registerWatchCount] = default;
                    RegisterWatchesChanged();
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Remove every armed register watch. The DAP server calls this before re-arming the
        /// full set on each <c>setDataBreakpoints</c> request.
        /// </summary>
        public void ClearRegisterWatches()
        {
            for (int i = 0; i < _registerWatchCount; i++)
            {
                _registerWatches[i] = default;
            }
            _registerWatchCount = 0;
            RegisterWatchesChanged();
        }

        /// <summary>
        /// Snapshot of the currently armed register watches, for the debugger's list surface.
        /// </summary>
        /// <returns>A newly allocated array of the live watches (empty when none are armed).</returns>
        public RegisterWatch[] GetArmedRegisterWatches()
        {
            if (_registerWatchCount == 0) return System.Array.Empty<RegisterWatch>();
            RegisterWatch[] result = new RegisterWatch[_registerWatchCount];
            System.Array.Copy(_registerWatches, result, _registerWatchCount);
            return result;
        }

        /// <summary>
        /// Evaluate every armed register watch against the current register state. NOT inlined —
        /// it is only reached when at least one watch is armed (gated by <c>_registerWatchArmed</c>
        /// in <see cref="CheckBreakpointAndHaltIfHit"/>), so keeping it out of line keeps the hot
        /// path tiny.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> when one or more watches fired, after transitioning to
        /// <see cref="StopMode.PAUSED"/> with reason <c>"register watch"</c> and filling
        /// <see cref="LastRegisterWatchHits"/>.
        /// </returns>
        private bool EvaluateRegisterWatches()
        {
            RegistersBase? regs = CpuRegisters;
            if (regs == null) return false;

            bool fired = false;
            _lastRegisterWatchHits.Clear();
            uint read = _registersRead;
            uint written = _registersWritten;
            _registersRead = 0;
            _registersWritten = 0;

            for (int i = 0; i < _registerWatchCount; i++)
            {
                // ref into the array so the in-place LastValue / WasMatched updates stick.
                ref RegisterWatch w = ref _registerWatches[i];
                if (w.Access != RegisterWatchAccess.None)
                {
                    if (((w.Access & RegisterWatchAccess.Read) != 0 && (read & w.UseBit) != 0)
                        || ((w.Access & RegisterWatchAccess.Write) != 0 && (written & w.UseBit) != 0))
                    {
                        _lastRegisterWatchHits.Add(w.Id);
                        fired = true;
                    }
                    continue;
                }

                ulong current = w.Read(regs) & w.Mask;

                if (!w.Primed)
                {
                    // First time we have seen this watch (CPU had no register container at
                    // arm time): capture the baseline without firing.
                    w.LastValue = current;
                    w.Primed = true;
                    if (w.Mode == RegisterWatchMode.ValueMatch)
                    {
                        w.WasMatched = EvaluateValueMatch(in w, current);
                    }
                    continue;
                }

                if (w.Mode == RegisterWatchMode.AnyChange)
                {
                    // Fire when the masked value differs from the previous masked value.
                    if (current != w.LastValue)
                    {
                        w.LastValue = current;
                        _lastRegisterWatchHits.Add(w.Id);
                        fired = true;
                    }
                }
                else // ValueMatch — fire only on the edge INTO the matching state.
                {
                    bool matched = EvaluateValueMatch(in w, current);
                    if (matched && !w.WasMatched)
                    {
                        _lastRegisterWatchHits.Add(w.Id);
                        fired = true;
                    }
                    w.WasMatched = matched;
                    w.LastValue = current;
                }
            }

            if (fired)
            {
                EnterStopMode(StopMode.PAUSED, "register watch");
                return true;
            }
            return false;
        }

        /// <summary>
        /// Apply a value-match watch's comparison: <paramref name="maskedCurrent"/> (already
        /// masked) against the watch's masked <see cref="RegisterWatch.Target"/> using its
        /// <see cref="RegisterWatch.Op"/>. Unsigned comparisons throughout.
        /// </summary>
        private static bool EvaluateValueMatch(in RegisterWatch w, ulong maskedCurrent)
        {
            ulong target = w.Target & w.Mask;
            switch (w.Op)
            {
                case RegisterWatchOp.Eq: return maskedCurrent == target;
                case RegisterWatchOp.Ne: return maskedCurrent != target;
                case RegisterWatchOp.Lt: return maskedCurrent < target;
                case RegisterWatchOp.Gt: return maskedCurrent > target;
                case RegisterWatchOp.Le: return maskedCurrent <= target;
                case RegisterWatchOp.Ge: return maskedCurrent >= target;
                default: return false;
            }
        }

        /// <summary>
        /// Transition the CPU into <paramref name="mode"/>. Both the mode and a human-readable
        /// reason are recorded; when <paramref name="mode"/> indicates a fault, the current
        /// PC (passed in by the caller) is also captured for the debugger. Raises
        /// <see cref="StopModeChanged"/> when the mode actually changed.
        /// </summary>
        public virtual void EnterStopMode(StopMode mode, string reason, uint faultingPc = 0)
        {
            StopMode oldMode = StopMode;
            StopMode = mode;
            LastStopReason = reason;
            if (faultingPc != 0)
            {
                LastFaultingPC = faultingPc;
            }
            if (oldMode != mode)
            {
                StopModeChanged?.Invoke(oldMode, mode, reason);
            }
        }

        /// <summary>
        /// Clear any stop-mode condition and resume runnable state. Raises
        /// <see cref="StopModeChanged"/> when transitioning out of a non-NONE mode.
        /// </summary>
        public virtual void ClearStopMode()
        {
            StopMode oldMode = StopMode;
            StopMode = StopMode.NONE;
            LastStopReason = "";

            // Resuming from a breakpoint stop: the next breakpoint check runs the instruction
            // the breakpoint stopped in front of (see CheckBreakpointAndHaltIfHit).
            if (_stoppedOnBreakpoint)
            {
                _stoppedOnBreakpoint = false;
                _resumingFromBreakpoint = true;
                DebuggerNeedsChanged();
            }
            if (oldMode != StopMode.NONE)
            {
                StopModeChanged?.Invoke(oldMode, StopMode.NONE, "");
            }
        }

        /// <summary>
        /// Lets the instruction at <see cref="BreakpointAddress"/> run once although a breakpoint is there.
        /// </summary>
        /// <remarks>
        /// For a debugger that lets the program go on from an address it has already shown the user, but did
        /// not reach through the breakpoint: after a step, or a program counter that was changed. After a
        /// stop on the breakpoint itself <see cref="ClearStopMode"/> does this.
        /// </remarks>
        public void PassBreakpointHere()
        {
            if (CpuRegisters == null) return;
            _stoppedOnBreakpoint = false;
            _breakpointStopPc = BreakpointAddress;
            _resumingFromBreakpoint = true;
            DebuggerNeedsChanged();
        }

        /// <summary>Record that the CPU is blocked on <paramref name="state"/>.</summary>
        public virtual void EnterBlockingState(BlockingState state, string description)
        {
            BlockingState = state;
            BlockingDescription = description;
        }

        /// <summary>Clear any blocking condition.</summary>
        public virtual void ClearBlockingState()
        {
            BlockingState = BlockingState.None;
            BlockingDescription = "";
        }

        /// <summary>
        /// Raise an IRQ of <paramref name="type"/> on the CPU's interrupt latch. Actual
        /// service happens when the concrete CPU's execute loop polls <see cref="RegistersBase.ReadIrqFlag"/>.
        /// </summary>
        public virtual void RaiseInterrupt(IrqType type)
        {
            CpuRegisters?.SetIrqFlag(type);
        }

        /// <summary>Clear a previously-raised IRQ of <paramref name="type"/>.</summary>
        public virtual void ClearInterrupt(IrqType type)
        {
            CpuRegisters?.ClearIrqFlag(type);
        }

        /// <summary>
        /// Increment the retired-instructions + cycles counters by the given amount.
        /// Concrete CPUs call this from their (non-virtual) ExecuteOne after dispatch.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void AccountInstruction(int cyclesConsumed)
        {
            TotalInstructionsExecuted++;
            TotalCycles += cyclesConsumed;
        }

        /// <summary>
        /// Add clock cycles that belong to an instruction that is not finished yet, without
        /// counting a retired instruction: one part of an instruction that runs over several
        /// ExecuteOne calls (an x86 REP string instruction stops between repetitions so an
        /// interrupt can be taken; its last part calls <see cref="AccountInstruction"/>).
        /// </summary>
        /// <param name="cyclesConsumed">Clock cycles of this part.</param>
        protected void AccountCycles(int cyclesConsumed)
        {
            TotalCycles += cyclesConsumed;
        }

        // ── CPU trace infrastructure ────────────────────────────────────────
        // Ring buffer + trace-file + header are owned by the base because every
        // concrete CPU inherits them — the attached ICpuTracer only produces the
        // formatted line; CpuBase routes it to all enabled sinks.
        //
        // Gating, in branch-predictable order (hot path first):
        //   fast path:  Tracer == null || !TracingEnabled                      → do nothing
        //   slow path:  any of {_ringBuffer != null, _traceFileWriter != null,
        //                       Logger.IsLogEnabled(Opcodes)} is true          → invoke tracer
        // ────────────────────────────────────────────────────────────────────

        private ExecutionTrace[]? _ringBuffer;
        private int _ringCapacity;
        private int _ringHead;
        private int _ringCount;

        private string _traceHeader = string.Empty;

        private StreamWriter? _traceFileWriter;
        private string? _traceFilePath;

        private uint? _tracePcFilter;

        private bool _traceFileRangeSet;
        private uint _traceFileFrom;
        private uint _traceFileTo;

        private readonly StringBuilder _traceOutputBuilder = new StringBuilder(256);

        /// <summary>Header line emitted ahead of the ring buffer dump — set per CPU to describe the column layout. Empty by default.</summary>
        public string TraceHeader => _traceHeader;

        /// <summary>True once <see cref="EnableTraceRingBuffer"/> has allocated the circular trace buffer.</summary>
        public bool TraceRingBufferEnabled => _ringBuffer != null;

        /// <summary>Current ring-buffer capacity, or 0 if the ring buffer is disabled.</summary>
        public int TraceRingBufferCapacity => _ringCapacity;

        /// <summary>
        /// Optional program-counter filter for tracing. When non-null, only the
        /// instruction fetched at this exact PC is traced — every other instruction is
        /// skipped before the bound <see cref="ICpuTracer"/> is invoked, so the filter
        /// applies uniformly to all sinks (Opcodes logger, trace file, and ring buffer).
        /// Null (the default) traces every instruction. Set to null to clear the filter.
        /// <para>Zero cost on the hot path when null — a single branch-predicted
        /// <see cref="System.Nullable{T}.HasValue"/> check in <see cref="TraceInstruction"/>.</para>
        /// </summary>
        public uint? TracePcFilter
        {
            get => _tracePcFilter;
            set => _tracePcFilter = value;
        }

        /// <summary>
        /// Gets or sets the machine's bus trace order counter. When set, each entry written to
        /// the trace ring takes the next number from it, the same counter every bus trace of the
        /// machine numbers its records from (section 3.7 of the bus tracing design), so a merged
        /// dump shows "instruction, then port write, then interrupt" in the real order. The
        /// machine sets it; null leaves <see cref="ExecutionTrace.Order"/> at 0.
        /// </summary>
        public RetroCore.Abstractions.Diagnostics.BusTraceOrder? TraceOrder { get; set; }

        /// <summary>
        /// Gets or sets what stamps each entry of the trace ring with a time, the same clock the
        /// machine's bus traces use, so instructions and bus records in one dump are on one time.
        /// The machine sets it; null stamps this CPU's own cycle count.
        /// </summary>
        public RetroCore.Abstractions.Diagnostics.BusTraceClock? TraceClock { get; set; }

        /// <summary>True once <see cref="EnableTraceFile"/> has opened a writer.</summary>
        public bool TraceFileEnabled => _traceFileWriter != null;

        /// <summary>Path of the currently-open trace file, or null if no file is open.</summary>
        public string? TraceFilePath => _traceFilePath;

        /// <summary>
        /// Handler for the per-line streaming trace sink.
        /// </summary>
        /// <param name="line">
        /// The fully formatted trace line for one retired instruction.
        /// </param>
        public delegate void TraceLineHandler(string line);

        /// <summary>
        /// Raised once per retired instruction with the formatted trace line, while a
        /// tracer is bound and <see cref="TracingEnabled"/> is set.
        /// </summary>
        /// <remarks>
        /// The unified streaming sink for the whole trace system — the same line that is
        /// written to the ring buffer, the trace file, and the Opcodes logger. Boot
        /// diagnostics and trace-capture tests subscribe here instead of polling the ring.
        /// Fires on the CPU thread inside the execute loop, so handlers must be fast.
        /// </remarks>
        public event TraceLineHandler? OnTraceLine;

        /// <summary>
        /// True when any trace sink is active (ring buffer, file, Opcodes log level, or a
        /// <see cref="OnTraceLine"/> subscriber).
        /// Exposed for concrete CPUs that want to skip expensive pre-state capture when
        /// no sink will consume it.
        /// </summary>
        public bool IsAnyTraceOutputEnabled
            => _ringBuffer != null || _traceFileWriter != null || OnTraceLine != null || Logger.IsLogEnabled(Logger.LogLevel.Opcodes);

        /// <summary>
        /// Set the header line emitted ahead of the ring-buffer dump and written once to a
        /// trace file when it is opened. Typically describes the column layout produced by
        /// the bound <see cref="ICpuTracer"/> for this specific CPU (each architecture has
        /// its own register set).
        /// </summary>
        public void SetTraceHeader(string header)
        {
            _traceHeader = header ?? string.Empty;
        }

        /// <summary>
        /// Allocate a ring buffer of <paramref name="capacity"/> most-recent trace entries.
        /// Replaces any existing buffer. Pass 0 or less to disable (equivalent to
        /// <see cref="DisableTraceRingBuffer"/>).
        /// </summary>
        public void EnableTraceRingBuffer(int capacity)
        {
            if (capacity <= 0)
            {
                DisableTraceRingBuffer();
                return;
            }
            _ringBuffer = new ExecutionTrace[capacity];
            _ringCapacity = capacity;
            _ringHead = 0;
            _ringCount = 0;
        }

        /// <summary>Release the ring buffer and stop collecting entries.</summary>
        public void DisableTraceRingBuffer()
        {
            _ringBuffer = null;
            _ringCapacity = 0;
            _ringHead = 0;
            _ringCount = 0;
        }

        /// <summary>
        /// Open a continuous trace file at <paramref name="path"/>. If
        /// <paramref name="append"/> is false the file is truncated. Writes the current
        /// <see cref="TraceHeader"/> (if any) as the first line. Auto-flush is enabled so
        /// lines appear immediately even if the emulator crashes.
        /// </summary>
        public void EnableTraceFile(string path, bool append = false)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            DisableTraceFile();
            StreamWriter writer = new StreamWriter(path, append) { AutoFlush = true };
            if (!string.IsNullOrEmpty(_traceHeader))
            {
                writer.WriteLine(_traceHeader);
            }
            _traceFileWriter = writer;
            _traceFilePath = path;
        }

        /// <summary>
        /// Keeps the trace file to the instructions fetched from one address range. Only the file is
        /// kept to it; the ring buffer, the Opcodes log and <see cref="OnTraceLine"/> are not touched.
        /// </summary>
        /// <remarks>
        /// Settable before or after the file is opened; it stays set when the file is closed. A trace of
        /// a whole program can be many gigabytes, and the question is mostly about one routine.
        /// </remarks>
        /// <param name="from">The first address of the range, or null to write every instruction again.</param>
        /// <param name="to">
        /// The address after the last one of the range, or null to write every instruction again. A value
        /// that is not above <paramref name="from"/> also means every instruction.
        /// </param>
        public void SetTraceFileRange(uint? from, uint? to)
        {
            _traceFileRangeSet = from.HasValue && to.HasValue && to.Value > from.Value;
            _traceFileFrom = _traceFileRangeSet ? from!.Value : 0;
            _traceFileTo = _traceFileRangeSet ? to!.Value : 0;
        }

        /// <summary>Close and release the continuous trace file if one is open.</summary>
        public void DisableTraceFile()
        {
            if (_traceFileWriter != null)
            {
                _traceFileWriter.Flush();
                _traceFileWriter.Dispose();
                _traceFileWriter = null;
            }
            _traceFilePath = null;
        }

        /// <summary>
        /// Dump the header and up to <paramref name="maxEntries"/> most-recent ring-buffer
        /// entries to <see cref="Logger.Dbg"/>. Pass 0 to dump all retained entries.
        /// No-op if the ring buffer is disabled or empty.
        /// </summary>
        public void PrintTraceRingBuffer(int maxEntries = 0)
        {
            ExecutionTrace[]? buf = _ringBuffer;
            if (buf == null || _ringCount == 0)
            {
                Logger.Dbg("No CPU traces collected");
                return;
            }

            Logger.Dbg($"Ring buffer capacity = {_ringCapacity}, entries retained = {_ringCount}, total instructions executed = {TotalInstructionsExecuted}");
            if (!string.IsNullOrEmpty(_traceHeader))
            {
                Logger.Dbg(_traceHeader);
            }

            int count = _ringCount;
            if (maxEntries > 0 && maxEntries < count) count = maxEntries;

            int start = (_ringHead - count + _ringCapacity) % _ringCapacity;
            for (int i = 0; i < count; i++)
            {
                int slot = (start + i) % _ringCapacity;
                ExecutionTrace? entry = buf[slot];
                if (entry != null) Logger.Dbg(entry.Text);
            }
        }

        /// <summary>
        /// Oldest-first snapshot of up to <paramref name="maxEntries"/> ring-buffer
        /// entries — the structured counterpart to <see cref="PrintTraceRingBuffer"/>.
        /// Pass 0 to snapshot every retained entry. Returns an empty list when the
        /// ring buffer is disabled or empty. This is a cold diagnostic path
        /// (debugger / DAP client invocation) — allocates a new list on each call.
        /// </summary>
        public IReadOnlyList<ExecutionTrace> GetTraceRingSnapshot(int maxEntries = 0)
        {
            ExecutionTrace[]? buf = _ringBuffer;
            if (buf == null || _ringCount == 0) return Array.Empty<ExecutionTrace>();

            int count = _ringCount;
            if (maxEntries > 0 && maxEntries < count) count = maxEntries;

            List<ExecutionTrace> result = new List<ExecutionTrace>(count);
            int start = (_ringHead - count + _ringCapacity) % _ringCapacity;
            for (int i = 0; i < count; i++)
            {
                int slot = (start + i) % _ringCapacity;
                ExecutionTrace? entry = buf[slot];
                if (entry != null) result.Add(entry);
            }
            return result;
        }

        /// <summary>
        /// Invoke the bound <see cref="ICpuTracer"/> for the current instruction at the
        /// given <paramref name="stage"/>. Concrete CPUs call this from their ExecuteOne
        /// — once with <see cref="CpuTraceStage.BeforeExecution"/> immediately before the
        /// dispatch call, once with <see cref="CpuTraceStage.AfterExecution"/> immediately
        /// after. On the After call, if the tracer leaves a non-empty formatted line in
        /// the output buffer, the line is routed to the ring buffer, the trace file, and
        /// (when enabled) the Opcodes-level logger.
        ///
        /// <para><b>Fast path.</b> Prefer checking <see cref="TraceActive"/> at the CPU
        /// call site and skipping trace-event construction entirely when tracing is off
        /// — see the code sample on <see cref="TraceActive"/>. Callers that always
        /// construct the event pay a small stack cost but the tracer body itself is
        /// branch-predictable and inlined; the expensive After-stage emission is moved
        /// into a non-inlined helper so the hot body stays compact.</para>
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void TraceInstruction(in CpuTraceEvent evt, CpuTraceStage stage)
        {
            ICpuTracer? t = Tracer;
            if (t == null || !TracingEnabled) return;

            // PC filter: when set, trace only the instruction fetched at that exact PC.
            // Gated here (before invoking the tracer) so the filter applies to every
            // sink and we also skip the tracer's formatting cost for non-matching PCs.
            // evt.Pc is the fetch PC and is identical for the Before/After stages, so a
            // single check correctly suppresses both calls for a filtered instruction.
            if (_tracePcFilter.HasValue && evt.Pc != _tracePcFilter.Value) return;

            _traceOutputBuilder.Clear();
            t.Trace(in evt, stage, _traceOutputBuilder);

            if (stage != CpuTraceStage.AfterExecution) return;
            if (_traceOutputBuilder.Length == 0) return;

            EmitTraceLine(in evt);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void EmitTraceLine(in CpuTraceEvent evt)
        {
            string line = _traceOutputBuilder.ToString();

            OnTraceLine?.Invoke(line);

            if (Logger.IsLogEnabled(Logger.LogLevel.Opcodes))
            {
                Logger.Log(line, Logger.LogLevel.Opcodes);
            }

            StreamWriter? writer = _traceFileWriter;
            if (writer != null && (!_traceFileRangeSet || (evt.Pc >= _traceFileFrom && evt.Pc < _traceFileTo)))
            {
                writer.WriteLine(line);
            }

            ExecutionTrace[]? buf = _ringBuffer;
            if (buf != null)
            {
                ExecutionTrace? slot = buf[_ringHead];
                if (slot == null)
                {
                    slot = new ExecutionTrace();
                    buf[_ringHead] = slot;
                }
                slot.Pc = evt.Pc;
                slot.OpCode = evt.OpCode;
                slot.Text = line;
                // Populate the cheap mnemonic token for debugger-side filtering. This is
                // the cold ring-write path (tracing on only), so the per-entry disassembler
                // call is acceptable. Empty when the CPU exposes no disassembler.
                DisassemblerBase? dis = DebuggerDisassembler;
                slot.OpCodeName = dis != null ? dis.GetMnemonicOnly(evt.Pc) : string.Empty;
                // The number is taken when the entry is kept, so it sits between the bus records
                // made before and after this instruction retired.
                RetroCore.Abstractions.Diagnostics.BusTraceOrder? order = TraceOrder;
                slot.Order = order != null ? order.Next() : 0;
                RetroCore.Abstractions.Diagnostics.BusTraceClock? clock = TraceClock;
                slot.Cycles = clock != null ? (long)clock() : TotalCycles;
                _ringHead = (_ringHead + 1) % _ringCapacity;
                if (_ringCount < _ringCapacity) _ringCount++;
            }
        }

        // ── Speed limiter ──────────────────────────────────────────
        // Ported verbatim from Emulated.HW/Common/CPU/CpuBase.cs (legacy
        // RetroCore). Self-correcting cumulative-target throttle: tracks
        // ideal vs actual elapsed time, sleeps when ahead, skips sleep
        // when behind. See the legacy XML for the full algorithm
        // discussion. Concrete CPUs call DelayClockSpeedTicks(N) after
        // each batch of N executed cycles.

        /// <summary>Time per CPU clock tick in <see cref="System.Diagnostics.Stopwatch"/> ticks. Calculated as <c>(1 / ClockSpeed) × Stopwatch.Frequency</c>.</summary>
        private float _msPrClockTick;

        /// <summary>Backing field for <see cref="ClockSpeed"/>. Hz.</summary>
        private float _clockSpeed;

        /// <summary>Backing field for <see cref="SpeedFactor"/>. 1.0 = the rated clock.</summary>
        private double _speedFactor = 1.0;

        /// <summary>Turbo flag — when <see langword="true"/>, throttling is suspended without losing the configured <see cref="ClockSpeed"/> (devices keep running at the right hardware frequency).</summary>
        public bool TurboMode { get; set; } = false;

        /// <summary>
        /// Gets or sets a value indicating whether the program that runs the machine holds its speed,
        /// so this throttle must not.
        /// </summary>
        /// <value>
        /// <see langword="false"/> in a new CPU: the throttle holds the speed.
        /// </value>
        /// <remarks>
        /// Only one of the two may hold the speed. When both do, each by its own count, they work
        /// against each other: measured 2026-12-27 on the C128, the sound buffer stayed a third
        /// full and ran empty again and again. Separate from <see cref="TurboMode"/>, which says
        /// that nobody holds the speed.
        /// </remarks>
        public bool HostPaces { get; set; }

        /// <summary>
        /// Gets or sets how fast the throttle lets the CPU run, as a multiple of <see cref="ClockSpeed"/>.
        /// </summary>
        /// <value>
        /// 1.0 holds the rated clock, 2.0 twice as fast, 0.5 half. Values of zero or below are
        /// taken as 1.0.
        /// </value>
        /// <remarks>
        /// The user's speed setting (for example 150 %) reaches the CPU here. The clock the guest
        /// sees does not change: the CPU still counts the same cycles per instruction and devices
        /// still tick at their hardware rate per cycle. Only the wall-clock time each cycle is
        /// given changes, so the guest's own idea of time runs faster or slower against the real
        /// clock. <see cref="TurboMode"/> removes the limit altogether.
        /// </remarks>
        public double SpeedFactor
        {
            get { return _speedFactor; }
            set { _speedFactor = value > 0.0 ? value : 1.0; }
        }

        /// <summary>
        /// Gets or sets the target CPU clock speed in Hz (cycles per
        /// second). Setting it recomputes the per-cycle delay used by
        /// <see cref="DelayClockSpeedTicks"/>. Set to 0 to disable
        /// throttling (CPU runs at maximum host speed). Use
        /// <see cref="TurboMode"/> for a temporary turbo without losing
        /// the calibration.
        /// </summary>
        public float ClockSpeed
        {
            get { return _clockSpeed; }
            set
            {
                _clockSpeed = value;
                if (_clockSpeed == 0)
                {
                    _msPrClockTick = 0;
                }
                else
                {
                    _msPrClockTick = (1.0f / value) * System.Diagnostics.Stopwatch.Frequency;
                }
            }
        }

        /// <summary>High-resolution timer driving the throttle. Started on the first <see cref="DelayClockSpeedTicks"/> call and never restarted (cumulative timing).</summary>
        private readonly System.Diagnostics.Stopwatch _throttleStopwatch = new System.Diagnostics.Stopwatch();

        /// <summary>Cumulative ideal-execution-time target in Stopwatch ticks. Each batch adds <c>cycles × _msPrClockTick</c>; the throttle sleeps when actual elapsed lags behind.</summary>
        private long _nextTargetTicks = 0;

        /// <summary>
        /// Throttle execution to match <see cref="ClockSpeed"/>. Call after
        /// every batch of <paramref name="ticks"/> CPU cycles executed.
        /// Self-correcting cumulative algorithm: tracks ideal vs actual
        /// elapsed time, sleeps when ahead, skips sleep when behind.
        /// 100ms drift cap prevents pathological catch-up storms.
        /// Returns immediately when <see cref="ClockSpeed"/> is 0, or
        /// <see cref="TurboMode"/> or <see cref="HostPaces"/> is on.
        /// </summary>
        /// <param name="ticks">Number of CPU cycles executed in the most recent batch.</param>
        public void DelayClockSpeedTicks(int ticks)
        {
            if (_clockSpeed <= 0) return;
            if (TurboMode || HostPaces) return;

            if (!_throttleStopwatch.IsRunning)
            {
                _throttleStopwatch.Start();
                _nextTargetTicks = 0;
            }

            // The speed setting shortens or stretches the wall time each cycle is given.
            _nextTargetTicks += (long)(ticks * _msPrClockTick / _speedFactor);

            long remaining = _nextTargetTicks - _throttleStopwatch.ElapsedTicks;

            // Drift cap: if more than 100 ms behind, abandon the deficit
            // rather than try to "catch up" with rapid-fire execution.
            long maxDrift = System.Diagnostics.Stopwatch.Frequency / 10;
            if (remaining < -maxDrift)
            {
                _nextTargetTicks = _throttleStopwatch.ElapsedTicks;
                remaining = 0;
            }

            if (remaining > 0)
            {
                // Bulk Thread.Sleep for delays > 1 ms — releases CPU to
                // the OS scheduler. Subtract 1 ms to leave room for the
                // SpinWait precision phase below.
                if (remaining > System.Diagnostics.Stopwatch.Frequency / 1000)
                {
                    int sleepMs = (int)((remaining * 1000) / System.Diagnostics.Stopwatch.Frequency) - 1;
                    if (sleepMs > 0) System.Threading.Thread.Sleep(sleepMs);
                }

                // Adaptive spin for the final sub-millisecond accuracy.
                System.Threading.SpinWait spin = new System.Threading.SpinWait();
                while (_throttleStopwatch.ElapsedTicks < _nextTargetTicks)
                {
                    spin.SpinOnce();
                }
            }
        }
    }
}
