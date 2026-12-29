//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 Program Loader - Load PSEG/DSEG and a.out files with MMU bootstrap
    ///
    /// This partial class extends CpuND500 with complete program loading capabilities:
    /// - Raw PSEG/DSEG binary segment loading
    /// - a.out executable file loading (magic 0x0109 - ND-500 format)
    /// - Kernel domain (Domain 0) bootstrap with automatic MMU initialization
    /// - User program loading (Domain 1-255) with isolation
    /// - Physical page allocation and tracking
    /// - Domain allocation and tracking
    /// - BSS segment allocation and zeroing
    /// - Support for both direct (PS_AZI) and paging (PS_ASI/PS_ADI) modes
    ///
    /// Usage:
    ///   // Kernel loading (auto-initializes MMU)
    ///   cpu.LoadKernelSegments("vmunix.pseg", "vmunix.dseg");
    ///
    ///   // User program loading
    ///   int domain = cpu.AllocateDomain();
    ///   cpu.LoadUserSegments("program.pseg", "program.dseg", (byte)domain);
    ///
    /// Reference: E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\ND500\spec\ND500_LOADING_SCENARIOS_ANALYSIS.md
    /// </summary>
    public partial class CpuND500
    {

        // ═══════════════════════════════════════════════════════
        // UNIFIED HIGH-LEVEL API
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load program from any supported format (auto-detect)
        ///
        /// This is a convenience method that auto-detects file format and loads accordingly:
        /// - .pseg files: Expects companion .dseg file
        /// - .out files: a.out executable format
        /// - Auto-determines if kernel or user based on isKernel parameter
        /// </summary>
        /// <param name="filename">Path to program file (.pseg or .out)</param>
        /// <param name="isKernel">True to load as kernel (Domain 0), false for user program</param>
        /// <param name="domain">Domain number for user programs (ignored if isKernel=true)</param>
        public void LoadProgram(string filename, bool isKernel = false, byte domain = 0)
        {
            if (!File.Exists(filename))
                throw new FileNotFoundException($"Program file not found: {filename}");

            // Detect format by extension
            string ext = Path.GetExtension(filename).ToLowerInvariant();

            if (ext == ".pseg")
            {
                // Expect companion .dseg file
                string dsegFile = Path.ChangeExtension(filename, ".dseg");
                if (!File.Exists(dsegFile))
                    throw new FileNotFoundException($"Companion DSEG file not found: {dsegFile}");

                if (isKernel)
                    LoadKernelSegments(filename, dsegFile);
                else
                    LoadUserSegments(filename, dsegFile, domain);
            }
            else if (ext == ".out")
            {
                // a.out executable
                if (isKernel)
                    LoadKernelAout(filename);
                else
                    LoadUserAout(filename, domain);
            }
            else
            {
                throw new InvalidDataException(
                    $"Unsupported file format: {ext}. " +
                    $"Supported formats: .pseg (with .dseg), .out (a.out executable)");
            }
        }
    }
}
