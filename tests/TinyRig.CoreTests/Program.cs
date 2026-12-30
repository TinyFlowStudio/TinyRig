using System.Security.Cryptography;
using TinyRig.Core.Abstractions;
using TinyRig.Core.Backends.ThinkPad;
using TinyRig.Core.Backends.Universal;
using TinyRig.Core.Control;
using TinyRig.Core.Models;
using TinyRig.Core.StressTest;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    public static async Task<int> Main()
    {
        Run("SmartCurve hysteresis rising and falling", TestSmartCurveHysteresis);
        Run("UniversalFanBackend maps levels to PWM percent", TestUniversalPwmMapping);
        Run("PowerPreset validation enforces bounds", TestPowerPresetValidation);
        Run("AppSettings normalization restores defaults", TestAppSettingsNormalization);
        Run("PawnIO official module SHA-256 verification", TestOfficialModulesPresentAndValid);
        await RunAsync("FanControlEngine high-temp failsafe restores BIOS", TestHighTempFailsafeAsync);
        await RunAsync("FanControlEngine sensor fault locks and restores BIOS", TestSensorFaultFailsafeAsync);
        await RunAsync("CpuStressService timed run completes and reports score", TestStressTimedAsync);

        Console.WriteLine($"TinyRig.CoreTests: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"  [PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
        }
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"  [PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void TestSmartCurveHysteresis()
    {
        var rules = new List<SmartRule>
        {
            new() { Enabled = true, ThresholdCelsius = 45, Action = FanSetting.Level(1) },
            new() { Enabled = true, ThresholdCelsius = 55, Action = FanSetting.Level(2) },
        };
        var curve = new SmartCurveController();
        Assert(curve.Evaluate(56, rules, 3).Action == FanSetting.Level(2), "Expected immediate step up to L2.");
        Assert(curve.Evaluate(53, rules, 3).Action == FanSetting.Level(2), "Expected hysteresis hold at 53C.");
        Assert(curve.Evaluate(51.5, rules, 3).Action == FanSetting.Level(1), "Expected step down to L1 below 52C.");
    }

    private static void TestUniversalPwmMapping()
    {
        Assert(Math.Abs(UniversalFanBackend.LevelToPercent(FanSetting.Level(0)) - 0f) < 0.01f, "L0 -> 0%.");
        Assert(Math.Abs(UniversalFanBackend.LevelToPercent(FanSetting.Level(3)) - 45f) < 0.01f, "L3 -> 45%.");
        Assert(Math.Abs(UniversalFanBackend.LevelToPercent(FanSetting.FullSpeed) - 100f) < 0.01f, "FullSpeed -> 100%.");
    }

    private static void TestPowerPresetValidation()
    {
        var builtIns = PowerPreset.CreateBuiltIns();
        Assert(builtIns.Count == 3, "Expected 3 built-in presets.");
        foreach (var p in builtIns)
        {
            Assert(PowerPreset.Validate(p) is null, $"Built-in preset {p.Name} should be valid.");
        }

        var invalid = builtIns[0].Clone();
        invalid.SustainedWatts = 250;
        Assert(PowerPreset.Validate(invalid) is not null, "Sustained > MaxWatts must fail validation.");

        var inverted = builtIns[0].Clone();
        inverted.SustainedWatts = 40;
        inverted.SlowPptWatts = 30;
        Assert(PowerPreset.Validate(inverted) is not null, "SlowPPT < Sustained must fail validation.");
    }

    private static void TestAppSettingsNormalization()
    {
        var settings = new AppSettings
        {
            PollingIntervalMs = 123,
            SafetyThresholdCelsius = 200,
            SmartRules = new List<SmartRule>(),
            PowerPresets = new List<PowerPreset>(),
            StressThermalCutoffCelsius = 30,
        };
        settings.Normalize();
        Assert(settings.SafetyThresholdCelsius == 100, "Safety threshold clamped to 100.");
        Assert(settings.SmartRules.Count > 0 && settings.SmartRules.Any(r => r.Enabled), "Default rules restored.");
        Assert(settings.PowerPresets.Count == 3, "Built-in power presets restored.");
        Assert(settings.StressThermalCutoffCelsius == 70, "Stress cutoff clamped to 70.");
    }

    private static void TestOfficialModulesPresentAndValid()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var modulesDir = Path.Combine(repoRoot, "modules");
        var tp = Path.Combine(modulesDir, ThinkPadBackend.LpcThinkpadEcFile);
        var acpi = Path.Combine(modulesDir, ThinkPadBackend.LpcAcpiEcFile);
        Assert(File.Exists(tp) && File.Exists(acpi), $"PawnIO modules missing in {modulesDir}.");
        Assert(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(tp))) == "54BBF7F10D3511ABFFF167597485926DDF1587045F6AE849671CFAA85F97A1DB", "LpcThinkpadEC hash mismatch.");
        Assert(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(acpi))) == "C38FD116E7AFF4D1FDB0A494E296BE0A6708E5A22FC72F14587442FB7F8F7906", "LpcACPIEC hash mismatch.");
    }

    private static async Task TestHighTempFailsafeAsync()
    {
        var temp = new TestTempProvider(60);
        var fan = new TestFanController();
        var bundle = new BackendBundle(BackendKind.ThinkPadEc, "Test", "Test", null, temp, fan);
        var settings = new AppSettings { SafetyThresholdCelsius = 85, SafetyRecoveryDeltaCelsius = 5 };
        using var engine = new FanControlEngine(bundle, settings, startInBiosAuto: true);

        await engine.PollOnceAsync();
        var sw = await engine.SetModeAsync(FanControlMode.Smart);
        Assert(sw.Success && engine.Mode == FanControlMode.Smart, "Should enter Smart mode.");

        temp.Value = 90;
        await engine.PollOnceAsync();
        Assert(engine.Protection == ProtectionReason.HighTemperature, "High temperature protection must trigger.");
        Assert(engine.Mode == FanControlMode.BiosAuto, "Mode must revert to BiosAuto.");
        Assert(fan.RestoreBiosCount > 0, "RestoreBios must be called.");
    }

    private static async Task TestSensorFaultFailsafeAsync()
    {
        var temp = new TestTempProvider(55);
        var fan = new TestFanController();
        var bundle = new BackendBundle(BackendKind.ThinkPadEc, "Test", "Test", null, temp, fan);
        using var engine = new FanControlEngine(bundle, new AppSettings(), startInBiosAuto: true);

        await engine.PollOnceAsync();
        await engine.SetModeAsync(FanControlMode.Manual);
        temp.ShouldThrow = true;

        await engine.PollOnceAsync();
        await engine.PollOnceAsync();
        await engine.PollOnceAsync();
        Assert(engine.Protection == ProtectionReason.SensorFault, "SensorFault protection must trigger after 3 failures.");
        Assert(engine.Mode == FanControlMode.BiosAuto, "Must revert to BiosAuto.");
    }

    private static async Task TestStressTimedAsync()
    {
        using var stress = new CpuStressService();
        StressProgressSnapshot? final = null;
        var done = new TaskCompletionSource();
        stress.ProgressUpdated += s =>
        {
            final = s;
            if (!s.IsRunning)
            {
                done.TrySetResult();
            }
        };

        stress.Start(StressMode.SingleThread, StressDurationKind.Timed, TimeSpan.FromMilliseconds(700), 99, () => 50);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert(final is not null && !final.IsRunning && final.Score > 0, "Expected timed benchmark to finish with score > 0.");
    }

    private sealed class TestTempProvider : ITemperatureProvider
    {
        public TestTempProvider(double value) => Value = value;
        public double Value { get; set; }
        public bool ShouldThrow { get; set; }
        public string Name => "TestTemp";
        public IReadOnlyList<TemperatureReading> Read()
        {
            if (ShouldThrow) throw new InvalidOperationException("Simulated sensor failure");
            return new[] { new TemperatureReading("cpu", "CPU", SensorRole.Cpu, Value) };
        }
        public void Dispose() { }
    }

    private sealed class TestFanController : IFanController
    {
        public int RestoreBiosCount { get; private set; }
        public string Name => "TestFan";
        public FanControllerCapabilities Capabilities => FanControllerCapabilities.ThinkPad;
        public FanState ReadState() => new(2000, true, null);
        public void Apply(FanSetting setting) { }
        public void RestoreBios() => RestoreBiosCount++;
        public void Dispose() { }
    }
}
