using System.Globalization;
using System.IO;
using System.Text.Json;

namespace DesktopCalendarGlass.Services;

public sealed class I18nService
{
    private readonly Dictionary<string, Dictionary<string, string>> _bundles = new();
    public string Mode { get; private set; } = "auto";
    public string ActiveLang { get; private set; } = "en";
    public CultureInfo ActiveCulture => ActiveLang == "ko" ? new CultureInfo("ko-KR") : new CultureInfo("en-US");

    public I18nService(string baseDir)
    {
        LoadBundle("ko", Path.Combine(baseDir, "locales", "ko.json"));
        LoadBundle("en", Path.Combine(baseDir, "locales", "en.json"));
        SetLanguage("auto");
    }

    private void LoadBundle(string lang, string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict != null)
                {
                    _bundles[lang] = dict;
                    return;
                }
            }
        }
        catch { }
        _bundles[lang] = new Dictionary<string, string>();
    }

    public void SetLanguage(string mode)
    {
        Mode = mode is "ko" or "en" ? mode : "auto";
        if (Mode is "ko" or "en")
        {
            ActiveLang = Mode;
        }
        else
        {
            var ui = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            ActiveLang = ui == "ko" ? "ko" : "en";
        }
    }

    public string T(string key, Dictionary<string, string>? vars = null)
    {
        string? val = null;
        if (_bundles.TryGetValue(ActiveLang, out var dict) && dict.TryGetValue(key, out var found))
            val = found;
        else if (_bundles.TryGetValue("en", out var en) && en.TryGetValue(key, out var enFound))
            val = enFound;

        var result = val ?? key;
        if (vars != null)
        {
            foreach (var kv in vars)
                result = result.Replace("{" + kv.Key + "}", kv.Value ?? "");
        }
        return result;
    }

    public string FormatMonthTitle(int year, int month)
    {
        var dt = new DateTime(year, month, 1);
        return ActiveLang == "ko"
            ? $"{year}년 {month}월"
            : dt.ToString("MMMM yyyy", ActiveCulture);
    }

    public string FormatWeekdayShort(DayOfWeek dow)
    {
        // 2026-11-29 is Sunday
        var dt = new DateTime(2026, 11, 29).AddDays((int)dow);
        return dt.ToString("ddd", ActiveCulture);
    }

    public string FormatLiveDate(DateTime dt)
    {
        return ActiveLang == "ko"
            ? $"{dt:yyyy. MM. dd} ({FormatWeekdayShort(dt.DayOfWeek)})"
            : dt.ToString("ddd, MMM d, yyyy", ActiveCulture);
    }

    public string FormatPopoverDate(DateTime dt)
    {
        return ActiveLang == "ko"
            ? $"{dt.Year}년 {dt.Month}월 {dt.Day}일 ({FormatWeekdayShort(dt.DayOfWeek)})"
            : dt.ToString("dddd, MMMM d, yyyy", ActiveCulture);
    }

    public string FormatLastSync(DateTimeOffset? ts)
    {
        if (ts == null) return T("last_sync_empty");
        var local = ts.Value.ToLocalTime();
        var formatted = ActiveLang == "ko"
            ? local.ToString("MM. dd. HH:mm", ActiveCulture)
            : local.ToString("MMM d, HH:mm", ActiveCulture);
        return T("last_sync", new() { ["time"] = formatted });
    }
}
