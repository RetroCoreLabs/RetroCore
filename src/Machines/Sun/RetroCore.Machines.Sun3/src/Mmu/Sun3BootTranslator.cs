//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Devices;

namespace RetroCore.Machines.Sun3.Mmu
{
    /// <summary>
    /// Sun-3 boot-aware translator. Wraps <see cref="Sun3MMU"/> and adds the
    /// two architecture-level dispatch rules that the Sun-3 machine memory
    /// layer applied in the legacy <c>MachineSun3Memory.ReadMemory</c>
    /// (lines 2101-2135 + 2354-2358):
    /// </summary>
    /// <remarks>
    /// <para>The translator is always installed on the CPU
    /// (<c>cpu.State.Translator</c>); it never toggles between null and
    /// <see cref="Sun3MMU"/>. NOTBOOT transitions change the FC=6 dispatch
    /// inside <see cref="Translate"/>, not the translator identity. This is
    /// the "Option (a)" architecture from
    /// <c>src/docs/architecture/sun3-machine-port-briefing.md</c>: the FC=3
    /// control-space chip wrappers are reachable from the PROM in boot mode
    /// because every access flows through this translator, which routes
    /// FC=3 to its own <see cref="ControlSpace"/> memory bucket where the
    /// chip wrappers live exclusively (no overlap with RAM).</para>
    ///
    /// <para>Dispatch rules in order of precedence (mirror of
    /// <c>MachineSun3Memory.ReadControlSpace / WriteControlSpace</c> entry
    /// + the boot-mode bypass):</para>
    /// <list type="number">
    ///   <item><description><b>FC=3 (control space)</b> -- pa = va, space =
    ///   <see cref="ControlSpace"/>. The chip wrappers in that bucket use
    ///   the upper-4-bit decode to select register type (IDPROM, PGMAP,
    ///   SEGMAP, CONTEXT, ENABLE).</description></item>
    ///   <item><description><b>FC=6 supervisor (program-space) access +
    ///   NOTBOOT=0 (boot mode)</b> -- pa = PROM_BASE OR (va AND (PROM_SIZE-1)),
    ///   space = OBMEM. The PROM image is reachable at every supervisor
    ///   program-space address (instruction fetch AND data via MOVES with
    ///   SFC/DFC=6), matching how silicon ROM "boot bypass" gates the
    ///   address bus before the MMU sees it. See
    ///   <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs:2116</c> -- the
    ///   legacy gate uses only the function-code, not the access kind. The
    ///   PROM's POST checksum routine at PC=0x0FEFACA6 relies on this: it
    ///   sets SFC=6 and uses <c>MOVES.B (A5)+, D1</c> to read the PROM
    ///   image as data.</description></item>
    ///   <item><description><b>Otherwise</b> -- delegate to
    ///   <see cref="Sun3MMU.Translate"/>. Normal segmap/pagemap walk produces
    ///   pa + space (OBMEM, OBIO, VME_D16, VME_D32).</description></item>
    /// </list>
    ///
    /// <para>The same precedence applies to <see cref="TestAddress"/> and
    /// <see cref="TranslateAtContext"/> so debugger / PTEST inspection sees
    /// what the running program would see.</para>
    /// </remarks>
    public sealed class Sun3BootTranslator : IAddressTranslator, IProgramNumberSource
    {
        /// <summary>Custom space discriminator for FC=3 control-space accesses. Larger than the four <see cref="Sun3MemorySpace"/> values (0-3) so the bus configures one extra bucket.</summary>
        public const int ControlSpace = 4;

        private const int FcControlSpace = 3;
        private const int FcSupervisorProgram = 6;

        // Sun-3 BUSERR cause codes -- match MachineSun3Memory.cs:502-508 verbatim.
        private const byte BUSERR_INVALID = 0x80;
        private const byte BUSERR_PROTERR = 0x40;

        private readonly Sun3MMU _mmu;
        private readonly Sun3EnableRegister _enable;
        private readonly Sun3BusErrorRegister _busErr;
        private readonly Sun3MemoryErrorRegister _memErr;
        private readonly uint _promBase;
        private readonly uint _promMask;

