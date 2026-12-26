// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Observer delegate fired once per exception entry, after the new handler PC has
    /// been loaded from the vector table but before the first handler instruction is
    /// dispatched. Pure observation -- callbacks must not mutate <see cref="CpuState"/>
    /// or step the CPU. Reusable across unit tests, boot-diagnostic tooling and the
    /// debugger.
    /// </summary>
    /// <param name="pcAtEntry">
    /// The PC pushed onto the stack frame -- the address of the faulting / next
    /// instruction depending on exception class (bus/address errors use PPC,
    /// other exceptions use the current PC).
    /// </param>
    /// <param name="handlerPc">
    /// The new PC loaded from the vector table. <c>0xFFFFFFFF</c> when the
    /// vector entry is uninitialised RAM (a common boot-time symptom).
    /// </param>
    /// <param name="vectorNumber">
    /// 68K vector number (0..255). Common values:
    /// <list type="bullet">
    ///   <item><description><c>2</c> -- bus error</description></item>
    ///   <item><description><c>3</c> -- address error (odd PC)</description></item>
    ///   <item><description><c>4</c> -- illegal instruction</description></item>
    ///   <item><description><c>5</c> -- divide by zero</description></item>
    ///   <item><description><c>8</c> -- privilege violation</description></item>
    ///   <item><description><c>9</c> -- trace</description></item>
    ///   <item><description><c>24</c> -- spurious interrupt</description></item>
    ///   <item><description><c>25..31</c> -- autovectored IRQ1..IRQ7</description></item>
    ///   <item><description><c>32..47</c> -- <c>TRAP #0..#15</c></description></item>
    /// </list>
    /// See <see cref="TrapVector"/> for the full enumeration.
    /// </param>
    /// <param name="faultAddress">
    /// For bus / address error (vectors 2 and 3) and the 68030 PMMU MMU
    /// configuration error (vector 56): the VA that triggered the fault.
    /// <c>0</c> for all other exception classes.
    /// </param>
    /// <remarks>
    /// Attach via the public event on <see cref="MC68KCpu.ExceptionEntered"/>:
    /// the event's <c>add</c> / <c>remove</c> accessors forward to the underlying
    /// <see cref="CpuState.ExceptionEntered"/> delegate field. The Process* methods
    /// in <c>ExceptionHandling</c> null-check the field on the hot path, so the
    /// per-exception cost is one null comparison when no subscriber is attached.
    /// </remarks>
    /// <example>
    /// Trace every exception fired after VBR has moved off zero -- the canonical
    /// "find the first faulting instruction after early POST" pattern used during
    /// the Sun-3/60 boot investigation:
    /// <code>
    /// machine.M68K.ExceptionEntered += (pcAtEntry, handlerPc, vector, faultAddress) =>
    /// {
    ///     if (machine.M68K.State.VBR == 0) return;     // ignore early POST
    ///     Logger.Log(
    ///         $"EXC vec={vector} pc=0x{pcAtEntry:X8} handler=0x{handlerPc:X8} fault=0x{faultAddress:X8}",
    ///         Logger.LogLevel.Device);
    /// };
    /// </code>
    /// </example>
    /// <example>
    /// Unit-test assertion -- "this opcode raises exactly one address error
    /// targeting the supplied VA":
    /// <code>
    /// int callCount = 0;
    /// byte observedVector = 0;
    /// uint observedFault = 0;
    /// cpu.ExceptionEntered += (pc, handler, vec, fault) =>
    /// {
    ///     callCount++;
    ///     observedVector = vec;
    ///     observedFault  = fault;
    /// };
    ///
    /// cpu.ExecuteOneSafe();
    ///
    /// Assert.That(callCount,      Is.EqualTo(1));
    /// Assert.That(observedVector, Is.EqualTo((byte)TrapVector.AddressError));
    /// Assert.That(observedFault,  Is.EqualTo(0x12345u));
    /// </code>
    /// </example>
    /// <example>
    /// Count exceptions per vector across a run, then unsubscribe:
    /// <code>
    /// int[] counts = new int[256];
    /// Mc68KExceptionEnteredHandler tally = (_, _, vec, _) => counts[vec]++;
    /// cpu.ExceptionEntered += tally;
    /// try
    /// {
    ///     machine.Run(1_000_000);
    /// }
    /// finally
    /// {
    ///     cpu.ExceptionEntered -= tally;
    /// }
    /// </code>
    /// </example>
    public delegate void Mc68KExceptionEnteredHandler(
        uint pcAtEntry,
        uint handlerPc,
        byte vectorNumber,
        uint faultAddress);
}
