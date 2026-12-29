using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Do-nothing <see cref="IND500Cpu"/> whose only job is to let an
    /// <c>OctobusND5000Station</c> register on the octobus fabric, so its ACCP replies have
    /// somewhere to go. Shared by the ACCP conformance tests.
    /// </summary>
    /// <remarks>
    /// <c>OctobusCsLoadTests</c> and <c>OctobusND5000Tests</c> each carry a private copy of this
    /// same class. New tests should use this one rather than add a third copy.
    /// </remarks>
    internal sealed class ConformanceMockCpu : IND500Cpu
    {
        /// <inheritdoc/>
        public RegistersBase CpuRegisters => null!;

        /// <inheritdoc/>
        public event System.Action<ushort>? TagWritten;

        /// <inheritdoc/>
        public void Reset() { }

        /// <inheritdoc/>
        public uint ReadRegister(IND500Cpu.ND500Register register) => 0;

        /// <inheritdoc/>
        public void WriteRegister(IND500Cpu.ND500Register register, uint value) { }

        /// <inheritdoc/>
        public void WriteTag(ushort tagValue) => TagWritten?.Invoke(tagValue);

        /// <inheritdoc/>
        public void SetMpmMemory(RAM mpmMemory, uint mpmSize) { }

        /// <inheritdoc/>
        public byte ReadMpmByte(uint offset) => 0;

        /// <inheritdoc/>
        public void WriteMpmByte(uint offset, byte value) { }

        /// <inheritdoc/>
        public uint ReadMpmWord32(uint offset) => 0;

        /// <inheritdoc/>
        public void WriteMpmWord32(uint offset, uint value) { }
    }
}
