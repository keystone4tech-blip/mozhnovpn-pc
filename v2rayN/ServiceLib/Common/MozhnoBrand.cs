namespace ServiceLib.Common;

/// <summary>
/// Branding rules for the MozhnoVPN desktop client, mirrored from the Android TV / mobile UI
/// (TvBrandSpec.kt, HeroShieldSpec.kt): server labels (flag / country / city), ping colour,
/// "best" server, traffic formatting and the "renew" visibility rule.
/// </summary>
public static class MozhnoBrand
{
    // ── Palette (dark theme; light theme comes from the Semi resource dictionaries) ──
    public const string Bg = "#0E1218";
    public const string Card = "#12141D";
    public const string Gold = "#FEC901";
    public const string GoldLight = "#FFE066";
    public const string Text = "#F8FAFC";
    public const string TextMuted = "#94A3B8";
    public const string Green = "#34D399";
    public const string PingRed = "#F87171";
    public const string OnGold = "#14161E";

    private static readonly string[] Separators = [" · ", " • ", " | ", " / ", " — ", " – ", " - ", ", "];

    public sealed record ServerLabel(string Flag, string Title, string City);

    /// <summary>«🇳🇱 Нидерланды · Амстердам» → флаг, страна, город.</summary>
    public static ServerLabel SplitServer(string? remarks)
    {
        var raw = (remarks ?? string.Empty).Trim();
        var flag = string.Empty;
        if (raw.Length >= 4 && IsRegionalIndicator(raw, 0) && IsRegionalIndicator(raw, 2))
        {
            flag = raw[..4];
            raw = raw[4..].Trim();
        }
        // Some panels give «Netherlands|Amsterdam» or «NL · Amsterdam».
        foreach (var sep in Separators)
        {
            var index = raw.IndexOf(sep, StringComparison.Ordinal);
            if (index > 0)
            {
                var title = raw[..index].Trim();
                var tail = raw[(index + sep.Length)..].Trim();
                if (title.Length > 0)
                {
                    if (flag.Length == 0)
                    {
                        var code = FlagFromName(title);
                        if (code.Length > 0)
                        {
                            flag = code;
                        }
                    }
                    return new ServerLabel(flag, title, tail);
                }
            }
        }
        if (flag.Length == 0)
        {
            flag = FlagFromName(raw);
        }
        return new ServerLabel(flag, raw, string.Empty);
    }

    /// <summary>Региональный индикатор в UTF-16: суррогатная пара 0xD83C + 0xDDE6..0xDDFF.</summary>
    private static bool IsRegionalIndicator(string s, int i) =>
        i + 1 < s.Length
        && s[i] == '\uD83C'
        && s[i + 1] >= '\uDDE6'
        && s[i + 1] <= '\uDDFF';

    private static readonly (string[] Keys, string Flag)[] FlagMap =
    [
        (["нидерланд", "netherland", "holland", "nl"], "🇳🇱"),
        (["герман", "german", "deutsch", "de"], "🇩🇪"),
        (["финлянд", "finland", "fi"], "🇫🇮"),
        (["швец", "sweden", "se"], "🇸🇪"),
        (["турц", "turkey", "türkiye", "turkiye", "tr"], "🇹🇷"),
        (["сша", "usa", "united states", "america", "us"], "🇺🇸"),
        (["росс", "russia", "ru", "москв"], "🇷🇺"),
        (["франц", "france", "fr"], "🇫🇷"),
        (["великобритан", "англи", "united kingdom", "britain", "uk", "gb"], "🇬🇧"),
        (["польш", "poland", "pl"], "🇵🇱"),
        (["эстон", "estonia", "ee"], "🇪🇪"),
        (["латв", "latvia", "lv"], "🇱🇻"),
        (["литв", "lithuania", "lt"], "🇱🇹"),
        (["казах", "kazakh", "kz"], "🇰🇿"),
        (["япон", "japan", "jp"], "🇯🇵"),
        (["сингапур", "singapore", "sg"], "🇸🇬"),
        (["гонконг", "hong kong", "hk"], "🇭🇰"),
        (["корея", "korea", "kr"], "🇰🇷"),
        (["канад", "canada", "ca"], "🇨🇦"),
        (["итал", "italy", "it"], "🇮🇹"),
        (["испан", "spain", "es"], "🇪🇸"),
        (["швейцар", "switzerland", "ch"], "🇨🇭"),
        (["австр", "austria", "at"], "🇦🇹"),
        (["чех", "czech", "cz"], "🇨🇿"),
        (["румын", "romania", "ro"], "🇷🇴"),
        (["болгар", "bulgaria", "bg"], "🇧🇬"),
        (["серби", "serbia", "rs"], "🇷🇸"),
        (["армен", "armenia", "am"], "🇦🇲"),
        (["грузи", "georgia", "ge"], "🇬🇪"),
        (["израил", "israel", "il"], "🇮🇱"),
        (["оаэ", "эмират", "uae", "emirates", "ae"], "🇦🇪"),
        (["индия", "india", "in"], "🇮🇳"),
        (["австрал", "australia", "au"], "🇦🇺"),
        (["бразил", "brazil", "br"], "🇧🇷"),
        (["молдов", "moldova", "md"], "🇲🇩"),
        (["беларус", "belarus", "by"], "🇧🇾"),
        (["украин", "ukraine", "ua"], "🇺🇦"),
    ];

