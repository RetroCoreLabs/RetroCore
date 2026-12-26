//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// Builds a CPU on a shared system bus with main storage as RAM from address 0.
    /// </summary>
    public static class S370TestFixture
    {
        /// <summary>
        /// Storage size the tests use unless they need another: 64 KB.
        /// </summary>
        public const uint DefaultStorage = 64 * 1024;

        /// <summary>
        /// Build a CPU for <paramref name="model"/> with <paramref name="storage"/> bytes.
        /// </summary>
        /// <param name="model">
        /// The model.
        /// </param>
        /// <param name="storage">
        /// Installed storage in bytes.
        /// </param>
        /// <returns>
        /// The CPU and the array behind main storage.
        /// </returns>
        public static (S370Cpu Cpu, byte[] Memory) Create(S370Model model, uint storage = DefaultStorage)
        {
            byte[] memory = new byte[storage];
            SystemBusType bus = new MachineBuilder()
                .Memory()
                .Ram(0, storage - 1, memory, "main storage")
                .Build();
            return (new S370Cpu(bus, model, storage), memory);
        }

        /// <summary>
        /// Copy <paramref name="bytes"/> into storage at <paramref name="address"/>.
        /// </summary>
        /// <param name="memory">
        /// The array behind main storage.
        /// </param>
        /// <param name="address">
        /// Where the first byte goes.
        /// </param>
        /// <param name="bytes">
        /// The bytes.
        /// </param>
        /// <summary>The program old PSW location (GA22-7000-4 "Assigned Storage Locations").</summary>
        public const uint ProgramOldPsw = 40;

        /// <summary>The supervisor-call old PSW location.</summary>
        public const uint SupervisorCallOldPsw = 32;

        /// <summary>Read a stored PSW (big-endian doubleword) from storage.</summary>
        /// <param name="memory">Main storage.</param>
        /// <param name="address">Where the PSW is.</param>
        /// <returns>The PSW.</returns>
        public static ulong ReadPsw(byte[] memory, uint address)
        {
            ulong psw = 0;
            for (int n = 0; n < 8; n++) psw = (psw << 8) | memory[address + n];
            return psw;
        }

        /// <summary>Interruption code (bits 16-31) of a BC-mode PSW.</summary>
        /// <param name="psw">The PSW.</param>
        /// <returns>The code.</returns>
        public static int Code(ulong psw) => (int)((psw >> 32) & 0xFFFF);

        /// <summary>Instruction-length code (bits 32-33) of a BC-mode PSW.</summary>
        /// <param name="psw">The PSW.</param>
        /// <returns>The code.</returns>
        public static int Ilc(ulong psw) => (int)((psw >> 30) & 3);

        /// <summary>Condition code (bits 34-35) of a BC-mode PSW.</summary>
        /// <param name="psw">The PSW.</param>
        /// <returns>The code.</returns>
        public static int Cc(ulong psw) => (int)((psw >> 28) & 3);

        /// <summary>Instruction address (bits 40-63) of a BC-mode PSW.</summary>
        /// <param name="psw">The PSW.</param>
        /// <returns>The address.</returns>
        public static uint Address(ulong psw) => (uint)psw & 0x00FFFFFFu;

        public static void Load(byte[] memory, uint address, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) memory[address + i] = bytes[i];
        }
    }
}
