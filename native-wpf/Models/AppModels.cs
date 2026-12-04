using System.Text.Json.Serialization;

namespace DesktopCalendarGlass.Models;

public sealed class AppearanceSettings
{
    [JsonPropertyName("glass_opacity")]
    public int GlassOpacity { get; set; } = 28;

    [JsonPropertyName("glass_sheen")]
    public int GlassSheen { get; set; } = 75;

    [JsonPropertyName("glass_tone")]
    public string GlassTone { get; set; } = "dark";

    [JsonPropertyName("glass_style")]
    public string GlassStyle { get; set; } = "liquid";

    [JsonPropertyName("ui_text_scale")]
    public int UiTextScale { get; set; } = 100;

    [JsonPropertyName("event_text_scale")]
    public int EventTextScale { get; set; } = 100;

    [JsonPropertyName("auto_text_scale")]
    public bool AutoTextScale { get; set; } = false;

    [JsonPropertyName("language")]
    public string Language { get; set; } = "auto";
}

public sealed class WindowGeometry
{
    [JsonPropertyName("x")]
    public int X { get; set; } = 192;

    [JsonPropertyName("y")]
    public int Y { get; set; } = 72;

    [JsonPropertyName("width")]
    public int Width { get; set; } = 1440;

    [JsonPropertyName("height")]
    public int Height { get; set; } = 820;
}

public sealed class CalendarInfo
{
    public string Id { get; set; } = "";
    public string Summary { get; set; } = "Calendar";
    public string Color { get; set; } = "#60a5fa";
    public bool IsPrimary { get; set; }
    public bool Selected { get; set; } = true;
    public string AccountEmail { get; set; } = "";
    public override string ToString() => Summary;
}

public sealed class CalendarEvent
{
    public string Id { get; set; } = "";
    public string CalendarId { get; set; } = "";
    public string CalendarName { get; set; } = "";
    public string InstanceDate { get; set; } = ""; // YYYY-MM-DD
    public string Title { get; set; } = "";
    public string StartTime { get; set; } = "";
    public string EndTime { get; set; } = "";
    public bool IsAllDay { get; set; }
    public bool IsMultiDay { get; set; }
    public int DayIndex { get; set; } = 1;
    public int TotalDays { get; set; } = 1;
    public string Color { get; set; } = "#60a5fa";
    public string Location { get; set; } = "";
}

public sealed class CalendarCacheData
{
    public List<CalendarInfo> Calendars { get; set; } = new();
    public List<CalendarEvent> Events { get; set; } = new();
    public DateTimeOffset? LastSuccessAt { get; set; }
}

public sealed class OAuthTokenEntry
{
    public string AccountId { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public List<string> Scopes { get; set; } = new();
}