        /// <summary>Construct the translator bound to the Sun-3 MMU, the Enable register (for the NOTBOOT bit), the BUSERR register (for fault-cause latching), and the PROM placement.</summary>
        /// <param name="mmu">The Sun-3 custom MMU. Owns segmap/pagemap state; receives all non-FC=3 / non-boot-bypass accesses.</param>
        /// <param name="enable">The Enable register chip wrapper. The translator reads its <see cref="Sun3EnableRegister.NotBoot"/> bit on every supervisor instruction fetch to decide whether to apply the PROM-bypass redirect.</param>
        /// <param name="busErr">The Sun-3 BUSERR register. Latched with <see cref="BUSERR_INVALID"/> on PageFault or <see cref="BUSERR_PROTERR"/> on SupervisorViolation / WriteToReadOnly before the translator returns <c>false</c>, so the PROM's bus-error handler reads the correct cause via FC=3 type 6. Mirrors legacy <c>MachineSun3Memory.cs:2236</c>.</param>
        /// <param name="memErr">The Sun-3 MEMERR register. The translator inspects its two public hot-path gate fields (<c>ParityCheckArmed</c>, <c>ParityTestArmed</c>) on every translated access; on a hit it forwards OBMEM RAM read / write events so the register can latch parity faults and raise IPL 7. Required for PROM POST 0xF0 ("Memory parity error test") -- mirrors legacy <c>MachineSun3Memory.cs:2261-2266</c> (read latch) and <c>2384-2385</c> (write gate).</param>
        /// <param name="promBase">Physical base address of the PROM region. Sun-3 uses <c>0x0FEF0000</c>. Also used as the upper bound for "OBMEM RAM" when gating parity injection (legacy gates on pa below _ramSize; PROM lives above RAM so pa below promBase is equivalent).</param>
        /// <param name="promSize">Size of the PROM image in bytes. Must be a power of two for the mask to work; Sun-3 PROM is 64 KB.</param>
        public Sun3BootTranslator(Sun3MMU mmu, Sun3EnableRegister enable, Sun3BusErrorRegister busErr, Sun3MemoryErrorRegister memErr, uint promBase, uint promSize)
        {
            _mmu = mmu;
            _enable = enable;
            _busErr = busErr;
            _memErr = memErr;
            _promBase = promBase;
            _promMask = promSize - 1;
        }

        /// <summary>The wrapped MMU. Exposed so the machine and tests can reach the segmap/pagemap helpers directly.</summary>
        public Sun3MMU Mmu => _mmu;

        /// <summary>The bound Enable register. Exposed for tests that want to inspect the boot gate without going through the bus.</summary>
        public Sun3EnableRegister Enable => _enable;

        /// <inheritdoc/>
        /// <remarks>
        /// The translator forwards <see cref="Sun3MMU.VirtualMemoryAccessed"/>
        /// to subscribers so the debugger watches the same surface regardless
        /// of which translator wrapper sits in front of the MMU.
        /// </remarks>
        public event MemoryAccessedHandler? VirtualMemoryAccessed
        {
            add { _mmu.VirtualMemoryAccessed += value; }
            remove { _mmu.VirtualMemoryAccessed -= value; }
        }

        /// <inheritdoc/>
        public uint HighestProgramNumber => _mmu.HighestProgramNumber;

        /// <inheritdoc/>
        public bool TryGetProgramNumber(out uint number) => _mmu.TryGetProgramNumber(out number);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            // Rule 1: FC=3 control-space dispatch -- bypass MMU, route to the
            // ControlSpace bucket where the FC=3 chip wrappers live.
            if (sideChannel == FcControlSpace)
            {
                physicalAddr = virtualAddr;
                space = ControlSpace;
                fault = TranslationFault.None;
                return true;
            }

            // Rule 2: boot-mode supervisor (NOTBOOT=0) FC=6 accesses ->
            // redirect to PROM in OBMEM. Mirrors MachineSun3Memory.cs:2116-2135
            // ("FC=6 + Boot state: Supervisor program fetches go straight to
            //  PROM ... pa = PROM_BASE | (VA & (PROM_SIZE-1))").
            //
            // The legacy gate at MachineSun3Memory.cs:2116 is:
            //   if (fc == CpuFunctionCode.SupervisorProgramSpace
            //       && (_enableReg & ENA_NOTBOOT) == 0) ...
            // -- NO instruction/data distinction. The PROM POST relies on this:
            // the checksum routine at PC=0x0FEFACA6 sets SFC=6 and uses
            // MOVES.B (A5)+, D1 to walk the PROM image as DATA with FC=6, so
            // FC=6 DATA reads must redirect to PROM the same way FC=6
            // instruction fetches do. Without this, the MOVES.B at VA=0
            // (A5 reset to 0 by SUBA.L A5,A5) falls through to the MMU which
            // has no mapping there and raises a bus error.
            if (sideChannel == FcSupervisorProgram && !_enable.NotBoot)
            {
                physicalAddr = _promBase | (virtualAddr & _promMask);
                space = (int)Sun3MemorySpace.OBMEM;
                fault = TranslationFault.None;
                return true;
            }

            // Rule 3: normal Sun-3 MMU translation.
            bool ok = _mmu.Translate(virtualAddr, kind, sideChannel,
                out physicalAddr, out space, out fault);
            if (!ok)
            {
                LatchBusErrorCause(fault);
                return false;
            }

