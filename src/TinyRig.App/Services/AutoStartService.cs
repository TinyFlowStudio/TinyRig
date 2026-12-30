using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace TinyRig.App.Services;

public sealed record AutoStartResult(bool Success, bool UsesScheduledTask, string Message);

/// <summary>
/// 开机自启服务：统一通过 Windows 任务计划程序（Task Scheduler）以最高权限创建启动项，
/// 避免普通注册表 Run 键被 requireAdministrator UAC 静默拦截。
/// </summary>
public sealed class AutoStartService
{
    public const string TaskName = "TinyRig";

    public AutoStartResult Apply(bool enabled, bool isAdministrator, string exePath)
    {
        if (!enabled)
        {
            if (isAdministrator)
            {
                _ = DeleteScheduledTask();
            }

            return new AutoStartResult(true, true, "已关闭开机自启（已清理任务计划项）。");
        }

        if (!isAdministrator)
        {
            return new AutoStartResult(
                false,
                true,
                "创建高权限开机自启任务需要管理员权限，请以管理员身份运行 TinyRig。");
        }

        if (!CreateScheduledTask(exePath, out var error))
        {
            return new AutoStartResult(false, true, $"创建任务计划失败：{error}");
        }

        return new AutoStartResult(
            true,
            true,
            "已通过任务计划程序注册高权限开机自启（登录后自动最小化到托盘）。");
    }

    private static bool CreateScheduledTask(string exePath, out string error)
    {
        var taskCommand = $"\"{exePath}\" --autostart";
        var arguments = new[]
        {
            "/Create", "/F", "/TN", TaskName, "/SC", "ONLOGON", "/RL", "HIGHEST", "/TR", taskCommand,
        };
        return RunSchtasks(arguments, out error);
    }

    private static bool DeleteScheduledTask()
        => RunSchtasks(new[] { "/Delete", "/F", "/TN", TaskName }, out _);

    private static bool RunSchtasks(IEnumerable<string> arguments, out string error)
    {
        error = string.Empty;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                error = "无法启动 schtasks.exe。";
                return false;
            }

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10_000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore.
                }

                error = "schtasks.exe 执行超时。";
                return false;
            }

            Task.WaitAll(stdout, stderr);
            if (process.ExitCode == 0)
            {
                return true;
            }

            var errText = stderr.Result.Trim();
            error = string.IsNullOrWhiteSpace(errText)
                ? $"schtasks.exe 退出码 {process.ExitCode}"
                : errText;
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
