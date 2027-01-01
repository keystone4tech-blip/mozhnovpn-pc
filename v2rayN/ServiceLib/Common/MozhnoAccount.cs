using System.Net.Http;

namespace ServiceLib.Common;

/// <summary>Аккаунт/подписка по данным `POST /api/app/bootstrap` (как в мобильном и ТВ-приложении).</summary>
public sealed class MozhnoAccountInfo
{
    /// <summary>active / trial / expired / none / unknown.</summary>
    public string Status { get; set; } = "unknown";

    public bool IsTrial { get; set; }

    public int DaysLeft { get; set; }

    public double TrafficUsedGb { get; set; }

    public double TrafficLimitGb { get; set; }

    public int DeviceLimit { get; set; }

    /// <summary>null — панель не ответила (неизвестно), не путать с 0.</summary>
    public int? DevicesUsed { get; set; }

    public string? ExpiresAt { get; set; }

    public string? SubscriptionUrl { get; set; }

    public string? BotUrl { get; set; }

    /// <summary>Сервер вернул блок subscription (данные о подписке есть).</summary>
    public bool HasData { get; set; }

    /// <summary>Пробный период доступен этому устройству (блок `trial` в bootstrap).</summary>
    public bool TrialAvailable { get; set; }

    /// <summary>Сколько дней даёт пробный период (из настроек сервера, не хардкод).</summary>
    public int TrialDays { get; set; }

    /// <summary>Причина недоступности пробы: trial_used / hwid_linked_to_account / …</summary>
    public string? TrialReason { get; set; }

    public DateTime FetchedAtUtc { get; set; }

    public bool IsActive => HasData && Status is "active" or "trial";

    public bool IsExpired => HasData && Status is "expired";

    /// <summary>Проба уже использована этим устройством (аккаунт привязан / триал был).</summary>
    public bool TrialUsed => !TrialAvailable && TrialReason is "trial_used" or "hwid_linked_to_account" or "already_used";

    public MozhnoAccountInfo Clone() => (MozhnoAccountInfo)MemberwiseClone();
}

/// <summary>
/// Клиент нашего API для ПК: забирает остаток дней/трафик/устройства по HWID ПК
/// (`PcHwid`) и кэширует ответ в guiConfigs/mozhno_account.json, чтобы карточка
/// подписки на главном экране не была пустой без сети.
/// </summary>
public static class MozhnoAccountService
{
    private const string ApiUrl = "https://lk.mozhnovpn.tech/api/app/bootstrap";
    private const string CacheFileName = "mozhno_account.json";
    private static readonly SemaphoreSlim _lock = new(1, 1);
    private static bool _cacheLoaded;
    private static DateTime _lastAttemptUtc = DateTime.MinValue;

    public static MozhnoAccountInfo Current { get; private set; } = new();

    /// <summary>Данные изменились (пришёл свежий ответ bootstrap / загружен кэш).</summary>
    public static event Action? Changed;

    public static void LoadCache()
    {
        if (_cacheLoaded)
        {
            return;
        }
        _cacheLoaded = true;
        try
        {
            var path = Utils.GetConfigPath(CacheFileName);
            if (File.Exists(path))
            {
                var info = JsonSerializer.Deserialize<MozhnoAccountInfo>(File.ReadAllText(path));
                if (info != null)
                {
                    Current = info;
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MozhnoAccountService.LoadCache", ex);
        }
    }

    public static async Task<MozhnoAccountInfo> RefreshAsync(bool force = false)
    {
        LoadCache();
        if (!force && Current.FetchedAtUtc > DateTime.UtcNow.AddSeconds(-45))
        {
            return Current;
        }
        // Не долбить сервер, если предыдущая попытка не удалась (ответ 4xx/5xx/сеть).
        if (!force && _lastAttemptUtc > DateTime.UtcNow.AddSeconds(-30))
        {
            return Current;
        }
        if (force)
        {
            // Принудительное обновление (после привязки/оплаты/пробного периода) ждёт
            // завершения текущего запроса, а не отдаёт старый кэш (иначе UI оставался
            // с прежними «Осталось N дней · M из K» после смены подписки).
            await _lock.WaitAsync();
        }
        else if (!await _lock.WaitAsync(0))
        {
            return Current;
        }
        try
        {
            _lastAttemptUtc = DateTime.UtcNow;
            var hwid = PcHwid.Get();
            using var client = HttpClientHelper.Instance.GetHttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, ApiUrl);
            request.Headers.TryAddWithoutValidation("x-hwid", hwid);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            var payload = JsonSerializer.Serialize(new Dictionary<string, string?>
            {
                ["hwid"] = hwid,
                ["platform"] = "windows",
                ["app_version"] = Short(Utils.GetVersionInfo(), 32),
                ["os_version"] = Short(Environment.OSVersion.VersionString, 32),
                ["device_model"] = Environment.MachineName,
                ["cert_sha256"] = string.Empty,
            });
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                Logging.SaveLog($"MozhnoAccountService: HTTP {(int)response.StatusCode}");
                return Current;
            }
            var parsed = Parse(text);
            if (parsed == null)
            {
                return Current;
            }
            parsed.FetchedAtUtc = DateTime.UtcNow;
            Current = parsed;
            SaveCache();
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MozhnoAccountService.RefreshAsync", ex);
        }
        finally
        {
            _lock.Release();
        }
        return Current;
    }

