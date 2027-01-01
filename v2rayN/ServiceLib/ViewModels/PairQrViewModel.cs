using System.Net.Http;

namespace ServiceLib.ViewModels;

public partial class PairQrViewModel : MyReactiveObject, ICloseable
{
    public event EventHandler? RequestClose;

    private const string PairApiBase = "https://lk.mozhnovpn.tech/api/app/pair";

    private readonly string? _initialCode;
    private CancellationTokenSource? _cts;

    [Reactive] public partial string QrUrl { get; set; }
    [Reactive] public partial string PairCode { get; set; }
    [Reactive] public partial string StatusText { get; set; }
    [Reactive] public partial string TimerText { get; set; }
    [Reactive] public partial bool IsWaiting { get; set; }
    [Reactive] public partial bool IsFinished { get; set; }
    [Reactive] public partial bool IsExpired { get; set; }

    public string? AddedSubId { get; private set; }

    public ReactiveCommand<RxVoid, RxVoid> RefreshCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> CloseCmd { get; }

    public PairQrViewModel(string? pairCode = null)
    {
        _config = ConfigTextHandler.Config;
        _initialCode = pairCode;
        QrUrl = string.Empty;
        PairCode = string.Empty;
        StatusText = "Подготовка…";
        TimerText = string.Empty;

        RefreshCmd = ReactiveCommand.CreateFromTask(async () => await StartAsync(_initialCode));
        CloseCmd = ReactiveCommand.Create(() =>
        {
            Stop();
            RequestClose?.Invoke(this, EventArgs.Empty);
        });

        _ = StartAsync(_initialCode);
    }

    private static void OnUi(Action action)
    {
        RxSchedulers.MainThreadScheduler.Schedule(action);
    }

    private void SetStatus(string text)
    {
        OnUi(() => StatusText = text);
    }

