using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace KaifaTools.SeasonFx;

/// <summary>Current weather at a point, reduced to what the effect needs.</summary>
public sealed class LiveWeather
{
    public int Code;
    public double TempC, PrecipMm, RainMm, SnowCm, WindKmh, WindDir, CloudPct;
    public bool IsDay = true;
    public string Time = "";
    public double Lat, Lon;

    public Season Effect;          // what to draw
    public float Density = 1f;     // light 0.5 … heavy 1.8
    public string Text = "";       // e.g. "小雨"

    /// <summary>Map a WMO weather code (Open-Meteo) to an effect, a strength and a Chinese description.</summary>
    public void Classify()
    {
        string name; Season eff = Season.None; float dens = 1f;
        switch (Code)
        {
            case 0: name = "晴"; break;
            case 1: name = "晴间多云"; break;
            case 2: name = "多云"; break;
            case 3: name = "阴"; break;
            case 45: case 48: name = "雾"; break;
            case 51: name = "毛毛雨"; eff = Season.Drizzle; dens = 0.6f; break;
            case 53: name = "毛毛雨"; eff = Season.Drizzle; dens = 1f; break;
            case 55: name = "较密毛毛雨"; eff = Season.Drizzle; dens = 1.4f; break;
            case 56: case 57: name = "冻毛毛雨"; eff = Season.Drizzle; dens = 1f; break;
            case 61: name = "小雨"; eff = Season.Summer; dens = 0.5f; break;
            case 63: name = "中雨"; eff = Season.Summer; dens = 1f; break;
            case 65: name = "大雨"; eff = Season.Summer; dens = 1.8f; break;
            case 66: case 67: name = "冻雨"; eff = Season.Summer; dens = 1f; break;
            case 71: name = "小雪"; eff = Season.Winter; dens = 0.5f; break;
            case 73: name = "中雪"; eff = Season.Winter; dens = 1f; break;
            case 75: name = "大雪"; eff = Season.Winter; dens = 1.8f; break;
            case 77: name = "米雪"; eff = Season.Winter; dens = 0.8f; break;
            case 80: name = "阵雨"; eff = Season.Summer; dens = 0.7f; break;
            case 81: name = "较强阵雨"; eff = Season.Summer; dens = 1.2f; break;
            case 82: name = "强阵雨"; eff = Season.Summer; dens = 1.8f; break;
            case 85: name = "阵雪"; eff = Season.Winter; dens = 0.8f; break;
            case 86: name = "强阵雪"; eff = Season.Winter; dens = 1.6f; break;
            case 95: name = "雷雨"; eff = Season.Summer; dens = 1.6f; break;
            case 96: case 99: name = "雷暴伴冰雹"; eff = Season.Summer; dens = 1.8f; break;
            default: name = "天气代码 " + Code; break;
        }
        // The measured amounts win over the code when they disagree (e.g. code says cloudy but it is snowing right now).
        if (eff == Season.None && SnowCm > 0.01) { eff = Season.Winter; dens = SnowCm > 0.3 ? 1.2f : 0.5f; name += "（有降雪）"; }
        else if (eff == Season.None && PrecipMm > 0.05) { eff = Season.Drizzle; dens = PrecipMm > 1 ? 1.4f : 0.7f; name += "（有降水）"; }
        Effect = eff; Density = dens; Text = name;
    }

    /// <summary>Slant of the streaks from the wind: 0 = straight down, positive = leaning left, negative = leaning right (a view facing north is assumed).</summary>
    public float WindSlant()
    {
        double s = Math.Min(0.4, WindKmh / 60.0 * 0.4);
        double toward = (WindDir + 180) * Math.PI / 180.0;
        return (float)(0.03 - s * Math.Sin(toward));
    }
}

/// <summary>Free Open-Meteo "current weather" call (no key). Used at most once every few minutes.</summary>
public static class WeatherFeed
{
    private static readonly HttpClient Http = MakeClient();

    private static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("THL-SeasonFx/0.3 (+https://tianheluo.com)");
        return c;
    }

    public static async System.Threading.Tasks.Task<LiveWeather> FetchAsync(double lat, double lon)
    {
        string url = string.Format(CultureInfo.InvariantCulture,
            "https://api.open-meteo.com/v1/forecast?latitude={0:0.####}&longitude={1:0.####}&current=temperature_2m,weather_code,precipitation,rain,snowfall,wind_speed_10m,wind_direction_10m,cloud_cover,is_day&timezone=auto",
            lat, lon);
        string json = await Http.GetStringAsync(url).ConfigureAwait(false);
        return Parse(json, lat, lon);
    }

    public static LiveWeather Parse(string json, double lat, double lon)
    {
        using var doc = JsonDocument.Parse(json);
        var cur = doc.RootElement.GetProperty("current");
        double D(string n) => cur.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        var w = new LiveWeather
        {
            Code = (int)D("weather_code"), TempC = D("temperature_2m"), PrecipMm = D("precipitation"), RainMm = D("rain"), SnowCm = D("snowfall"),
            WindKmh = D("wind_speed_10m"), WindDir = D("wind_direction_10m"), CloudPct = D("cloud_cover"), IsDay = D("is_day") > 0.5,
            Time = cur.TryGetProperty("time", out var t) ? t.GetString() ?? "" : "", Lat = lat, Lon = lon,
        };
        w.Classify();
        return w;
    }
}