    /// <summary>
    /// Активировать пробный период (`POST /api/app/trial`, как в мобильном/ТВ):
    /// сервер создаёт аккаунт + безлимитную пробу на N дней (N из настроек).
    /// Возвращает null при успехе (Current уже обновлён) или текст ошибки для пользователя.
    /// </summary>
    public static async Task<string?> ActivateTrialAsync()
    {
        try
        {
            var hwid = PcHwid.Get();
            var client = HttpClientHelper.Instance.GetHttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://lk.mozhnovpn.tech/api/app/trial");
            request.Headers.TryAddWithoutValidation("x-hwid", hwid);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["hwid"] = hwid,
                ["platform"] = "windows",
                ["app_version"] = Short(Utils.GetVersionInfo(), 32),
                ["os_version"] = Short(Environment.OSVersion.VersionString, 32),
                ["device_model"] = Environment.MachineName,
                ["cert_sha256"] = string.Empty,
                ["accept_terms"] = true,
            });
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                Logging.SaveLog($"MozhnoAccountService.ActivateTrial: HTTP {(int)response.StatusCode} {text}");
                var error = string.Empty;
                try
                {
                    using var errDoc = JsonDocument.Parse(text);
                    error = GetString(errDoc.RootElement, "detail") ?? string.Empty;
                }
                catch
                {
                    // ignore
                }
                return error switch
                {
                    "trial_used" => "Пробный период на этом устройстве уже использован.",
                    "hwid_linked_to_account" => "К этому устройству уже привязан аккаунт — подключите подписку по QR.",
                    "trial_disabled" => "Пробный период сейчас недоступен.",
                    "rate_limited" => "Слишком много попыток, попробуйте через минуту.",
                    _ => "Не удалось активировать пробный период. Попробуйте ещё раз.",
                };
            }
            var parsed = Parse(text);
            if (parsed != null)
            {
                parsed.FetchedAtUtc = DateTime.UtcNow;
                Current = parsed;
                SaveCache();
                Changed?.Invoke();
            }
            _lastAttemptUtc = DateTime.UtcNow;
            return null;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MozhnoAccountService.ActivateTrialAsync", ex);
            return "Нет связи с сервером. Проверьте интернет.";
        }
    }

    /// <summary>Сервер принимает строки не длиннее 32 символов (422 иначе).</summary>
    private static string Short(string? value, int max)
    {
        var text = value ?? string.Empty;
        return text.Length <= max ? text : text[..max];
    }

    /// <summary>Разбор ответа bootstrap. null — ответ нечитаемый.</summary>
    public static MozhnoAccountInfo? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var info = new MozhnoAccountInfo
            {
                Status = GetString(root, "status") ?? "unknown",
                BotUrl = GetString(root, "bot_url"),
            };
            if (root.TryGetProperty("subscription", out var sub) && sub.ValueKind == JsonValueKind.Object)
            {
                info.HasData = true;
                info.Status = GetString(sub, "status") ?? info.Status;
                if (sub.TryGetProperty("is_trial", out var trial) && trial.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    info.IsTrial = trial.GetBoolean();
                }
                info.DaysLeft = GetInt(sub, "days_left") ?? 0;
                info.TrafficUsedGb = GetDouble(sub, "traffic_used_gb") ?? 0;
                info.TrafficLimitGb = GetDouble(sub, "traffic_limit_gb") ?? 0;
                info.DeviceLimit = GetInt(sub, "device_limit") ?? 0;
                if (sub.TryGetProperty("devices_used", out var du) && du.ValueKind == JsonValueKind.Number)
                {
                    info.DevicesUsed = du.GetInt32();
                }
                info.ExpiresAt = GetString(sub, "expires_at");
                info.SubscriptionUrl = GetString(sub, "subscription_url");
            }
            if (root.TryGetProperty("trial", out var tr) && tr.ValueKind == JsonValueKind.Object)
            {
                info.TrialAvailable = tr.TryGetProperty("available", out var av) && av.ValueKind == JsonValueKind.True;
                info.TrialDays = GetInt(tr, "days") ?? 0;
                info.TrialReason = GetString(tr, "reason_unavailable");
            }
            return info;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MozhnoAccountService.Parse", ex);
            return null;
        }
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? GetInt(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static double? GetDouble(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    private static void SaveCache()
    {
        try
        {
            var path = Utils.GetConfigPath(CacheFileName);
            File.WriteAllText(path, JsonSerializer.Serialize(Current));
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MozhnoAccountService.SaveCache", ex);
        }
    }
}
