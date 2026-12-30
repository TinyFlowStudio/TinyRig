using System;
using TinyRig.Core.Models;

namespace TinyRig.App.Services;

/// <summary>轻量的运行时本地化字符串表（简体中文 / English）。</summary>
public sealed class LocalizationService
{
    private AppLanguage _language = AppLanguage.ZhCn;

    public AppLanguage Language
    {
        get => _language;
        set
        {
            if (_language == value)
            {
                return;
            }

            _language = value;
            LanguageChanged?.Invoke(value);
        }
    }

    public event Action<AppLanguage>? LanguageChanged;

    public bool IsEnglish => _language == AppLanguage.EnUs;

    public string NavFan => IsEnglish ? "Fan Control" : "风扇控制";
    public string NavMonitor => IsEnglish ? "Monitor" : "硬件监控";
    public string NavPower => IsEnglish ? "Power Limits" : "功耗预设";
    public string NavSpecs => IsEnglish ? "Specs & Stress" : "硬件与压测";
    public string NavSettings => IsEnglish ? "Settings" : "设置";
}
