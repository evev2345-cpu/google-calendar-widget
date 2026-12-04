using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DesktopCalendarGlass.Models;

namespace DesktopCalendarGlass.Services;

public sealed class GoogleCalendarService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly Dictionary<string, string> DefaultColors = new()
    {
        ["1"] = "#7986cb", ["2"] = "#33b679", ["3"] = "#8e24aa", ["4"] = "#e67c73",
        ["5"] = "#f6bf26", ["6"] = "#f4511e", ["7"] = "#039be5", ["8"] = "#616161",
        ["9"] = "#3f51b5", ["10"] = "#0b8043", ["11"] = "#d50000"
    };

    private readonly GoogleAuthService _auth;
    private readonly string _cachePath;
    public CalendarCacheData Cache { get; private set; } = new();

    public GoogleCalendarService(GoogleAuthService auth, string dataDir)
    {
        _auth = auth;
        _cachePath = Path.Combine(dataDir, "calendar_cache_v2.json");
        LoadCache();
    }

    private void LoadCache()
    {
        try
        {
            if (File.Exists(_cachePath))
            {
                var loaded = JsonSerializer.Deserialize<CalendarCacheData>(File.ReadAllText(_cachePath));
                if (loaded != null) Cache = loaded;
            }
        }
        catch { }
    }

    private void SaveCache()
    {
        try
        {
            var tmp = _cachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Cache, new JsonSerializerOptions { WriteIndented = false }));
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch { }
    }

    public void SetCalendarSelection(HashSet<string> selectedIds)
    {
        foreach (var c in Cache.Calendars)
            c.Selected = selectedIds.Contains(c.Id);
        SaveCache();
    }

    public async Task<(bool Ok, string Status)> SyncMonthRangeAsync(int year, int month, CancellationToken ct = default)
    {
        var accounts = _auth.ListAccountIds();
        if (accounts.Count == 0)
            return (false, "not_authenticated");

        var prevSelection = Cache.Calendars.ToDictionary(c => $"{c.AccountEmail}::{c.Id}", c => c.Selected);
        var newCalendars = new List<CalendarInfo>();
        var newEvents = new List<CalendarEvent>();

        var first = new DateTime(year, month, 1).AddDays(-7);
        var last = new DateTime(year, month, DateTime.DaysInMonth(year, month)).AddDays(14);
        var timeMin = new DateTimeOffset(first, TimeZoneInfo.Local.GetUtcOffset(first)).ToString("o", CultureInfo.InvariantCulture);
        var timeMax = new DateTimeOffset(last, TimeZoneInfo.Local.GetUtcOffset(last)).ToString("o", CultureInfo.InvariantCulture);

        foreach (var acc in accounts)
        {
            string token;
            try { token = await _auth.GetValidAccessTokenAsync(acc, ct); }
            catch (UnauthorizedAccessException) { return (false, "reauth_required"); }

            var cals = await FetchCalendarsAsync(token, acc, prevSelection, ct);
            newCalendars.AddRange(cals);

            foreach (var cal in cals.Where(c => c.Selected))
            {
                var evs = await FetchEventsAsync(token, cal, timeMin, timeMax, ct);
                newEvents.AddRange(evs);
            }
        }

        Cache = new CalendarCacheData
        {
            Calendars = newCalendars,
            Events = newEvents,
            LastSuccessAt = DateTimeOffset.UtcNow,
        };
        SaveCache();
        return (true, "connected");
    }

    public async Task CreateEventAsync(string calendarId, string title, string dateStr, bool isAllDay, string? startTime, string? endTime, CancellationToken ct = default)
    {
        var cal = Cache.Calendars.FirstOrDefault(c => c.Id == calendarId);
        var accountId = cal?.AccountEmail;
        if (string.IsNullOrEmpty(accountId))
            accountId = _auth.ListAccountIds().FirstOrDefault() ?? throw new UnauthorizedAccessException("Not authenticated");

        var token = await _auth.GetValidAccessTokenAsync(accountId, ct);
        var tz = TimeZoneInfo.Local.Id;
        if (!tz.Contains('/')) tz = "Asia/Seoul"; // Google API expects IANA timezone

        object startObj, endObj;
        if (isAllDay)
        {
            var d = DateOnly.Parse(dateStr, CultureInfo.InvariantCulture);
            startObj = new { date = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            endObj = new { date = d.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        }
        else
        {
            var st = string.IsNullOrWhiteSpace(startTime) ? "09:00" : startTime;
            var et = string.IsNullOrWhiteSpace(endTime) ? "10:00" : endTime;
            var endDate = dateStr;
            if (string.CompareOrdinal(et, st) <= 0)
                endDate = DateOnly.Parse(dateStr, CultureInfo.InvariantCulture).AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            startObj = new { dateTime = $"{dateStr}T{st}:00", timeZone = tz };
            endObj = new { dateTime = $"{endDate}T{et}:00", timeZone = tz };
        }

        var payload = JsonSerializer.Serialize(new { summary = title.Trim(), start = startObj, end = endObj });
        var url = $"https://www.googleapis.com/calendar/v3/calendars/{Uri.EscapeDataString(calendarId)}/events";
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await Http.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.Forbidden)
            throw new InvalidOperationException("scope_upgrade_required");
        resp.EnsureSuccessStatusCode();
    }

    public async Task DeleteEventAsync(string calendarId, string eventId, CancellationToken ct = default)
    {
        var cal = Cache.Calendars.FirstOrDefault(c => c.Id == calendarId);
        var accountId = cal?.AccountEmail ?? _auth.ListAccountIds().FirstOrDefault() ?? throw new UnauthorizedAccessException("Not authenticated");
        var token = await _auth.GetValidAccessTokenAsync(accountId, ct);
        var url = $"https://www.googleapis.com/calendar/v3/calendars/{Uri.EscapeDataString(calendarId)}/events/{Uri.EscapeDataString(eventId)}";
        using var req = new HttpRequestMessage(HttpMethod.Delete, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await Http.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.Forbidden)
            throw new InvalidOperationException("scope_upgrade_required");
        resp.EnsureSuccessStatusCode();
    }

    private static async Task<List<CalendarInfo>> FetchCalendarsAsync(
        string token, string accountEmail, Dictionary<string, bool> prevSelection, CancellationToken ct)
    {
        var list = new List<CalendarInfo>();
        string? pageToken = null;
        do
        {
            var url = "https://www.googleapis.com/calendar/v3/users/me/calendarList?showHidden=false" +
                      (pageToken != null ? $"&pageToken={Uri.EscapeDataString(pageToken)}" : "");
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await Http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("items", out var items))
            {
                foreach (var item in items.EnumerateArray())
                {
                    var id = item.GetProperty("id").GetString() ?? "";
                    var summary = item.TryGetProperty("summaryOverride", out var so) ? so.GetString()
                        : (item.TryGetProperty("summary", out var su) ? su.GetString() : "Calendar");
                    var bg = item.TryGetProperty("backgroundColor", out var bc) ? (bc.GetString() ?? "#60a5fa") : "#60a5fa";
                    var isPrimary = item.TryGetProperty("primary", out var pr) && pr.GetBoolean();
                    var defaultSel = !item.TryGetProperty("selected", out var sel) || sel.GetBoolean();
                    var key = $"{accountEmail}::{id}";
                    list.Add(new CalendarInfo
                    {
                        Id = id,
                        Summary = summary ?? "Calendar",
                        Color = bg,
                        IsPrimary = isPrimary,
                        Selected = prevSelection.TryGetValue(key, out var prev) ? prev : defaultSel,
                        AccountEmail = accountEmail,
                    });
                }
            }
            pageToken = doc.RootElement.TryGetProperty("nextPageToken", out var npt) ? npt.GetString() : null;
        } while (!string.IsNullOrEmpty(pageToken));
        return list;
    }

    private static async Task<List<CalendarEvent>> FetchEventsAsync(
        string token, CalendarInfo cal, string timeMin, string timeMax, CancellationToken ct)
    {
        var result = new List<CalendarEvent>();
        string? pageToken = null;
        do
        {
            var url = $"https://www.googleapis.com/calendar/v3/calendars/{Uri.EscapeDataString(cal.Id)}/events" +
                      $"?singleEvents=true&orderBy=startTime&maxResults=500" +
                      $"&timeMin={Uri.EscapeDataString(timeMin)}&timeMax={Uri.EscapeDataString(timeMax)}" +
                      (pageToken != null ? $"&pageToken={Uri.EscapeDataString(pageToken)}" : "");
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) break;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("items", out var items))
            {
                foreach (var item in items.EnumerateArray())
                {
                    if (item.TryGetProperty("status", out var st) && st.GetString() == "cancelled")
                        continue;

                    var id = item.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                    var title = item.TryGetProperty("summary", out var sumEl) ? (sumEl.GetString() ?? "") : "";
                    var loc = item.TryGetProperty("location", out var locEl) ? (locEl.GetString() ?? "") : "";
                    var color = cal.Color;
                    if (item.TryGetProperty("colorId", out var cidEl) && DefaultColors.TryGetValue(cidEl.GetString() ?? "", out var mapped))
                        color = mapped;

                    if (!item.TryGetProperty("start", out var startEl)) continue;
                    item.TryGetProperty("end", out var endEl);

                    if (startEl.TryGetProperty("date", out var startDateEl))
                    {
                        var sDate = DateOnly.Parse(startDateEl.GetString()!, CultureInfo.InvariantCulture);
                        var eDate = endEl.ValueKind == JsonValueKind.Object && endEl.TryGetProperty("date", out var endDateEl)
                            ? DateOnly.Parse(endDateEl.GetString()!, CultureInfo.InvariantCulture).AddDays(-1)
                            : sDate;
                        if (eDate < sDate) eDate = sDate;
                        int total = eDate.DayNumber - sDate.DayNumber + 1;
                        for (int d = 0; d < total; d++)
                        {
                            result.Add(new CalendarEvent
                            {
                                Id = id,
                                CalendarId = cal.Id,
                                CalendarName = cal.Summary,
                                InstanceDate = sDate.AddDays(d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                Title = title,
                                IsAllDay = true,
                                IsMultiDay = total > 1,
                                DayIndex = d + 1,
                                TotalDays = total,
                                Color = color,
                                Location = loc,
                            });
                        }
                    }
                    else if (startEl.TryGetProperty("dateTime", out var startDtEl))
                    {
                        var sDt = DateTimeOffset.Parse(startDtEl.GetString()!, CultureInfo.InvariantCulture).ToLocalTime();
                        var eDt = endEl.ValueKind == JsonValueKind.Object && endEl.TryGetProperty("dateTime", out var endDtEl)
                            ? DateTimeOffset.Parse(endDtEl.GetString()!, CultureInfo.InvariantCulture).ToLocalTime()
                            : sDt.AddHours(1);
                        result.Add(new CalendarEvent
                        {
                            Id = id,
                            CalendarId = cal.Id,
                            CalendarName = cal.Summary,
                            InstanceDate = sDt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            Title = title,
                            StartTime = sDt.ToString("HH:mm", CultureInfo.InvariantCulture),
                            EndTime = eDt.ToString("HH:mm", CultureInfo.InvariantCulture),
                            IsAllDay = false,
                            Color = color,
                            Location = loc,
                        });
                    }
                }
            }
            pageToken = doc.RootElement.TryGetProperty("nextPageToken", out var npt) ? npt.GetString() : null;
        } while (!string.IsNullOrEmpty(pageToken));
        return result;
    }
}
