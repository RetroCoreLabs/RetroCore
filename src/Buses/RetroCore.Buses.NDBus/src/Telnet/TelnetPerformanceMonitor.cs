//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Telnet
{
    /// <summary>
    /// Real-time performance monitoring for Phase 2 telnet components
    /// Provides throughput, latency, and connection statistics
    /// </summary>
    public class TelnetPerformanceMonitor
    {
        private readonly Stopwatch stopwatch;
        private readonly ConcurrentQueue<LatencyMeasurement> latencyMeasurements;
        private readonly Timer reportingTimer;
        private long totalBytesSent;
        private long totalBytesReceived;
        private long totalPacketsSent;
        private long totalPacketsReceived;
        private volatile int currentConnections;
        private volatile bool isEnabled;

        // Performance thresholds
        public double TargetThroughputKBps { get; set; } = 100.0; // KB/s
        public double TargetLatencyMs { get; set; } = 1.0; // milliseconds

        // Events for performance alerts
        public delegate void PerformanceAlert(string message, PerformanceMetric metric);
        public event PerformanceAlert? OnPerformanceAlert;

        public delegate void PerformanceReport(PerformanceStats stats);
        public event PerformanceReport? OnPerformanceReport;

        public TelnetPerformanceMonitor(int reportingIntervalSeconds = 10)
        {
            stopwatch = Stopwatch.StartNew();
            latencyMeasurements = new ConcurrentQueue<LatencyMeasurement>();

            // Setup periodic reporting
            reportingTimer = new Timer(GeneratePerformanceReport, null,
                TimeSpan.FromSeconds(reportingIntervalSeconds),
                TimeSpan.FromSeconds(reportingIntervalSeconds));

            isEnabled = true;
            Logger.Dbg("TelnetPerformanceMonitor: Started monitoring");
        }

        /// <summary>
        /// Record bytes sent
        /// </summary>
        public void RecordBytesSent(int bytes)
        {
            if (!isEnabled) return;

            Interlocked.Add(ref totalBytesSent, bytes);
            Interlocked.Increment(ref totalPacketsSent);
        }

        /// <summary>
        /// Record bytes received
        /// </summary>
        public void RecordBytesReceived(int bytes)
        {
            if (!isEnabled) return;

            Interlocked.Add(ref totalBytesReceived, bytes);
            Interlocked.Increment(ref totalPacketsReceived);
        }

        /// <summary>
        /// Record latency measurement
        /// </summary>
        public void RecordLatency(double latencyMs)
        {
            if (!isEnabled) return;

            var measurement = new LatencyMeasurement
            {
                TimestampMs = stopwatch.ElapsedMilliseconds,
                LatencyMs = latencyMs
            };

            latencyMeasurements.Enqueue(measurement);

            // Keep only recent measurements (last 1000)
            while (latencyMeasurements.Count > 1000)
            {
                latencyMeasurements.TryDequeue(out _);
            }

            // Check for latency alerts
            if (latencyMs > TargetLatencyMs * 2)
            {
                OnPerformanceAlert?.Invoke(
                    $"High latency detected: {latencyMs:F2}ms (target: {TargetLatencyMs:F2}ms)",
                    PerformanceMetric.Latency);
            }
        }

        /// <summary>
        /// Record connection state change
        /// </summary>
        public void RecordConnectionChange(int delta)
        {
            if (!isEnabled) return;

            Interlocked.Add(ref currentConnections, delta);

            if (currentConnections < 0)
            {
                Interlocked.Exchange(ref currentConnections, 0);
            }
        }

        /// <summary>
        /// Get current performance statistics
        /// </summary>
        public PerformanceStats GetCurrentStats()
        {
            var elapsedSeconds = stopwatch.Elapsed.TotalSeconds;
            if (elapsedSeconds == 0) elapsedSeconds = 1; // Avoid division by zero

            var stats = new PerformanceStats
            {
                ElapsedSeconds = elapsedSeconds,
                TotalBytesSent = totalBytesSent,
                TotalBytesReceived = totalBytesReceived,
                TotalPacketsSent = totalPacketsSent,
                TotalPacketsReceived = totalPacketsReceived,
                CurrentConnections = currentConnections,

                // Calculated metrics
                SendThroughputKBps = (totalBytesSent / elapsedSeconds) / 1024.0,
                ReceiveThroughputKBps = (totalBytesReceived / elapsedSeconds) / 1024.0,
                PacketsPerSecond = (totalPacketsSent + totalPacketsReceived) / elapsedSeconds
            };

            // Calculate latency statistics
            CalculateLatencyStats(ref stats);

            return stats;
        }

        private void CalculateLatencyStats(ref PerformanceStats stats)
        {
            var measurements = latencyMeasurements.ToArray();
            if (measurements.Length == 0)
            {
                stats.AverageLatencyMs = 0;
                stats.MinLatencyMs = 0;
                stats.MaxLatencyMs = 0;
                stats.Percentile95LatencyMs = 0;
                return;
            }

            // Calculate basic statistics
            double sum = 0;
            double min = double.MaxValue;
            double max = double.MinValue;

            foreach (var measurement in measurements)
            {
                sum += measurement.LatencyMs;
                if (measurement.LatencyMs < min) min = measurement.LatencyMs;
                if (measurement.LatencyMs > max) max = measurement.LatencyMs;
            }

            stats.AverageLatencyMs = sum / measurements.Length;
            stats.MinLatencyMs = min;
            stats.MaxLatencyMs = max;

            // Calculate 95th percentile
            Array.Sort(measurements, (a, b) => a.LatencyMs.CompareTo(b.LatencyMs));
            int p95Index = (int)Math.Ceiling(measurements.Length * 0.95) - 1;
            stats.Percentile95LatencyMs = measurements[Math.Max(0, p95Index)].LatencyMs;
        }

        private void GeneratePerformanceReport(object? state)
        {
            try
            {
                var stats = GetCurrentStats();

                // Check thresholds and generate alerts
                if (stats.SendThroughputKBps < TargetThroughputKBps * 0.8)
                {
                    OnPerformanceAlert?.Invoke(
                        $"Low send throughput: {stats.SendThroughputKBps:F1} KB/s (target: {TargetThroughputKBps:F1} KB/s)",
                        PerformanceMetric.Throughput);
                }

                if (stats.AverageLatencyMs > TargetLatencyMs * 1.5)
                {
                    OnPerformanceAlert?.Invoke(
                        $"High average latency: {stats.AverageLatencyMs:F2}ms (target: {TargetLatencyMs:F2}ms)",
                        PerformanceMetric.Latency);
                }

                // Fire report event
                OnPerformanceReport?.Invoke(stats);

                // Log summary
                Logger.Dbg($"TelnetPerformanceMonitor: TX={stats.SendThroughputKBps:F1}KB/s RX={stats.ReceiveThroughputKBps:F1}KB/s " +
                    $"Latency={stats.AverageLatencyMs:F2}ms Connections={stats.CurrentConnections}");
            }
            catch (Exception ex)
            {
                Logger.Log($"TelnetPerformanceMonitor report error: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        /// <summary>
        /// Enable or disable monitoring
        /// </summary>
        public void SetEnabled(bool enabled)
        {
            isEnabled = enabled;
            Logger.Dbg($"TelnetPerformanceMonitor: {(enabled ? "Enabled" : "Disabled")}");
        }

        /// <summary>
        /// Reset all statistics
        /// </summary>
        public void Reset()
        {
            Interlocked.Exchange(ref totalBytesSent, 0);
            Interlocked.Exchange(ref totalBytesReceived, 0);
            Interlocked.Exchange(ref totalPacketsSent, 0);
            Interlocked.Exchange(ref totalPacketsReceived, 0);
            Interlocked.Exchange(ref currentConnections, 0);

            // Clear latency measurements
            while (latencyMeasurements.TryDequeue(out _)) { }

            stopwatch.Restart();
            Logger.Dbg("TelnetPerformanceMonitor: Statistics reset");
        }

        public void Dispose()
        {
            isEnabled = false;
            reportingTimer?.Dispose();
            Logger.Dbg("TelnetPerformanceMonitor: Disposed");
        }

        private struct LatencyMeasurement
        {
            public long TimestampMs;
            public double LatencyMs;
        }
    }

    /// <summary>
    /// Performance statistics snapshot
    /// </summary>
    public struct PerformanceStats
    {
        public double ElapsedSeconds;
        public long TotalBytesSent;
        public long TotalBytesReceived;
        public long TotalPacketsSent;
        public long TotalPacketsReceived;
        public int CurrentConnections;

        // Calculated metrics
        public double SendThroughputKBps;
        public double ReceiveThroughputKBps;
        public double PacketsPerSecond;

        // Latency metrics
        public double AverageLatencyMs;
        public double MinLatencyMs;
        public double MaxLatencyMs;
        public double Percentile95LatencyMs;

        public override string ToString()
        {
            return $"TX: {SendThroughputKBps:F1} KB/s, RX: {ReceiveThroughputKBps:F1} KB/s, " +
                   $"Latency: {AverageLatencyMs:F2}ms (95th: {Percentile95LatencyMs:F2}ms), " +
                   $"Connections: {CurrentConnections}, Packets/s: {PacketsPerSecond:F1}";
        }
    }

    public enum PerformanceMetric
    {
        Throughput,
        Latency,
        Connections,
        PacketLoss
    }
}