            // Parity-error hook: when the PROM is running POST 0xF0 it arms
            // the MEMERR register, writes "bad parity" to a RAM byte, then
            // reads it back expecting INT_ACTIVE | lane bit to latch and IPL
            // 7 to fire. The single combined-gate test below is the entire
            // hot-path cost in the 99.99% case (both gates false) -- one
            // field load + branch-not-taken.
            if (_memErr.ParityCheckArmed | _memErr.ParityTestArmed)
                CheckObmemParity(virtualAddr, physicalAddr, space, kind);

            return true;
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            // Same precedence as Translate, only the context-override path
            // differs in that the MMU walker doesn't update ref/mod bits.
            if (sideChannel == FcControlSpace)
            {
                physicalAddr = virtualAddr;
                space = ControlSpace;
                fault = TranslationFault.None;
                return true;
            }

            if (sideChannel == FcSupervisorProgram && !_enable.NotBoot)
            {
                physicalAddr = _promBase | (virtualAddr & _promMask);
                space = (int)Sun3MemorySpace.OBMEM;
                fault = TranslationFault.None;
                return true;
            }

            bool ok = _mmu.TranslateAtContext(virtualAddr, kind, sideChannel, contextOverride,
                out physicalAddr, out space, out fault);
            if (!ok)
                LatchBusErrorCause(fault);
            return ok;
        }

        /// <inheritdoc/>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            if (sideChannel == FcControlSpace)
            {
                physicalAddr = virtualAddr;
                space = ControlSpace;
                fault = TranslationFault.None;
                return true;
            }

            if (sideChannel == FcSupervisorProgram && !_enable.NotBoot)
            {
                physicalAddr = _promBase | (virtualAddr & _promMask);
                space = (int)Sun3MemorySpace.OBMEM;
                fault = TranslationFault.None;
                return true;
            }

            return _mmu.TestAddress(virtualAddr, kind, sideChannel,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
            => _mmu.Flush(scope, context, virtualAddr);

        /// <inheritdoc/>
        public void Reset() => _mmu.Reset();

        /// <summary>
        /// Slow-path parity-error dispatch. Invoked from <see cref="Translate"/>
        /// only when one of the MEMERR hot-path gates is set -- i.e. POST
        /// 0xF0 is mid-flight. Mirrors the legacy guards at
        /// <c>MachineSun3Memory.cs:2254-2268</c> (read injection) and
        /// <c>2384-2385</c> (write gate).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void CheckObmemParity(uint virtualAddr, uint physicalAddr, int space, AccessKind kind)
        {
            // OBMEM RAM only -- skip OBIO / VME / control space, and skip the
            // PROM band inside OBMEM (legacy gate: pa < _ramSize; PROM sits
            // above RAM at promBase, so pa < promBase is equivalent).
            if (space != (int)Sun3MemorySpace.OBMEM || physicalAddr >= _promBase)
                return;

            if (kind == AccessKind.Write)
            {
                if (_memErr.ParityTestArmed)
                    _memErr.NotifyObmemRamWrite(physicalAddr);
            }
            else if (_memErr.ParityCheckArmed)
            {
                // The address register holds the context in bits 30-28 and the address in bits 27-0
                // (Sun-3 Architecture Manual 2.0, section 5.5). Instruction fetches are memory reads too.
                _memErr.TriggerParityError((uint)_mmu.Context << 28 | (virtualAddr & 0x0FFF_FFFFu), physicalAddr);
            }
        }

        /// <summary>
        /// Latch the Sun-3 BUSERR cause byte for an MMU-generated fault. Matches
        /// legacy <c>MachineSun3Memory.cs:2236</c>:
        /// <c>_busErrReg = _mmu.ProtectionError ? BUSERR_PROTERR : BUSERR_INVALID</c>.
        /// The PROM's POST 0xF4 ("PTE invalid/protection bus error") test reads
        /// FC=3 type 6 in its bus-error handler and verifies the cause byte is
        /// exactly the value silicon would have presented; without this latch
        /// it sees 0x00 and the stage fails.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void LatchBusErrorCause(TranslationFault fault)
        {
            switch (fault)
            {
                case TranslationFault.PageFault:
                    _busErr.RaiseBusError(BUSERR_INVALID);
                    break;
                case TranslationFault.SupervisorViolation:
                case TranslationFault.WriteToReadOnly:
                case TranslationFault.ProtectionError:
                    _busErr.RaiseBusError(BUSERR_PROTERR);
                    break;
                    // BusError / None are not produced by the Sun-3 MMU walker;
                    // unmapped OBMEM / VME latch their own cause bytes (TIMEOUT /
                    // VMEBUSERR) in the Sun3Machine unmapped-access handler.
            }
        }
    }
}