    private static string FlagFromName(string name)
    {
        var lower = name.ToLowerInvariant();
        foreach (var (keys, flag) in FlagMap)
        {
            foreach (var key in keys)
            {
                if (key.Length <= 3)
                {
                    if (lower == key)
                    {
                        return flag;
                    }
                }
                else if (lower.Contains(key, StringComparison.Ordinal))
                {
                    return flag;
                }
            }
        }
        return string.Empty;
    }

    public enum PingTone { Good, Mid, Slow, Bad, Unknown }

    /// <summary>≤50 мс — зелёный, ≤100 — золото, >100 — серый, &lt;0 — красный, 0 — нет замера.</summary>
    public static PingTone PingToneOf(int delay)
    {
        if (delay < 0)
        {
            return PingTone.Bad;
        }
        if (delay == 0)
        {
            return PingTone.Unknown;
        }
        if (delay <= 50)
        {
            return PingTone.Good;
        }
        if (delay <= 100)
        {
            return PingTone.Mid;
        }
        return PingTone.Slow;
    }

    public static string PingColorHex(int delay) => PingToneOf(delay) switch
    {
        PingTone.Good => Green,
        PingTone.Mid => Gold,
        PingTone.Slow => TextMuted,
        PingTone.Bad => PingRed,
        _ => TextMuted,
    };

    public static string FormatPing(int delay) => delay switch
    {
        <= 0 => "—",
        _ => $"{delay} мс",
    };

    public static string FormatTraffic(double gb)
    {
        if (gb < 0)
        {
            return "0 ГБ";
        }
        var text = gb >= 100 ? gb.ToString("0") : gb.ToString("0.#");
        return $"{text.Replace('.', ',')} ГБ";
    }

    public static double TrafficFraction(double usedGb, double limitGb)
    {
        if (limitGb <= 0)
        {
            return 0;
        }
        return Math.Clamp(usedGb / limitGb, 0, 1);
    }

    /// <summary>«Продлить» показываем для триала, истекшей подписки и когда осталось ≤ 3 дней.</summary>
    public static bool ShowRenew(string? status, bool isTrial, int daysLeft)
    {
        var st = (status ?? string.Empty).ToLowerInvariant();
        if (st is "trial" || st is "expired" || st == "none")
        {
            return true;
        }
        if (isTrial)
        {
            return true;
        }
        return st == "active" && daysLeft <= 3;
    }

    public static string DaysWord(int n)
    {
        var mod10 = n % 10;
        var mod100 = n % 100;
        if (mod10 == 1 && mod100 != 11)
        {
            return "день";
        }
        if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14)
        {
            return "дня";
        }
        return "дней";
    }

    public static string FormatSession(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }
        return $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    public static string FormatExpire(string? expiresAt)
    {
        if (expiresAt.IsNullOrEmpty())
        {
            return string.Empty;
        }
        if (DateTimeOffset.TryParse(expiresAt, out var dto))
        {
            return dto.ToLocalTime().ToString("dd.MM.yyyy");
        }
        return string.Empty;
    }
}
