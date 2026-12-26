//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The OFF-by-default additions a machine switches on from its settings: the three
    /// instruction-extension groups and the emulator-only extras (host TCP/IP instruction,
    /// DIAGNOSE 8 host commands).
    /// </summary>
    public sealed partial class S370Cpu
    {
        /// <summary>The host side of the TCP/IP instruction; made when <see cref="S370Facility.HostTcpIp"/> is switched on.</summary>
        private S370HostTcpIp? _hostTcpIp;

        /// <summary>The commands DIAGNOSE 8 may run (first word of the line); none by default.</summary>
        private string[] _allowedHostCommands = Array.Empty<string>();

        /// <summary>
        /// Gets the host side of the TCP/IP instruction (its conversations and host sockets), or
        /// null while <see cref="S370Facility.HostTcpIp"/> is off. Made on first use. The machine disposes it.
        /// </summary>
        public S370HostTcpIp? HostTcpIp => _hostTcpIp ??= _profile.Has(S370Facility.HostTcpIp) ? new S370HostTcpIp() : null;

        /// <summary>
        /// Gets or sets where DIAGNOSE 8 sends an allowed command (the machine connects RetroCore's
        /// shared command dispatcher); null = none attached: an allowed command then gets the
        /// answer that no command handler is attached.
        /// </summary>
        public IS370HostCommands? HostCommands { get; set; }

        /// <summary>
        /// Gets or sets the commands DIAGNOSE 8 may run: a command line runs only when its first
        /// word equals one of these (case ignored). Empty by default: every command is refused.
        /// </summary>
        public string[] AllowedHostCommands
        {
            get => _allowedHostCommands;
            set => _allowedHostCommands = value ?? Array.Empty<string>();
        }

        /// <summary>
        /// Switch the OFF-by-default groups and extras: the CPU keeps its model and gets exactly
        /// <paramref name="optional"/> on top (any of <see cref="S370Facility.Optional"/>; none =
        /// all off). The instruction tables and the disassembler are built again. A machine calls
        /// this when its settings change, before running.
        /// </summary>
        /// <param name="optional">The groups and extras to have on.</param>
        /// <exception cref="ArgumentException">As <see cref="S370ModelProfile.With"/>.</exception>
        /// <remarks>
        /// Switching the host TCP/IP instruction off closes its host sockets.
        /// </remarks>
        public void ConfigureOptionalFacilities(S370Facility optional)
        {
            S370ModelProfile profile = WithoutOptional(_profile, S370ModelProfile.Resolve(_profile.Model));
            profile = profile.With(optional);
            _profile = profile;
            _inst = new S370Instructionset(_profile);
            _disasm = new S370Disassembler(this, _inst);
            if (!_profile.Has(S370Facility.HostTcpIp) && _hostTcpIp != null)
            {
                _hostTcpIp.Dispose();
                _hostTcpIp = null;
            }
        }

        /// <summary>
        /// The instruction does not complete and runs again (the host TCP/IP instruction waiting
        /// for host work): the instruction address goes back to this instruction, so
        /// interruptions are taken before it runs again.
        /// </summary>
        internal void RepeatInstruction()
        {
            _regs.State.InstructionAddress = _regs.State.CurrentInstructionAddress;
        }

        /// <summary>
        /// Read bytes at a real address (prefixed, never translated), with key-controlled
        /// protection: the operand access of DIAGNOSE 8.
        /// </summary>
        /// <param name="real">The real address.</param>
        /// <param name="into">Where the bytes go.</param>
        /// <returns>True when read; false after an addressing or protection exception.</returns>
        internal bool ReadReal(uint real, Span<byte> into)
        {
            for (int k = 0; k < into.Length; k++)
            {
                if (!CheckReal((real + (uint)k) & AddressMask24, false, out uint absolute)) return false;
                into[k] = _bus.ReadMemory(absolute);
            }

            return true;
        }

        /// <summary>Write bytes at a real address; see <see cref="ReadReal"/>.</summary>
        /// <param name="real">The real address.</param>
        /// <param name="from">The bytes.</param>
        /// <returns>True when written; false after an addressing or protection exception.</returns>
        internal bool WriteReal(uint real, ReadOnlySpan<byte> from)
        {
            for (int k = 0; k < from.Length; k++)
            {
                if (!CheckReal((real + (uint)k) & AddressMask24, true, out uint absolute)) return false;
                _bus.WriteMemory(absolute, from[k]);
            }

            return true;
        }

        /// <summary>The profile with every optional group and extra taken off.</summary>
        /// <param name="current">The current profile.</param>
        /// <param name="plain">The model's plain profile.</param>
        /// <returns>The plain profile, keeping any facility the machine removed.</returns>
        private static S370ModelProfile WithoutOptional(S370ModelProfile current, S370ModelProfile plain)
        {
            S370Facility removed = plain.Facilities & ~current.Facilities;
            return removed == S370Facility.None ? plain : plain.Without(removed);
        }

        /// <summary>One real byte: addressing and key checks, recorded as referenced or changed.</summary>
        /// <param name="real">The real address.</param>
        /// <param name="store">True for a store.</param>
        /// <param name="absolute">The absolute address.</param>
        /// <returns>True when allowed; false after the program interruption.</returns>
        private bool CheckReal(uint real, bool store, out uint absolute)
        {
            absolute = RealToAbsolute(real);
            if (absolute >= _storageSize)
            {
                ProgramInterruption(S370ProgramInterruption.Addressing);
                return false;
            }

            if (!_keys.CheckAndRecord(absolute, 1, _regs.State.ProtectionKey, store))
            {
                ProgramInterruption(S370ProgramInterruption.Protection);
                return false;
            }

            return true;
        }
    }
}
