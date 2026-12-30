//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.Buses.NDBus.IO
{

    /// <summary>
    /// Special none-threaded timers with callback
    /// </summary>
    public class IOTimer
    {
        public delegate void TimerCallback(int param);
        public event TimerCallback? OnTimerCallback;

        /// <summary>
        /// Is the timer callback enabled ?
        /// </summary>
        private bool timerEnabled = false;

        /// <summary>
        /// How many ticks until callback is called ?
        /// </summary>
        private int timerTicks = 0;

        /// <summary>
        ///  Optional parameter to send when time callback is called
        /// </summary>
        private int timerParam = 0;




        /// <summary>
        /// What clockspeed do we have ? Used to calculate time to clock ticks
        /// (Default to 1Mhz)
        /// </summary>
        private int _ClockSpeed = 1_000_000;


        /// <summary>
        /// Time scale used for calculating time to ticks
        /// </summary>
        internal enum TimeScale
        {
            NanoSecond,
            MicroSecond,
            MilliSecond,
            Second
        }

        /// <summary>
        /// Calculate time to cpu ticks
        /// </summary>
        /// <param name="time"></param>
        /// <param name="scale">The unit of <paramref name="time"/>.</param>
        /// <returns></returns>
        internal int CalcTimeToTicks(int time, TimeScale scale)
        {

            if (_ClockSpeed == 0) return 0;

            double cs = _ClockSpeed * (double)time;


            double ticks = 0;
            switch (scale)
            {
                case TimeScale.NanoSecond:
                    // 1 second = 1,000,000,000 nanoseconds
                    ticks = cs / 1e9;
                    break;

                case TimeScale.MicroSecond:
                    // 1 second = 1,000,000 microseconds
                    ticks = cs / 1e6;
                    break;

                case TimeScale.MilliSecond:
                    // 1 second = 1,000 milliseconds
                    ticks = cs / 1e3;
                    break;

                case TimeScale.Second:
                    // Time is already in seconds
                    ticks = cs;
                    break;

                default:
                    return 0;
            }

            // Round to nearest integer to avoid precision loss when converting to int
            // Note: Consider the implications of rounding for your specific use case
            return (int)Math.Round(ticks);
        }

        #region Public interface
        /// <summary>
        /// Call this to CLock the timer
        /// </summary>
        public void Clock()
        {
            if (timerEnabled)
            {
                if (timerTicks-- <= 0)
                {
                    timerEnabled = false;
                    if (OnTimerCallback != null)
                        OnTimerCallback(timerParam);
                }
            }
        }

        /// <summary>
        /// Set clockspeed the Clock() signal ticks this register
        /// (Used to calculate the correct time for callbacks)
        /// </summary>
        /// <param name="speed"></param>
        public void SetClockSpeed(int speed)
        {
            _ClockSpeed = speed;
        }

        /// <summary>
        /// Adjust timer to do callback after ms 'miliseconds' 
        /// </summary>
        /// <param name="ms"></param>
        /// <param name="param"></param>
        public void AdjustTimerMS(int ms, int param = 0)
        {
            int ticks = CalcTimeToTicks(ms, TimeScale.MilliSecond);
            AdjustTimer(ticks, param);
        }

        /// <summary>
        /// Adjust timer to do callback after usec 'microsecons' 
        /// </summary>
        /// <param name="usec"></param>
        /// <param name="param"></param>
        public void AdjustTimerUSec(int usec, int param = 0)
        {
            int ticks = CalcTimeToTicks(usec, TimeScale.MicroSecond);
            AdjustTimer(ticks, param);
        }

        /// <summary>
        /// Adjust timer to do callback after ns 'nanoseconds' 
        /// </summary>
        /// <param name="ns">Nanoseconds from now to the callback.</param>
        /// <param name="param"></param>
        public void AdjustTimerNS(int ns, int param = 0)
        {
            int ticks = CalcTimeToTicks(ns, TimeScale.NanoSecond);
            AdjustTimer(ticks, param);
        }

        /// <summary>
        /// Adjust timer to do callback afer n 'clock ticks'
        /// </summary>
        /// <param name="ticks"></param>
        /// <param name="param"></param>
        /// <param name="overwrite">Set to false if you dont want to overwrite an existing timer in case its not 0</param>
        public void AdjustTimer(int ticks, int param = 0, bool overwrite = true)
        {
            if ((timerEnabled) && (!overwrite)) return;
            timerEnabled = true;
            timerTicks = ticks;
            timerParam = param;
        }

        /// <summary>
        /// Clear internal regs
        /// </summary>
        internal virtual void Clear()
        {
            timerEnabled = false;
            timerTicks = 0;
            timerParam = 0;
        }

        #endregion Public interface
    }
}
