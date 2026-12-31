//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Common;

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// The place for an ATAPI CD-ROM drive in a machine: fits the drive on a cable, takes it off, and puts
    /// disc images in and out. Every machine with such a drive uses it, so they all behave the same.
    /// </summary>
    public sealed class CdRomTray
    {
        private readonly string _machine;
        private AtaBus? _cable;
        private int _deviceId;

        /// <summary>
        /// Creates the place, with no drive in it.
        /// </summary>
        /// <param name="machine">
        /// Name of the machine for the log.
        /// </param>
        public CdRomTray(string machine)
        {
            _machine = machine;
        }

        /// <summary>
        /// The drive, or null when none is fitted.
        /// </summary>
        public AtapiCdRomDevice? Drive { get; private set; }

        /// <summary>
        /// True when there is a disc in the drive.
        /// </summary>
        public bool HasDisc => Drive?.Medium != null;

        /// <summary>
        /// Fits the drive.
        /// </summary>
        /// <param name="cable">
        /// The IDE cable.
        /// </param>
        /// <param name="deviceId">
        /// 0 for master, 1 for slave.
        /// </param>
        public void Fit(AtaBus cable, int deviceId)
        {
            ArgumentNullException.ThrowIfNull(cable);
            Remove();
            _cable = cable;
            _deviceId = deviceId;
            Drive = new AtapiCdRomDevice(deviceId);
            cable.AttachDevice(Drive, deviceId);
        }

        /// <summary>
        /// Takes the drive off the cable, with any disc in it.
        /// </summary>
        public void Remove()
        {
            if (Drive == null) return;
            ICdRomMedium? disc = Drive.Medium;
            _cable!.DetachDevice(_deviceId);
            Drive = null;
            Close(disc);
        }

        /// <summary>
        /// Puts a disc image from a file in the drive, in place of the one that is there.
        /// </summary>
        /// <param name="path">
        /// The image, .iso or .cue.
        /// </param>
        /// <returns>
        /// False when it did not go in; the log says why.
        /// </returns>
        public bool InsertFile(string path)
        {
            try
            {
                return Insert(CdRomImage.OpenFile(path), Path.GetFileName(path));
            }
            catch (Exception ex) when (IsBadImage(ex))
            {
                Warn("CD-ROM mount failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Puts a disc image from a stream in the drive, in place of the one that is there.
        /// </summary>
        /// <param name="image">
        /// The image, of 2048-byte blocks.
        /// </param>
        /// <param name="name">
        /// Its file name.
        /// </param>
        /// <returns>
        /// False when it did not go in; the log says why.
        /// </returns>
        public bool InsertStream(Stream image, string name)
        {
            try
            {
                return Insert(CdRomImage.OpenStream(image, name), name);
            }
            catch (Exception ex) when (IsBadImage(ex))
            {
                Warn("CD-ROM mount failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Presses the drive's eject button.
        /// </summary>
        /// <returns>
        /// False when no drive is fitted, or the running program has locked the disc in.
        /// </returns>
        public bool Eject()
        {
            ICdRomMedium? disc = Drive?.Medium;
            if (Drive == null || !Drive.EjectMedium()) return false;
            Close(disc);
            return true;
        }

        private static bool IsBadImage(Exception ex) =>
            ex is IOException || ex is InvalidDataException || ex is ArgumentException || ex is UnauthorizedAccessException;

        private static void Close(ICdRomMedium? disc) => (disc as IDisposable)?.Dispose();

        // The disc belongs to the tray from here on.
        private bool Insert(ICdRomMedium disc, string name)
        {
            if (Drive == null) return Refuse(disc, "No CD-ROM drive is fitted; set the cdrom option first.");
            if (HasDisc && !Eject()) return Refuse(disc, "The disc in the CD-ROM drive is locked in by the running program; it cannot be changed now.");
            try
            {
                Drive.InsertMedium(disc);
            }
            catch (ArgumentException ex)
            {
                return Refuse(disc, "CD-ROM mount failed: " + ex.Message);
            }
            Logger.Log("[" + _machine + "] CD-ROM: " + name + " (" + CdRomImage.Describe(disc) + ") is in the drive.", Logger.LogLevel.Machine);
            return true;
        }

        private bool Refuse(ICdRomMedium disc, string reason)
        {
            Close(disc);
            Warn(reason);
            return false;
        }

        private void Warn(string text) => Logger.Log("[" + _machine + "] " + text, Logger.LogLevel.Warning);
    }
}
