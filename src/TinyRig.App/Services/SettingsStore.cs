using System;
using System.IO;
using System.Text;
using TinyRig.Core.Models;

namespace TinyRig.App.Services;

public sealed class SettingsStore
{
    public SettingsStore(string? dataDirectory = null)
    {
        DataDirectory = dataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TinyRig");
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        LogDirectory = Path.Combine(DataDirectory, "logs");
    }

    public string DataDirectory { get; }

    public string SettingsPath { get; }

    public string LogDirectory { get; }

    public (AppSettings Settings, string? Warning) Load()
    {
        if (!File.Exists(SettingsPath))
        {
            var fresh = new AppSettings();
            fresh.Normalize();
            return (fresh, null);
        }

        try
        {
            var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
            return (AppSettingsJson.Deserialize(json), null);
        }
        catch (Exception ex)
        {
            string? backupName = null;
            try
            {
                Directory.CreateDirectory(DataDirectory);
                var backupPath = Path.Combine(DataDirectory, $"settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                File.Move(SettingsPath, backupPath, overwrite: true);
                backupName = Path.GetFileName(backupPath);
            }
            catch
            {
                // Keep loading defaults even if backup fails.
            }

            var fallback = new AppSettings();
            fallback.Normalize();
            var backupNote = backupName is null ? string.Empty : $"原文件已备份为 {backupName}。";
            return (fallback, $"配置文件无法解析，已恢复默认配置（{ex.Message}）。{backupNote}");
        }
    }

    public bool Save(AppSettings settings, out string error)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var json = AppSettingsJson.Serialize(settings);
            var tempPath = SettingsPath + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, SettingsPath, overwrite: true);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
