using System.Net.Http;

namespace ServiceLib.Common;

/// <summary>Вариант продления из `GET /api/app/renewal-options`.</summary>
public sealed class MozhnoRenewOption
{
    public int PeriodDays { get; set; }

    /// <summary>Итоговая цена (уже со скидкой), копейки.</summary>
    public int PriceKopeks { get; set; }

    /// <summary>Скидка в процентах (0 — нет).</summary>
    public int DiscountPercent { get; set; }

    /// <summary>Цена до скидки; null, если скидки нет.</summary>
    public int? OriginalPriceKopeks { get; set; }

    /// <summary>Готовый текст для кнопки: «1 месяц», «3 месяца» …</summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary>Ответ `GET /api/app/renewal-options`.</summary>
public sealed class MozhnoRenewalOptions
{
    public List<MozhnoRenewOption> Options { get; set; } = new();

    public int MinCustomAmountKopeks { get; set; } = 5000;

    public int MaxCustomAmountKopeks { get; set; } = 1000000;

    /// <summary>none / trial / active / expired.</summary>
    public string Status { get; set; } = "unknown";

    public string? CurrentExpiresAt { get; set; }

    public int DaysLeft { get; set; }

    /// <summary>Порог: если дней больше — POST /renew вернёт 409 subscription_active_enough.</summary>
    public int ActiveEnoughDays { get; set; }

    /// <summary>Код ошибки (null — ответ успешный).</summary>
    public string? Error { get; set; }

    public bool Ok => Error == null;
}

/// <summary>Ответ `POST /api/app/renew` — созданный платёж ЮKassa.</summary>
public sealed class MozhnoPaymentOrder
{
    public string PaymentId { get; set; } = string.Empty;

    public long LocalPaymentId { get; set; }

    public string? ConfirmationUrl { get; set; }

    public int AmountKopeks { get; set; }

    /// <summary>renew — продление подписки, topup — пополнение баланса.</summary>
    public string Kind { get; set; } = "renew";

    public int? PeriodDays { get; set; }

    /// <summary>Прогноз даты окончания подписки после оплаты (ISO 8601 UTC).</summary>
    public string? ExpiresAt { get; set; }

    public string? Error { get; set; }

    public bool Ok => Error == null;
}

/// <summary>Ответ `GET /api/app/payment/&lt;id&gt;`.</summary>
public sealed class MozhnoPaymentStatus
{
    /// <summary>pending / paid / failed.</summary>
    public string Status { get; set; } = "pending";

    public string? ProviderStatus { get; set; }

    public string Kind { get; set; } = "renew";

    public bool Paid { get; set; }

    public int AmountKopeks { get; set; }

    public int? PeriodDays { get; set; }

    public string? SubscriptionExpiresAt { get; set; }

    public string? SubscriptionStatus { get; set; }

    public string? ConfirmationUrl { get; set; }

    public string? PaidAt { get; set; }

    public string? Error { get; set; }

    public bool Ok => Error == null;
}

/// <summary>
/// Оплата/продление подписки прямо из ПК-клиента (ЮKassa) — те же ручки, что у телефона:
/// `GET /api/app/renewal-options`, `POST /api/app/renew`, `GET /api/app/payment/&lt;id&gt;`.
/// Авторизация — заголовок `x-hwid` (HWID этого ПК, как в bootstrap).
/// Контракт: /root/Hermes/bots/engineer/reports/2027-01-01_app_оплата_api.md
/// </summary>
public static class MozhnoPaymentService
{
    private const string ApiBase = "https://lk.mozhnovpn.tech/api/app";

