using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace CaissaGame.Runtime;

/// <summary>
/// Debug-only frame and memory sampler. Enable with CAISSA_PERF_SAMPLE=1. It
/// records frame deltas, logs a periodic line, and prints p50/p95/p99 plus
/// managed/static memory at exit. It changes no game state.
/// </summary>
public partial class RuntimeTelemetry : Node
{
    private const int MaxSamples = 200_000;
    private readonly List<double> _frameMs = new(8192);
    private long _startedMs;
    private double _lastLogSeconds;

    public bool Enabled { get; private set; }

    public override void _Ready()
    {
        Enabled = OS.IsDebugBuild() &&
            System.Environment.GetEnvironmentVariable("CAISSA_PERF_SAMPLE") == "1";
        if (!Enabled)
        {
            SetProcess(false);
            return;
        }

        _startedMs = (long)Time.GetTicksMsec();
        GD.Print("runtime-telemetry: enabled");
    }

    public override void _Process(double delta)
    {
        if (!Enabled)
        {
            return;
        }

        if (_frameMs.Count < MaxSamples && double.IsFinite(delta) && delta >= 0)
        {
            _frameMs.Add(delta * 1000.0);
        }

        var elapsed = ((long)Time.GetTicksMsec() - _startedMs) / 1000.0;
        if (elapsed - _lastLogSeconds < 10.0)
        {
            return;
        }

        _lastLogSeconds = elapsed;
        GD.Print(
            $"runtime-telemetry: elapsed_s={elapsed:0.0} frames={_frameMs.Count} " +
            $"fps_now={Engine.GetFramesPerSecond():0.0} " +
            $"static_mb={Performance.GetMonitor(Performance.Monitor.MemoryStatic) / 1048576.0:0.0} " +
            $"managed_mb={GC.GetTotalMemory(false) / 1048576.0:0.0}");
    }

    public override void _ExitTree() => Report();

    /// <summary>Print one final summary; safe to call more than once.</summary>
    public void Report()
    {
        if (!Enabled || _frameMs.Count == 0)
        {
            return;
        }

        var sorted = _frameMs.OrderBy(value => value).ToArray();
        var elapsed = ((long)Time.GetTicksMsec() - _startedMs) / 1000.0;
        GD.Print(
            "runtime-telemetry: summary " +
            $"elapsed_s={elapsed.ToString("0.0", CultureInfo.InvariantCulture)} " +
            $"frames={sorted.Length} " +
            $"fps_avg={(sorted.Length / Math.Max(0.001, elapsed)).ToString("0.0", CultureInfo.InvariantCulture)} " +
            $"frame_ms_p50={Percentile(sorted, 0.50):0.00} " +
            $"frame_ms_p95={Percentile(sorted, 0.95):0.00} " +
            $"frame_ms_p99={Percentile(sorted, 0.99):0.00} " +
            $"frame_ms_max={sorted[^1]:0.00} " +
            $"static_mb={Performance.GetMonitor(Performance.Monitor.MemoryStatic) / 1048576.0:0.0} " +
            $"managed_mb={GC.GetTotalMemory(false) / 1048576.0:0.0}");
        Enabled = false;
    }

    private static double Percentile(IReadOnlyList<double> sorted, double fraction)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        var index = (int)Math.Round((sorted.Count - 1) * fraction);
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }
}
