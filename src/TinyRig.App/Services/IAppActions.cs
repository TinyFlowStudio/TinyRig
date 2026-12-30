using System.Threading.Tasks;
using TinyRig.Core.Models;

namespace TinyRig.App.Services;

public interface IAppActions
{
    Task ShowMessageAsync(string title, string message);

    void OpenDataFolder();

    Task<AutoStartResult> SetAutoStartAsync(bool enabled);

    void PersistSettings(AppSettings settings);

    void ApplyTheme(ThemePreference preference);

    void ApplyLanguage(AppLanguage language);

    void UpdateMonitorPollingInterval(int intervalMs);

    void UpdateTrayPinnedSummary(string summary);
}