    public static async Task<MozhnoRenewalOptions> GetRenewalOptionsAsync()
    {
        var result = new MozhnoRenewalOptions();
        try
        {
            using var client = NewClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/renewal-options");
            AddHeaders(request);
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                result.Error = ErrorOf(text, (int)response.StatusCode);
                return result;
            }
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            result.Status = GetString(root, "status") ?? result.Status;
            result.CurrentExpiresAt = GetString(root, "current_expires_at");
            result.DaysLeft = GetInt(root, "days_left") ?? 0;
            result.ActiveEnoughDays = GetInt(root, "subscription_active_enough_days") ?? 0;
            result.MinCustomAmountKopeks = GetInt(root, "min_custom_amount_kopeks") ?? result.MinCustomAmountKopeks;
            result.MaxCustomAmountKopeks = GetInt(root, "max_custom_amount_kopeks") ?? result.MaxCustomAmountKopeks;
            if (root.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in opts.EnumerateArray())
                {
                    var option = new MozhnoRenewOption
                    {
                        PeriodDays = GetInt(el, "period_days") ?? 0,
                        PriceKopeks = GetInt(el, "price_kopeks") ?? 0,
                        DiscountPercent = GetInt(el, "discount_percent") ?? 0,
                        OriginalPriceKopeks = GetInt(el, "original_price_kopeks"),
                        Label = GetString(el, "label") ?? string.Empty,
                    };
                    if (option.PeriodDays > 0 && option.PriceKopeks > 0)
                    {
                        if (option.Label.Length == 0)
                        {
                            option.Label = $"{option.PeriodDays} дн.";
                        }
                        result.Options.Add(option);
                    }
                }
            }
            return result;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MozhnoPaymentService.GetRenewalOptions", ex);
            result.Error = "network";
            return result;
        }
    }

    public static async Task<MozhnoPaymentOrder> CreateRenewAsync(int? periodDays, int? amountKopeks)
    {
        var result = new MozhnoPaymentOrder();
        try
        {
            using var client = NewClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiBase}/renew");
            AddHeaders(request);
            var payload = periodDays.HasValue
                ? JsonSerializer.Serialize(new Dictionary<string, int> { ["period_days"] = periodDays.Value })
                : JsonSerializer.Serialize(new Dictionary<string, int> { ["amount_kopeks"] = amountKopeks ?? 0 });
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                result.Error = ErrorOf(text, (int)response.StatusCode);
                return result;
            }
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            result.PaymentId = GetString(root, "payment_id") ?? string.Empty;
            result.LocalPaymentId = GetLong(root, "local_payment_id") ?? 0;
            result.ConfirmationUrl = GetString(root, "confirmation_url");
            result.AmountKopeks = GetInt(root, "amount_kopeks") ?? 0;
            result.Kind = GetString(root, "kind") ?? "renew";
            result.PeriodDays = GetInt(root, "period_days");
            result.ExpiresAt = GetString(root, "expires_at");
            if (result.PaymentId.Length == 0)
            {
                result.Error = "payment_create_failed";
            }
            return result;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MozhnoPaymentService.CreateRenew", ex);
            result.Error = "network";
            return result;
        }
    }

    /// <summary>Статус платежа; refresh=true — попросить сервер проверить его в ЮKassa (не чаще раза в 5 с).</summary>
    public static async Task<MozhnoPaymentStatus> GetPaymentAsync(string paymentId, bool refresh)
    {
        var result = new MozhnoPaymentStatus();
        try
        {
            using var client = NewClient();
            var url = refresh ? $"{ApiBase}/payment/{paymentId}?refresh=1" : $"{ApiBase}/payment/{paymentId}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            AddHeaders(request);
            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                result.Error = ErrorOf(text, (int)response.StatusCode);
                return result;
            }
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            result.Status = GetString(root, "status") ?? result.Status;
            result.ProviderStatus = GetString(root, "provider_status");
            result.Kind = GetString(root, "kind") ?? result.Kind;
            result.Paid = root.TryGetProperty("paid", out var paid) && paid.ValueKind == JsonValueKind.True;
            result.AmountKopeks = GetInt(root, "amount_kopeks") ?? 0;
            result.PeriodDays = GetInt(root, "period_days");
            result.SubscriptionExpiresAt = GetString(root, "subscription_expires_at");
            result.SubscriptionStatus = GetString(root, "subscription_status");
            result.ConfirmationUrl = GetString(root, "confirmation_url");
            result.PaidAt = GetString(root, "paid_at");
            if (result.Paid)
            {
                result.Status = "paid";
            }
            return result;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MozhnoPaymentService.GetPayment", ex);
            result.Error = "network";
            return result;
        }
    }

    // ── helpers ──

    private static HttpClient NewClient()
    {
        var client = HttpClientHelper.Instance.GetHttpClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        return client;
    }

    private static void AddHeaders(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("x-hwid", PcHwid.Get());
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
    }

    /// <summary>Достаёт код ошибки из `{"detail": "code"}` или `{"detail": {"error": "code"}}`.</summary>
    private static string ErrorOf(string body, int statusCode)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("detail", out var detail))
            {
                if (detail.ValueKind == JsonValueKind.String)
                {
                    return detail.GetString() ?? $"http_{statusCode}";
                }
                if (detail.ValueKind == JsonValueKind.Object
                    && detail.TryGetProperty("error", out var err)
                    && err.ValueKind == JsonValueKind.String)
                {
                    var code = err.GetString();
                    if (code.IsNotEmpty())
                    {
                        // Специальный случай: точный список периодов/границы сумм — не нужен, варианты уже есть.
                        return code;
                    }
                }
            }
        }
        catch { }
        return $"http_{statusCode}";
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? GetInt(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static long? GetLong(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var i) ? i : null;
}
