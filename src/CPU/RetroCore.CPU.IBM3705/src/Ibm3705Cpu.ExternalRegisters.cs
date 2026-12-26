//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.IBM3705
{
    /// <content>The external registers of Input and Output (GC30-3004-6 appendixes A and B).</content>
    public sealed partial class Ibm3705Cpu
    {
        /// <summary>IN: load register <paramref name="register"/> from an external register.</summary>
        internal void Input(uint register, uint external)
        {
            if (_regs.State.Level == 5)
            {
                InOutCheckAtLevelFive();
                return;
            }

            if (external < 0x20)
            {
                // The general registers, byte X included.
                SetReg(register, _regs.State.General[(int)external]);
                return;
            }

            if (external >= 0x70)
            {
                // Byte X is cleared except for X'71' and X'74' (GC30-3004-6 page 4-17).
                SetReg(register, InputCcu(external));
                return;
            }

            if (external >= 0x40 && Adapters != null && Adapters.TryInput((int)external, out ushort value))
            {
                SetReg(register, value);
                return;
            }

            // Not assigned or not recognized: zeros and an In/Out check; in level 1 a no-op
            // (GC30-3004-6 pages 4-17 and 5-11).
            if (_regs.State.Level != 1) SetReg(register, 0);
            ProgramCheck(Ibm3705Requests.InOutCheckL1);
        }

        /// <summary>OUT: put register <paramref name="register"/> into an external register.</summary>
        internal void Output(uint register, uint external)
        {
            if (_regs.State.Level == 5)
            {
                InOutCheckAtLevelFive();
                return;
            }

            uint value = GetReg(register);

            // Every output at levels 1 to 4 loads the CRC data register (GC30-3004-6 page 4-18).
            _regs.State.CrcData = (byte)value;
            if (external < 0x20)
            {
                // With R = 0 the parity is made new and the data kept (note 4, page 4-18).
                if (register != 0) _regs.State.General[(int)external] = value;
                return;
            }

            if (external >= 0x70)
            {
                OutputCcu(external, value);
                return;
            }

            if (external >= 0x40 && Adapters != null && Adapters.TryOutput((int)external, (ushort)value)) return;
            ProgramCheck(Ibm3705Requests.InOutCheckL1);
        }

        /// <summary>
        /// Privileged: suppressed at level 5. The lagging address register keeps the address of the
        /// instruction before (figure 5-1).
        /// </summary>
        private void InOutCheckAtLevelFive()
        {
            _loadsLaggingAddress = false;
            ProgramCheck(Ibm3705Requests.InOutCheckL1);
        }

        /// <summary>Input X'70' to X'7F'.</summary>
        private uint InputCcu(uint external)
        {
            ref Ibm3705State s = ref _regs.State;
            switch (external)
            {
                case 0x70: return _profile.StorageSizeCode;
                case 0x71: return s.PanelSwitches;
                case 0x72: return s.FunctionSelect;
                case 0x73:
                    return s.SelectedStorageKey ? s.StorageKeys[s.SelectedKeyAddress] : s.ProtectKeys[s.SelectedKeyAddress];
                case 0x74: return s.LaggingAddress;
                case 0x76: return s.Requests76;
                case 0x77: return s.Requests77;
                case 0x79: return InputUtility();
                case 0x7A: return InputCycleUtilization();
                case 0x7B: return Ibm3705Crc.Bsc(s.CrcRemainder, s.CrcData);
                case 0x7C: return Ibm3705Crc.Sdlc(s.CrcRemainder, s.CrcData);
                case 0x7D: return s.CheckRegister == 0 ? 0u : (uint)(s.CheckRegister | Ibm3705Requests.CheckSummary);
                case 0x7E: return s.Requests7E;
                case 0x7F: return s.Requests7F;

                // X'75' and X'78': zeros (appendix B).
                default: return 0;
            }
        }

        /// <summary>
        /// Input X'79' (SY27-0107-6 page 6-830): byte 0 bit 5 900 ns, bits 6-7 the level 5 latches;
        /// byte 1 bits 0-3 the interrupted level (level 1 only), bit 4 FET storage (3705-II), bit 5
        /// a 3704, bit 7 no IPL escape jumper (level 1 only). Bit 6, a type 1 or 4 channel adapter
        /// in the first frame, waits for the adapters and is 0 with none.
        /// </summary>
        private uint InputUtility()
        {
            ref Ibm3705State s = ref _regs.State;
            Ibm3705Model model = _profile.Model;
            uint value = (uint)s.Conditions[5] << 8;
            if (model == Ibm3705Model.Ibm3705IIModelsJToL) value |= 0x0400;
            if (model == Ibm3705Model.Ibm3705IIModelsEToH || model == Ibm3705Model.Ibm3705IIModelsJToL) value |= 0x0008;
            if (model == Ibm3705Model.Ibm3704) value |= 0x0004;
            if (s.Level == 1) value |= (uint)(s.InterruptedLevel | 0x0001);
            return value;
        }

        /// <summary>
        /// Input X'7A': a flag bit and 15 bits that count one for every 8 utilized cycles, models J
        /// to L only (GC30-3004-6 pages 5-1 and 5-2). For a model without the counter the manual says only
        /// that the flag is 0 when P and Q are zero.
        /// </summary>
        private uint InputCycleUtilization()
        {
            ref Ibm3705State s = ref _regs.State;
            if (_profile.HasCycleUtilizationCounter) return 0x8000 | ((s.UtilizedCycles >> 3) & 0x7FFF);
            if (s.CrcRemainder != 0 || s.CrcData != 0) NotBuilt("Input X'7A' on a model without the counter and P or Q not zero");
            return 0;
        }

        /// <summary>Output X'70' to X'7F'.</summary>
        private void OutputCcu(uint external, uint value)
        {
            ref Ibm3705State s = ref _regs.State;
            switch (external)
            {
                case 0x70:
                    EnterStopMode(StopMode.STOP, "Hard stop (Output X'70')", _regs.PC);
                    break;
                case 0x71:
                    s.Display1 = value;
                    s.ProgramDisplay = true;
                    break;
                case 0x72:
                    s.Display2 = value;
                    s.ProgramDisplay = true;
                    break;
                case 0x73:
                    OutputKey(value);
                    break;
                case 0x77:
                    OutputMiscellaneous(value);
                    break;
                case 0x78:
                    // Ignored unless in test mode (page B-44).
                    if (s.TestMode) NotBuilt("Output X'78' (force CCU checks)");
                    break;
                case 0x79:
                    OutputUtility(value);
                    break;
                case 0x7A:
                    if (!_profile.HasCycleUtilizationCounter) NotBuilt("Output X'7A' on a model without the cycle utilization counter");
                    s.UtilizedCycles = 0;
                    break;
                case 0x7C:
                    RaiseRequest7F(Ibm3705Requests.PciL3);
                    break;
                case 0x7D:
                    RaiseRequest7F(Ibm3705Requests.PciL4);
                    break;
                case 0x7E:
                    s.Masks |= ChangeableMasks(value);
                    _levelsChanged = true;
                    break;
                case 0x7F:
                    s.Masks = (ushort)(s.Masks & ~ChangeableMasks(value));
                    _levelsChanged = true;
                    break;
                default:
                    // X'74', X'75', X'76' and X'7B' do nothing (appendix B).
                    break;
            }
        }

        /// <summary>The mask bits an Output X'7E' or X'7F' changes: the adapters' only in test mode (page B-46).</summary>
        private ushort ChangeableMasks(uint value)
        {
            uint all = _regs.State.TestMode ? Ibm3705Requests.MaskAll : Ibm3705Requests.MaskAll & ~(uint)Ibm3705Requests.MaskAdapterL1;
            return (ushort)(value & all);
        }

        /// <summary>Output X'73' (GC30-3004-6 page B-43): address a key and perhaps set it. The first one after a reset turns protection on.</summary>
        private void OutputKey(uint value)
        {
            ref Ibm3705State s = ref _regs.State;
            s.ProtectionEnabled = true;
            s.SelectedStorageKey = (value & 0x0010) != 0;
            if (!s.SelectedStorageKey)
            {
                s.SelectedKeyAddress = (int)((value >> 9) & 7);
            }
            else if (_profile.Model == Ibm3705Model.Ibm3705IIModelsJToL)
            {
                s.SelectedKeyAddress = (int)((value >> 5) & 0xFF);
            }
            else
            {
                s.SelectedKeyAddress = (int)((value >> 9) & 0x7F);
            }

            if ((value & 0x0008) == 0) return;
            byte key = (byte)(value & 7);
            if (s.SelectedStorageKey)
            {
                s.StorageKeys[s.SelectedKeyAddress] = key;
            }
            else
            {
                s.ProtectKeys[s.SelectedKeyAddress] = key;
            }
        }

        /// <summary>Output X'77' (GC30-3004-6 page B-43).</summary>
        private void OutputMiscellaneous(uint value)
        {
            ref Ibm3705State s = ref _regs.State;
            if (s.TestMode && (value & 0x1800) != 0) NotBuilt("Output X'77' byte 0 bits 3-4 (reserved for diagnostic use)");
            uint reset7E = 0;
            uint reset7F = 0;
            if ((value & 0x8000) != 0)
            {
                // The end of phase 3: the IPL request and the IPL PHASE lights go off.
                reset7E |= Ibm3705Requests.IplL1;
                s.IplPhase = 0;
                Adapters?.ResetNotInitialized();
            }

            if ((value & 0x4000) != 0) s.CheckRegister = 0;
            if ((value & 0x2000) != 0) reset7F |= Ibm3705Requests.PanelL3;
            if ((value & 0x0040) != 0) reset7F |= Ibm3705Requests.TimerL3;
            if ((value & 0x0020) != 0) reset7F |= Ibm3705Requests.PciL3;
            if ((value & 0x0008) != 0) reset7E |= Ibm3705Requests.AddressCompareL1;
            if ((value & 0x0004) != 0) reset7E |= Ibm3705Requests.ProgramChecksL1;
            if ((value & 0x0002) != 0) reset7F |= Ibm3705Requests.PciL4;
            if ((value & 0x0001) != 0) reset7F |= Ibm3705Requests.SvcL4;
            if (s.TestMode && (value & 0x0100) != 0) reset7F |= Ibm3705Requests.DiagnosticL2;
            s.Requests7E = (ushort)(s.Requests7E & ~reset7E);
            s.Requests7F = (ushort)(s.Requests7F & ~reset7F);
            if (s.TestMode && (value & 0x0200) != 0) s.Requests7F |= Ibm3705Requests.DiagnosticL2;
            _levelsChanged = true;
        }

        /// <summary>Output X'79' (GC30-3004-6 page B-45; the sense of bit 0.5 from SY27-0107-6 page 6-930).</summary>
        private void OutputUtility(uint value)
        {
            ref Ibm3705State s = ref _regs.State;
            if ((value & 0x0400) == 0) s.Conditions[5] = (byte)((value >> 8) & 3);
            if ((value & 0x0080) != 0) s.CheckStopMode = false;
            if ((value & 0x0040) != 0) s.Load = false;
            if ((value & 0x0020) != 0) s.TestMode = true;
            if ((value & 0x0010) != 0)
            {
                // Resetting test mode also resets the functions it allows.
                s.TestMode = false;
                s.BypassCheckStop = false;
                s.Masks = (ushort)(s.Masks & ~Ibm3705Requests.MaskAdapterL1);
                s.Requests7F = (ushort)(s.Requests7F & ~Ibm3705Requests.DiagnosticL2);
                _levelsChanged = true;
            }

            if (s.TestMode)
            {
                if ((value & 0x0008) != 0) s.BypassCheckStop = true;
                if ((value & 0x0004) != 0) s.BypassCheckStop = false;
            }

            if ((value & 0x1000) != 0) NotBuilt("Output X'79' byte 0 bit 3 (FET storage diagnostic mode)");
            if ((value & 0x2000) != 0) RequestIpl();

            // Byte 0 bit 4 (remote power off) needs a feature that is not installed; byte 1 bits 6
            // and 7 pulse an oscilloscope output.
        }
    }
}
