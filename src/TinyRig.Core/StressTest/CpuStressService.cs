using System.Diagnostics;
using System.Security.Cryptography;
using TinyRig.Core.Models;

namespace TinyRig.Core.StressTest;

/// <summary>
/// CPU 压力测试与基准跑分服务：支持单核/多核、持续/定时模式、实时进度/得分与高温自动熔断。
/// </summary>
public sealed class CpuStressService : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _runTask;
    private volatile bool _isRunning;
    private double _thermalCutoffCelsius = 92;
    private Func<double?>? _temperatureReader;

    public event Action<StressProgressSnapshot>? ProgressUpdated;

    public bool IsRunning => _isRunning;

    public void Start(
        StressMode mode,
        StressDurationKind durationKind,
        TimeSpan? targetDuration,
        double thermalCutoffCelsius,
        Func<double?> temperatureReader)
    {
        Stop();
        lock (_gate)
        {
            _thermalCutoffCelsius = Math.Clamp(thermalCutoffCelsius, 70, 100);
            _temperatureReader = temperatureReader;
            _cts = new CancellationTokenSource();
            _isRunning = true;
            var token = _cts.Token;
            var duration = durationKind == StressDurationKind.Timed
                ? targetDuration ?? TimeSpan.FromSeconds(30)
                : (TimeSpan?)null;

            _runTask = Task.Run(() => ExecuteStress(mode, durationKind, duration, token), token);
        }
    }

    public void UpdateThermalCutoff(double thermalCutoffCelsius)
    {
        Volatile.Write(ref _thermalCutoffCelsius, Math.Clamp(thermalCutoffCelsius, 70, 100));
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Task? runTask;
        lock (_gate)
        {
            cts = _cts;
            runTask = _runTask;
            _cts = null;
            _runTask = null;
        }

        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            runTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Expected on cancel.
        }
        finally
        {
            cts.Dispose();
            _isRunning = false;
        }
    }

    public void Dispose() => Stop();

    private void ExecuteStress(
        StressMode mode,
        StressDurationKind durationKind,
        TimeSpan? targetDuration,
        CancellationToken token)
    {
        var threadCount = mode == StressMode.SingleThread
            ? 1
            : Math.Max(1, Environment.ProcessorCount);

        long totalOps = 0;
        var stoppedByThermal = false;
        var sw = Stopwatch.StartNew();

        var workerCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        var workers = new List<Thread>(threadCount);

        for (var i = 0; i < threadCount; i++)
        {
            var workerIndex = i;
            var thread = new Thread(() => StressWorker(workerIndex, workerCts.Token, ref totalOps))
            {
                IsBackground = true,
                Name = $"TinyRig-Stress-{workerIndex}",
                Priority = ThreadPriority.BelowNormal,
            };
            workers.Add(thread);
            thread.Start();
        }

        try
        {
            while (!workerCts.IsCancellationRequested)
            {
                Thread.Sleep(250);
                var elapsed = sw.Elapsed;
                var currentOps = Interlocked.Read(ref totalOps);
                var opsPerSec = elapsed.TotalSeconds > 0.05 ? currentOps / elapsed.TotalSeconds : 0;
                var score = Math.Round(opsPerSec / 10.0, 1);

                var currentTemp = _temperatureReader?.Invoke();
                var cutoff = Volatile.Read(ref _thermalCutoffCelsius);
                if (currentTemp.HasValue && currentTemp.Value >= cutoff)
                {
                    stoppedByThermal = true;
                    workerCts.Cancel();
                    Emit(new StressProgressSnapshot(
                        false,
                        mode,
                        durationKind,
                        elapsed,
                        targetDuration,
                        score,
                        opsPerSec,
                        StoppedByThermalCutoff: true,
                        StatusMessage: $"触发高温熔断保护（{currentTemp.Value:0.0}°C ≥ {cutoff:0}°C），压测已自动停止。"));
                    break;
                }

                if (targetDuration.HasValue && elapsed >= targetDuration.Value)
                {
                    workerCts.Cancel();
                    Emit(new StressProgressSnapshot(
                        false,
                        mode,
                        durationKind,
                        targetDuration.Value,
                        targetDuration,
                        score,
                        opsPerSec,
                        StoppedByThermalCutoff: false,
                        StatusMessage: $"基准测试完成，得分 {score:0.0} pts。"));
                    break;
                }

                Emit(new StressProgressSnapshot(
                    true,
                    mode,
                    durationKind,
                    elapsed,
                    targetDuration,
                    score,
                    opsPerSec,
                    StoppedByThermalCutoff: false,
                    StatusMessage: mode == StressMode.MultiThread
                        ? $"多核压测运行中（{threadCount} 线程）…"
                        : "单核压测运行中…"));
            }
        }
        finally
        {
            workerCts.Cancel();
            foreach (var w in workers)
            {
                w.Join(TimeSpan.FromMilliseconds(500));
            }

            workerCts.Dispose();
            sw.Stop();
            _isRunning = false;

            if (!stoppedByThermal && token.IsCancellationRequested)
            {
                var finalOps = Interlocked.Read(ref totalOps);
                var opsPerSec = sw.Elapsed.TotalSeconds > 0.05 ? finalOps / sw.Elapsed.TotalSeconds : 0;
                Emit(new StressProgressSnapshot(
                    false,
                    mode,
                    durationKind,
                    sw.Elapsed,
                    targetDuration,
                    Math.Round(opsPerSec / 10.0, 1),
                    opsPerSec,
                    StoppedByThermalCutoff: false,
                    StatusMessage: "已手动停止压力测试。"));
            }
        }
    }

    private static void StressWorker(int seed, CancellationToken token, ref long totalOps)
    {
        var buffer = new byte[64];
        var hashOut = new byte[32];
        var x = 1.000123456789 + seed * 0.001;
        long localOps = 0;

        while (!token.IsCancellationRequested)
        {
            // Mixed floating-point + integer SHA256 workload to load both FPU and ALU.
            for (var i = 0; i < 64; i++)
            {
                x = Math.Sqrt(x * 1.000001 + 3.1415926535) + Math.Sin(x);
                if (x > 1e6)
                {
                    x = 1.000123456789;
                }
            }

            BitConverter.TryWriteBytes(buffer, x);
            SHA256.HashData(buffer, hashOut);
            localOps += 1;
            if ((localOps & 0xFF) == 0)
            {
                Interlocked.Add(ref totalOps, 256);
            }
        }

        var remainder = localOps & 0xFF;
        if (remainder > 0)
        {
            Interlocked.Add(ref totalOps, remainder);
        }
    }

    private void Emit(StressProgressSnapshot snapshot)
    {
        try
        {
            ProgressUpdated?.Invoke(snapshot);
        }
        catch
        {
            // Keep worker safe from UI callback exceptions.
        }
    }
}
