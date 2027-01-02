//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The texts the SCSI drives print in their log lines for a command, a store and a mode page.
    /// </summary>
    /// <remarks>
    /// The texts are kept as they have always been in the log, so that a search in an old log or a
    /// filter on a line goes on working. They are not the names of the members in the code. Where
    /// several commands share one operation code the log has one fixed text for it. A value with no
    /// text prints as a decimal number.
    /// </remarks>
    internal static class ScsiLogNames
    {
        /// <summary>
        /// Gives the log text of a command.
        /// </summary>
        /// <param name="command">
        /// The operation code: the first byte of the command.
        /// </param>
        /// <returns>
        /// The text, as <c>SC_INQUIRY</c> for 12h.
        /// </returns>
        internal static string Of(SCSICommands command)
        {
            int code = (int)command;
            switch (code)
            {
                case 0x00:
                    return "SC_TEST_UNIT_READY";

                case 0x01:
                    return "SC_REZERO_UNIT";

                case 0x03:
                    return "SC_REQUEST_SENSE";

                case 0x04:
                    return "SC_FORMAT_UNIT";

                case 0x05:
                    return "SC_READ_BLOCK_LIMITS";

                case 0x07:
                    return "SC_REASSIGN_BLOCKS";

                case 0x08:
                    return "SC_READ_6";

                case 0x0A:
                    return "SC_PRINT";

                case 0x0B:
                    return "SC_SLEW_AND_PRINT";

                case 0x0F:
                    return "SC_READ_REVERSE";

                case 0x10:
                    return "SC_SYNCHRONIZE_BUFFER";

                case 0x11:
                    return "SC_SPACE";

                case 0x12:
                    return "SC_INQUIRY";

                case 0x13:
                    return "SC_VERIFY_6";

                case 0x14:
                    return "SC_RECOVER_BUFFERED_DATA";

                case 0x15:
                    return "SC_MODE_SELECT_6";

                case 0x16:
                    return "SC_RESERVE";

                case 0x17:
                    return "SC_RELEASE_UNIT";

                case 0x18:
                    return "SC_COPY";

                case 0x19:
                    return "SC_ERASE";

                case 0x1A:
                    return "SC_MODE_SENSE_6";

                case 0x1B:
                    return "SC_LOAD_UNLOAD";

                case 0x1C:
                    return "SC_RECEIVE_DIAGNOSTIC_RESULTS";

                case 0x1D:
                    return "SC_SEND_DIAGNOSTIC";

                case 0x1E:
                    return "SC_PREVENT_ALLOW_MEDIUM_REMOVAL";

                case 0x24:
                    return "SC_SET_WINDOW";

                case 0x25:
                    return "SC_READ_CD_ROM_CAPACITY";

                case 0x28:
                    return "SC_READ_10";

                case 0x29:
                    return "SC_READ_GENERATION";

                case 0x2A:
                    return "SC_SEND_MESSAGE_10";

                case 0x2B:
                    return "SC_LOCATE";

                case 0x2C:
                    return "SC_ERASE_10";

                case 0x2D:
                    return "SC_READ_UPDATED_BLOCK";

                case 0x2E:
                    return "SC_WRITE_AND_VERIFY_10";

                case 0x2F:
                    return "SC_VERIFY_10";

                case 0x30:
                    return "SC_SEARCH_DATA_HIGH_10";

                case 0x31:
                    return "SC_OBJECT_POSITION";

                case 0x32:
                    return "SC_SEARCH_DATA_LOW_10";

                case 0x33:
                    return "SC_SET_LIMITS_10";

                case 0x34:
                    return "SC_PRE_FETCH";

                case 0x35:
                    return "SC_SYNCHRONIZE_CACHE";

                case 0x36:
                    return "SC_LOCK_UNLOCK_CACHE";

                case 0x37:
                    return "SC_READ_DEFECT_DATA_10";

                case 0x38:
                    return "SC_MEDIUM_SCAN";

                case 0x39:
                    return "SC_COMPARE";

                case 0x3A:
                    return "SC_COPY_AND_VERIFY";

                case 0x3B:
                    return "SC_WRITE_BUFFER";

                case 0x3C:
                    return "SC_READ_BUFFER";

                case 0x3D:
                    return "SC_UPDATE_BLOCK";

                case 0x3E:
                    return "SC_READ_LONG";

                case 0x3F:
                    return "SC_WRITE_LONG";

                case 0x40:
                    return "SC_CHANGE_DEFINITION";

                case 0x41:
                    return "SC_WRITE_SAME";

                case 0x42:
                    return "SC_READ_SUB_CHANNEL";

                case 0x43:
                    return "SC_READ_TOC";

                case 0x44:
                    return "SC_READ_HEADER";

                case 0x45:
                    return "SC_PLAY_AUDIO_10";

                case 0x47:
                    return "SC_PLAY_AUDIO_MSF";

                case 0x48:
                    return "SC_PLAY_AUDIO_TRACK_INDEX";

                case 0x49:
                    return "SC_PLAY_TRACK_RELATIVE_10";

                case 0x4B:
                    return "SC_PAUSE_RESUME";

                case 0x4C:
                    return "SC_LOG_SELECT";

                case 0x4D:
                    return "SC_LOG_SENSE";

                case 0x55:
                    return "SC_MODE_SELECT_10";

                case 0x5A:
                    return "SC_MODE_SENSE_10";

                case 0xA5:
                    return "SC_PLAY_AUDIO_12";

                case 0xA6:
                    return "SC_EXCHANGE_MEDIUM";

                case 0xA8:
                    return "SC_GET_MESSAGE_12";

                case 0xA9:
                    return "SC_PLAY_TRACK_RELATIVE_12";

                case 0xAA:
                    return "SC_SEND_MESSAGE_12";

                case 0xAC:
                    return "SC_ERASE_12";

                case 0xAE:
                    return "SC_WRITE_AND_VERIFY_12";

                case 0xAF:
                    return "SC_VERIFY_12";

                case 0xB0:
                    return "SC_SEARCH_DATA_HIGH_12";

                case 0xB1:
                    return "SC_SEARCH_DATA_EQUAL_12";

                case 0xB2:
                    return "SC_SEARCH_DATA_LOW_12";

                case 0xB3:
                    return "SC_SET_LIMITS_12";

                case 0xB5:
                    return "SC_REQUEST_VOLUME_ELEMENT_ADDRESS";

                case 0xB6:
                    return "SC_SEND_VOLUME_TAG";

                case 0xB7:
                    return "SC_READ_DEFECT_DATA_12";

                case 0xB8:
                    return "SC_READ_ELEMENT_STATUS";

                default:
                    return code.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// Gives the log text of a store a target sends from or takes into.
        /// </summary>
        /// <param name="store">
        /// The store.
        /// </param>
        /// <returns>
        /// The text, as <c>SBUF_MAIN</c> for the main store.
        /// </returns>
        internal static string Of(TargetStore store)
        {
            int number = (int)store;
            switch (number)
            {
                case 0x00:
                    return "SBUF_MAIN";

                case 0x01:
                    return "SBUF_SENSE";

                case 0x02:
                    return "SBUF_DATA";

                case 0x03:
                    return "TAPE_PL_BUF_ID";

                case 0x04:
                    return "SBUF_SENSE_REPLY";

                default:
                    return number.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// Gives the log text of a mode page.
        /// </summary>
        /// <param name="page">
        /// The page code, the low six bits of the first byte of the page.
        /// </param>
        /// <returns>
        /// The text, as <c>SPC_CONTROL_MODE_PAGE</c> for 0Ah.
        /// </returns>
        internal static string Of(SCSIModeSelectSense page)
        {
            int code = (int)page;
            switch (code)
            {
                case 0x00:
                    return "SPC_VENDOR_SPECIFIC";

                case 0x01:
                    return "SPC_READ_WRITE_ERROR_RECOVERY_PAGE";

                case 0x02:
                    return "SPC_DISCONNECT_RECONNECT_PAGE";

                case 0x03:
                    return "SPC_FORMAT_DEVICE_PAGE";

                case 0x04:
                    return "SPC_RIGID_DISK_GEOMETRY_PAGE";

                case 0x05:
                    return "SPC_FLEXIBLE_DISK_PAGE";

                case 0x06:
                    return "SPC_OPTICAL_MEMORY_PAGE";

                case 0x07:
                    return "SPC_VERIFY_ERROR_RECOVERY_PAGE";

                case 0x08:
                    return "SPC_CACHING_PAGE";

                case 0x09:
                    return "SPC_PERIPHERAL_DEVICE_PAGE";

                case 0x0A:
                    return "SPC_CONTROL_MODE_PAGE";

                case 0x0B:
                    return "SPC_MEDIUM_TYPES_SUPPORTED_PAGE";

                case 0x0C:
                    return "SPC_NOTCH_AND_PARTITION_PAGE";

                case 0x0D:
                    return "SPC_CD_ROM_PAGE";

                case 0x0E:
                    return "SPC_CD_ROM_AUDIO_CONTROL_PAGE";

                case 0x10:
                    return "SPC_DEVICE_CONFIGURATION_PAGE";

                case 0x11:
                    return "SPC_MEDIUM_PARTITION_PAGE_1";

                case 0x12:
                    return "SPC_MEDIUM_PARTITION_PAGE_2";

                case 0x13:
                    return "SPC_MEDIUM_PARTITION_PAGE_3";

                case 0x14:
                    return "SPC_MEDIUM_PARTITION_PAGE_4";

                case 0x1D:
                    return "SPC_ELEMENT_ADDRESS_ASSIGNMENT_PAGE";

                case 0x1E:
                    return "SPC_TRANSPORT_GEOMETRY_PARAMETERS_PAGE";

                case 0x1F:
                    return "SPC_DEVICE_CAPABILITIES_PAGE";

                case 0x3F:
                    return "SPC_RETURN_ALL_MODE_PAGES";

                default:
                    return code.ToString(CultureInfo.InvariantCulture);
            }
        }
    }
}
