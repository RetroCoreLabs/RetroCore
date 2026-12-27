//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// SETCM
        /// Code 12 (octal) = 10 decimal
        /// </summary>
        ///
        /// Function:
        /// Transfers a string to the command buffer. The command buffer contains
        /// the last command input from the terminal. You may read the command
        /// buffer by reading from logical device number 0.
        ///
        /// - The command @TERMINAL-STATISTICS lists the command buffer.
        /// - You may use this to erase sensitive information like passwords.
        ///
        /// Input Parameters:
        ///   [I] Command (STRING): Command string to set
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult SETCM(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count
            if (argCount < 1)
            {
                Logger.Log($"MON 12B [SETCM / SetCommandBuffer]: argCount={argCount} -> Error: Missing parameters (need 1)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read the command string. The comment here used to claim this handled FORTRAN
            // descriptors; it did not - it only read a plain in-place SINTRAN string, so a caller
            // passing a {length:4, pointer:4} descriptor got the descriptor's own bytes as its
            // "command" instead of the text at the pointer.
            //
            // The C tries the DESCRIPTOR form first and falls back to the direct read
            // (mon_12B_SetCommandBuffer.c: mon_read_descriptor_string, then
            // mon_read_sintran_string on <= 0). Same order here: high-level languages pass
            // descriptors, hand-written callers pass the string in place, and both must work.
            // This is the same trap MON 317B UECOM hit on BOTH emulators.
            string command = ReadDescriptorString(argAddresses[0], 256);
            if (string.IsNullOrEmpty(command))
            {
                command = ReadSintranString(argAddresses[0], 256);
            }

            Logger.Log($"MON 12B [SETCM]: IN: Command='{command}'", Logger.LogLevel.Debug);

            // Store in command buffer
            _commandBuffer = command;

            Logger.Log($"MON 12B [SETCM]: OUT: CommandBuffer='{_commandBuffer}'", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Get the current command buffer contents.
        /// Used by other MON calls that read from logical device 0.
        /// </summary>
        public string GetCommandBuffer()
        {
            return _commandBuffer;
        }

        /// <summary>
        /// Set the command buffer contents.
        /// Used when a command is typed at the terminal.
        /// </summary>
        public void SetCommandBuffer(string command)
        {
            _commandBuffer = command ?? string.Empty;
            _commandBufferPos = 0;  // Reset position for reading
        }
    }
}

#endif