    /// <summary>Остановить опрос/таймер (вкладка «Подписка» скрыла блок QR — подписка уже активна).</summary>
    public void Stop()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // ignore
        }
        _cts?.Dispose();
        _cts = null;
    }

    /// <summary>Кнопка «Обновить QR» из вкладки «Подписка»: новый код, новый таймер, новый опрос.</summary>
    public void Refresh() => _ = StartAsync(_initialCode);

    private async Task StartAsync(string? code)
    {
        Stop();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        OnUi(() =>
        {
            IsExpired = false;
            IsFinished = false;
            IsWaiting = true;
            TimerText = "5:00";
        });
        try
        {
            if (code.IsNotEmpty())
            {
                ApplyCode(code!, null);
                SetStatus("Ожидаем подтверждение с телефона…");
            }
            else
            {
                if (!await CreateAsync(token))
                {
                    OnUi(() => IsWaiting = false);
                    return;
                }
            }
            _ = CountdownAsync(token);
            await PollAsync(token);
        }
        catch (OperationCanceledException)
        {
            // dialog closed or refreshed
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(PairQrViewModel), ex);
            SetStatus("Ошибка связи с сервером. Попробуйте ещё раз.");
            OnUi(() => IsWaiting = false);
        }
    }

    private async Task<bool> CreateAsync(CancellationToken token)
    {
        OnUi(() =>
        {
            StatusText = "Создаём код…";
            QrUrl = string.Empty;
            PairCode = string.Empty;
        });
        try
        {
            using var client = HttpClientHelper.Instance.GetHttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{PairApiBase}/create");
            request.Headers.TryAddWithoutValidation("x-hwid", PcHwid.Get());
            var payload = JsonSerializer.Serialize(new Dictionary<string, string?>
            {
                ["hwid"] = PcHwid.Get(),
                ["platform"] = "windows",
                ["device_model"] = Environment.MachineName,
                ["app_version"] = Utils.GetVersionInfo(),
            });
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request, token);
            var text = await response.Content.ReadAsStringAsync(token);
            if (!response.IsSuccessStatusCode)
            {
                SetStatus(response.StatusCode == HttpStatusCode.TooManyRequests
                    ? "Слишком много запросов, подождите минуту"
                    : "Сервер недоступен, попробуйте ещё раз");
                return false;
            }

            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var code = root.TryGetProperty("code", out var c) ? (c.GetString() ?? string.Empty) : string.Empty;
            var qrUrl = root.TryGetProperty("qr_url", out var q) ? (q.GetString() ?? string.Empty) : string.Empty;
            var ttl = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var sec) ? sec : 300;
            if (code.Length == 0)
            {
                SetStatus("Не удалось получить код");
                return false;
            }

            ApplyCode(code, qrUrl.IsNotEmpty() ? qrUrl : null, ttl);
            // Статус пустой: инструкция «Откройте приложение MozhnoVPN на телефоне и отсканируйте
            // этот QR» — статичная подпись под QR (окно QR и вкладка «Подписка»), дублировать её
            // в строке статуса не нужно (владелец 01.01.2027 17:20).
            SetStatus(string.Empty);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(PairQrViewModel), ex);
            SetStatus("Нет связи с сервером. Проверьте интернет.");
            return false;
        }
    }

    private void ApplyCode(string code, string? qrUrl, int ttlSeconds = 300)
    {
        var normalized = code.Trim().ToUpperInvariant();
        var url = qrUrl.IsNotEmpty() ? qrUrl! : $"{Global.MozhnoCabinetUrl}/pair/{normalized}";
        OnUi(() =>
        {
            PairCode = normalized;
            QrUrl = url;
            TimerText = $"{ttlSeconds / 60}:{ttlSeconds % 60:00}";
        });
    }

    private async Task CountdownAsync(CancellationToken token)
    {
        var started = DateTime.UtcNow;
        while (!token.IsCancellationRequested)
        {
            var left = TimeSpan.FromSeconds(300) - (DateTime.UtcNow - started);
            if (left < TimeSpan.Zero)
            {
                left = TimeSpan.Zero;
            }
            var text = $"{(int)left.TotalMinutes}:{left.Seconds:00}";
            OnUi(() => TimerText = text);
            if (left <= TimeSpan.Zero)
            {
                return;
            }
            try
            {
                await Task.Delay(500, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task PollAsync(CancellationToken token)
    {
        var deadline = DateTime.UtcNow.AddSeconds(300);
        while (!token.IsCancellationRequested)
        {
            if (DateTime.UtcNow >= deadline)
            {
                Expired();
                return;
            }
            try
            {
                await Task.Delay(2500, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                using var client = HttpClientHelper.Instance.GetHttpClient();
                var url = $"{PairApiBase}/{PairCode}?hwid={PcHwid.Get()}";
                using var response = await client.GetAsync(url, token);
                var text = await response.Content.ReadAsStringAsync(token);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    SetStatus("Код не найден. Нажмите «Обновить QR».");
                    OnUi(() => IsWaiting = false);
                    return;
                }
                if (response.StatusCode == HttpStatusCode.Forbidden)
                {
                    SetStatus("Код выдан для другого устройства. Нажмите «Обновить QR».");
                    OnUi(() => IsWaiting = false);
                    return;
                }
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                var status = root.TryGetProperty("status", out var s) ? (s.GetString() ?? string.Empty) : string.Empty;
                if (status == "expired")
                {
                    Expired();
                    return;
                }
                if (status == "ready")
                {
                    var subUrl = root.TryGetProperty("subscription_url", out var su) ? su.GetString() : null;
                    if (subUrl.IsNotEmpty())
                    {
                        await OnReadyAsync(subUrl!, token);
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Logging.SaveLog(nameof(PairQrViewModel), ex);
            }
        }
    }

    private void Expired()
    {
        SetStatus("Код истёк, обновите QR");
        OnUi(() =>
        {
            TimerText = "0:00";
            IsExpired = true;
            IsWaiting = false;
        });
    }

    /// <summary>
    /// Добавить/обновить подписку MozhnoVPN в БД (по URL, с заголовком x-hwid).
    /// Прежняя запись «MozhnoVPN» с другим URL переиспользуется — без дублей и старых серверов.
    /// Возвращает Id подписки или null при ошибке.
    /// </summary>
    public static async Task<string?> EnsureSubItemAsync(string subscriptionUrl)
    {
        try
        {
            var subs = await ConfigDbQuery.SubItems();
            var existing = subs?.FirstOrDefault(t => t.SubItemType == ESubItemType.Subscription
                                                     && string.Equals(t.Url, subscriptionUrl, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                // Прежняя подписка MozhnoVPN (другой URL — например, старый тестовый период):
                // переиспользуем её запись, чтобы не плодить дубли и не оставлять старые серверы.
                var previous = subs?.FirstOrDefault(t => t.SubItemType == ESubItemType.Subscription
                                                         && string.Equals(t.Remarks, "MozhnoVPN", StringComparison.OrdinalIgnoreCase));
                var hwid = PcHwid.Get();
                var subItem = new SubItem
                {
                    Id = previous?.Id ?? string.Empty,
                    Remarks = "MozhnoVPN",
                    SubItemType = ESubItemType.Subscription,
                    Url = subscriptionUrl,
                    Enabled = true,
                    AutoUpdateInterval = 1440,
                    RequestHeaders = $"{{\"x-hwid\":\"{hwid}\"}}",
                };
                if (await ConfigDbHandler.AddSubItem(subItem) != 0)
                {
                    return null;
                }
                subs = await ConfigDbQuery.SubItems();
                existing = subs?.FirstOrDefault(t => t.SubItemType == ESubItemType.Subscription
                                                     && string.Equals(t.Url, subscriptionUrl, StringComparison.OrdinalIgnoreCase));
            }
            return existing?.Id;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(EnsureSubItemAsync), ex);
            return null;
        }
    }

    private async Task OnReadyAsync(string subscriptionUrl, CancellationToken token)
    {
        try
        {
            var subId = await EnsureSubItemAsync(subscriptionUrl);
            if (subId == null)
            {
                SetStatus("Не удалось сохранить подписку");
                OnUi(() => IsWaiting = false);
                return;
            }

            AddedSubId = subId;
            SetStatus("Подписка получена");
            OnUi(() =>
            {
                IsWaiting = false;
                IsFinished = true;
                TimerText = string.Empty;
            });
            await Task.Delay(1200, token);
            RequestClose?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // ignore
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(OnReadyAsync), ex);
            SetStatus("Не удалось добавить подписку");
            OnUi(() => IsWaiting = false);
        }
    }
}
