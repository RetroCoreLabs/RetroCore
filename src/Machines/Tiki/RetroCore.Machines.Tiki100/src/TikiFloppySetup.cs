//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Machines.Tiki100
{
    /// <summary>
    /// TIKI-100 multi-drive floppy setup — holds up to four <see cref="WD17XXFDC"/>
    /// instances (the system register selects drive 0 or 1 at a time on real HW;
    /// the other two slots are reserved for future expansion).  Exposes a
    /// simple Read/Write facade so the machine's I/O port handlers can stay
    /// drive-select-agnostic.
    /// </summary>
    internal class TikiFloppySetup : IChip
    {

        const int MaxControllers = 4;
        WD17XXFDC[] floppyControllers;
        byte currentFloppyID = 0;

        bool motOn = false;       /* om motor er på */

        // ─── IChip ──────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public string Name { get; } = "TIKI-FDC";

        /// <inheritdoc/>
        public string ChipType => "WD1797-MultiDrive";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public void Reset()
        {
            currentFloppyID = 0;
            motOn = false;
            for (int i = 0; i < MaxControllers; i++)
            {
                if (floppyControllers[i] is not null)
                    floppyControllers[i].Reset();
            }
        }

        #region Constructor

        public TikiFloppySetup()
        {
            floppyControllers = new WD17XXFDC[MaxControllers];

            // Eagerly create both physical drives so the machine can register each
            // as its own single-unit block controller (floppy0 / floppy1).
            SetActiveController(1);
            SetActiveController(0); // leave drive 0 selected
        }

        /// <summary>The WD17XXFDC instance backing <paramref name="drive"/> (0..3), or null if out of range / not created.</summary>
        internal WD17XXFDC? GetController(byte drive)
            => drive < MaxControllers ? floppyControllers[drive] : null;

        public bool SetActiveController(byte controllerID)
        {
            if (controllerID >= MaxControllers) return false;
            if (floppyControllers[controllerID] is null)
            {
                floppyControllers[controllerID] = new WD17XXFDC();
                floppyControllers[controllerID].SetReady(true); // Tie the READY pin to HIGH
                // The format program (NYPLATE) writes whole tracks with Write Track. Then it reads each sector
                // without taking a byte and waits for the command to end, so the disk has to go on by itself.
                floppyControllers[controllerID].TimingMode = FdcTimingMode.Accurate;
                floppyControllers[controllerID].LosesBytesNotTaken = true;
                floppyControllers[controllerID].WriteTrackDecodesFormat = true;
            }

            currentFloppyID = controllerID;
            return true;
        }

        public WD17XXFDC currentFloppy
        {
            get
            {
                return floppyControllers[currentFloppyID];
            }
        }
        #endregion


        #region Write to the selected floppy drive registers
        public void WriteControlData(byte value)
        {
            if (currentFloppy is null) return;
            currentFloppy.Write((byte)Registers.StatusCommandRegister, value);
        }

        public void WriteTrackData(byte value)
        {
            if (currentFloppy is null) return;
            currentFloppy.Write((byte)Registers.TrackRegister, value);
        }

        public void WriteSectorData(byte value)
        {
            if (currentFloppy is null) return;
            currentFloppy.Write((byte)Registers.SectorRegister, value);
        }

        public void WriteDataRegister(byte value)
        {
            if (currentFloppy is null) return;
            currentFloppy.Write((byte)Registers.DataRegister, value);
        }
        #endregion Write to the selected floppy drive registers


        #region Read from the selected floppy drive registers
        public byte ReadControlData()
        {
            if (currentFloppy is null) return 0x00;
            return currentFloppy.Read((byte)Registers.StatusCommandRegister);
        }

        public byte ReadTrackData()
        {
            if (currentFloppy is null) return 0x00;
            return currentFloppy.Read((byte)Registers.TrackRegister);
        }

        public byte ReadSectorData()
        {
            if (currentFloppy is null) return 0x00;
            return currentFloppy.Read((byte)Registers.SectorRegister);
        }

        public byte ReadDataRegister()
        {
            if (currentFloppy is null) return 0x00;
            return currentFloppy.Read((byte)Registers.DataRegister);
        }

        /// <summary>
        /// Gives a register of the selected drive's controller for the debugger: nothing is cleared and
        /// no byte is taken.
        /// </summary>
        /// <param name="register">Register 0-3: status, track, sector, data.</param>
        /// <returns>The byte; 0 with no drive selected, as the reads give.</returns>
        public byte PeekRegister(uint register)
        {
            WD17XXFDC? fdc = currentFloppy;
            return fdc is null ? (byte)0x00 : fdc.PeekPort(fdc.StartPort + register);
        }

        #endregion Read from the selected floppy drive registers






        void setLights()
        {
            byte otherDisk = (byte)((currentFloppyID == 0) ? 1 : 0);
            if (motOn)
            {
                setLight(currentFloppyID, true);
                setLight(otherDisk, false);
            }
            else
            {
                setLight(0, false);
                setLight(1, false);
            }
        }
        private void setLight(int drive, bool status)
        {
            // TODO:
            /*
            byte[] l = new byte[] { 0, 0 };

            if (l[drive] != status)
            {
                l[drive] = status;
                diskLight(drive, status);
            }
            */
        }

        private void diskLight(object drive, byte status)
        {
            //TODO:Implement
        }

        public void ActivateDrive0(bool status)
        {
            if (status)
            {
                SetActiveController(0);
            }
            else
            {
                SetActiveController(1);
            }
            setLights();
        }


        public void ActivateDrive1(bool status)
        {
            if (status)
            {
                SetActiveController(1);
            }
            else
            {
                SetActiveController(0);
            }
            setLights();
        }

        public void diskMotor(bool status)
        {
            motOn = status;
            setLights();
        }

        /* fjern diskett fra stasjon */
        void removeDisk(byte drive)
        {
            var fdc = floppyControllers[drive];
            if (fdc is null) return;

            fdc.RemoveFloppy();
        }

        /// <summary>Insert the floppy already mounted on this drive's StorageManager unit. The machine mounts media first, then calls this.</summary>
        public bool InsertMounted(byte drive, bool writeProtected = false)
        {
            SetActiveController(drive);

            var fdc = floppyControllers[drive];
            if (fdc is null) return false;

            return fdc.InsertMountedFloppy(writeProtected);
        }

        internal void SetSingleDensity(bool enableSingleDensity)
        {
            var fdc = floppyControllers[currentFloppyID];
            if (fdc is null) return;

            // TODO: Add support for setting SD/DD
            //fdc.SetSingleDensity(enableSingleDensity);
        }

        //TODO: Add logic for creating new image from scratch, or to copy disk to 

    }
}
