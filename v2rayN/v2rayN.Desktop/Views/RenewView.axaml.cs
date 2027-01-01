using DialogHostAvalonia;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

/// <summary>
/// Окно «Продление подписки» (как в мобильном приложении): варианты из
/// `GET /api/app/renewal-options` (период / цена / скидка) + «Своя сумма» → «Оплатить» →
/// `POST /api/app/renew` → confirmation_url ЮKassa в системном браузере → опрос
/// `GET /api/app/payment/&lt;id&gt;` каждые 3 с → при paid обновляем подписку и пишем
/// «Подписка продлена до …».
/// </summary>
public partial class RenewView : UserControl
{
    private sealed class OptionUi
    {
        public MozhnoRenewOption Option { get; init; } = null!;
        public Border Root { get; init; } = null!;
    }

    private static readonly IBrush GoldBrush = new SolidColorBrush(Color.Parse(MozhnoBrand.Gold));
    private static readonly IBrush GreenBrush = new SolidColorBrush(Color.Parse(MozhnoBrand.Green));
    private static readonly IBrush RedBrush = new SolidColorBrush(Color.Parse(MozhnoBrand.PingRed));

    private readonly MainWindowViewModel? _vm;
    private readonly DispatcherTimer _poll;
    private readonly List<OptionUi> _optionUis = new();

    private MozhnoRenewalOptions? _options;
    private int? _selectedPeriodDays;
    private int? _customKopeks;
    private string? _paymentId;
    private string _paymentKind = "renew";
    private int _paidAmountKopeks;
    private int _pollTicks;
    private bool _busy;
    private bool _paid;
    private bool _failed;

    public RenewView(MainWindowViewModel? vm)
    {
        InitializeComponent();
        _vm = vm;

        btnClose.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(btnClose).Properties.IsLeftButtonPressed)
            {
                Close();
            }
        };
        btnPay.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(btnPay).Properties.IsLeftButtonPressed)
            {
                await OnPayAsync();
            }
        };
        btnAcceptQr.PointerPressed += async (_, e) =>
        {
            if (!e.GetCurrentPoint(btnAcceptQr).Properties.IsLeftButtonPressed)
            {
                return;
            }
            Close();
            if (_vm != null)
            {
                await _vm.AddSubscriptionFromPhoneAsync(null);
                await MozhnoAccountService.RefreshAsync(true);
            }
        };

        txtCustom.TextChanged += (_, _) => OnCustomChanged();

        _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3000) };
        _poll.Tick += async (_, _) => await PollOnceAsync();

        Loaded += async (_, _) => await LoadAsync();
        DetachedFromVisualTree += (_, _) => _poll.Stop();
    }

    private void Close()
    {
        _poll.Stop();
        DialogHost.Close(null);
    }

    // ── загрузка вариантов ──

    private async Task LoadAsync()
    {
        SetStatus("Загружаем варианты…", null);
        var options = await MozhnoPaymentService.GetRenewalOptionsAsync();
        _options = options;

        if (!options.Ok)
        {
            txtLoading.IsVisible = false;
            SetStatus(ErrorText(options.Error), RedBrush);
            btnPay.IsVisible = false;
            if (options.Error is "binding_not_found" or "invalid_hwid")
            {
                txtSubtitle.Text = "Это устройство не привязано к аккаунту.";
                noSubPanel.IsVisible = true;
            }
            return;
        }

        // Нет подписки — продлевать нечего, предлагаем принять её по QR-коду.
        if (options.Status == "none")
        {
            txtLoading.IsVisible = false;
            txtSubtitle.Text = string.Empty;
            noSubPanel.IsVisible = true;
            optionsPanel.IsVisible = false;
            customPanel.IsVisible = false;
            btnPay.IsVisible = false;
            txtTitle.Text = "Подписка не добавлена";
            SetStatus(string.Empty, null);
            return;
        }

        txtSubtitle.Text = BuildSubtitle(options);
        BuildOptions(options);
        txtLoading.IsVisible = false;
        optionsPanel.IsVisible = true;
        customPanel.IsVisible = options.Options.Count > 0;
        txtCustomHint.Text = $"от {MozhnoBrand.FormatRubles(options.MinCustomAmountKopeks)} до {MozhnoBrand.FormatRubles(options.MaxCustomAmountKopeks)}";
        btnPay.IsVisible = options.Options.Count > 0;
        SetStatus(string.Empty, null);
        UpdatePayState();
    }

    private static string BuildSubtitle(MozhnoRenewalOptions options)
    {
        var until = MozhnoBrand.FormatExpire(options.CurrentExpiresAt);
        if (until.Length == 0)
        {
            return string.Empty;
        }
        if (options.Status == "expired")
        {
            return $"Сейчас до {until} · подписка истекла";
        }
        var days = options.DaysLeft > 0 ? options.DaysLeft : 0;
        return $"Сейчас до {until} · осталось {days} {MozhnoBrand.DaysWord(days)}";
    }

    private void BuildOptions(MozhnoRenewalOptions options)
    {
        optionsPanel.Children.Clear();
        _optionUis.Clear();

        foreach (var option in options.Options)
        {
            var label = new TextBlock
            {
                Text = option.Label,
                FontSize = 14,
                FontWeight = FontWeight.SemiBold,
            };
            label.Classes.Add("rowTitle");

            var price = new TextBlock
            {
                Text = MozhnoBrand.FormatRubles(option.PriceKopeks),
                FontSize = 16,
                FontWeight = FontWeight.Bold,
                Foreground = AccentBrush(),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };

            var priceRow = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 8,
            };
            priceRow.Children.Add(price);

            if (option.DiscountPercent > 0 && option.OriginalPriceKopeks.HasValue && option.OriginalPriceKopeks.Value > option.PriceKopeks)
            {
                priceRow.Children.Add(new TextBlock
                {
                    Text = MozhnoBrand.FormatRubles(option.OriginalPriceKopeks.Value),
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.Parse(MozhnoBrand.TextMuted)),
                    TextDecorations = TextDecorations.Strikethrough,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                });
            }

            var content = new StackPanel { Spacing = 4 };
            content.Children.Add(label);
            content.Children.Add(priceRow);

            if (option.DiscountPercent > 0)
            {
                var badgeText = new TextBlock
                {
                    Text = $"-{option.DiscountPercent}%",
                    FontSize = 11,
                    FontWeight = FontWeight.Bold,
                    Foreground = AccentBrush(),
                };
                content.Children.Add(new Border
                {
                    Child = badgeText,
                    BorderBrush = AccentBrush(),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 1),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                });
            }

            var root = new Border
            {
                Child = content,
                MinWidth = 166,
                Padding = new Thickness(14, 10),
                Margin = new Thickness(0, 0, 10, 10),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                // Background задаёт стиль Border.optionCard (SemiColorBackground2) — локальное
                // значение null сделало бы карточку «прозрачной» для кликов (хит-тест).
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            root.Classes.Add("optionCard");

            var ui = new OptionUi { Option = option, Root = root };
            root.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
                {
                    SelectOption(option.PeriodDays);
                }
            };
            _optionUis.Add(ui);
            optionsPanel.Children.Add(root);
        }

        ApplySelectionVisuals();
    }

    private void SelectOption(int periodDays)
    {
        _selectedPeriodDays = periodDays;
        _customKopeks = null;
        if (txtCustom.Text?.Length > 0)
        {
            txtCustom.Text = string.Empty;
        }
        ApplySelectionVisuals();
        UpdatePayState();
    }

    private void ApplySelectionVisuals()
    {
        foreach (var ui in _optionUis)
        {
            ui.Root.BorderBrush = ui.Option.PeriodDays == _selectedPeriodDays ? GoldBrush : Brushes.Transparent;
        }
    }

    // ── своя сумма ──

    private void OnCustomChanged()
    {
        if (_options == null)
        {
            return;
        }
        var digits = new string((txtCustom.Text ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.Length == 0)
        {
            _customKopeks = null;
            txtCustomHint.Text = $"от {MozhnoBrand.FormatRubles(_options.MinCustomAmountKopeks)} до {MozhnoBrand.FormatRubles(_options.MaxCustomAmountKopeks)}";
            txtCustomHint.Foreground = new SolidColorBrush(Color.Parse(MozhnoBrand.TextMuted));
            UpdatePayState();
            return;
        }
        if (!int.TryParse(digits, out var rubles))
        {
            _customKopeks = null;
            UpdatePayState();
            return;
        }
        var kopeks = rubles * 100;
        if (kopeks < _options.MinCustomAmountKopeks)
        {
            _customKopeks = null;
            txtCustomHint.Text = $"Минимальная сумма — {MozhnoBrand.FormatRubles(_options.MinCustomAmountKopeks)}";
            txtCustomHint.Foreground = RedBrush;
        }
        else if (kopeks > _options.MaxCustomAmountKopeks)
        {
            _customKopeks = null;
            txtCustomHint.Text = $"Максимальная сумма — {MozhnoBrand.FormatRubles(_options.MaxCustomAmountKopeks)}";
            txtCustomHint.Foreground = RedBrush;
        }
        else
        {
            _customKopeks = kopeks;
            txtCustomHint.Text = $"Пополним баланс на {MozhnoBrand.FormatRubles(kopeks)}";
            txtCustomHint.Foreground = new SolidColorBrush(Color.Parse(MozhnoBrand.TextMuted));
            // Ввод своей суммы снимает выбор варианта.
            if (_selectedPeriodDays.HasValue)
            {
                _selectedPeriodDays = null;
                ApplySelectionVisuals();
            }
        }
        UpdatePayState();
    }

    private void UpdatePayState()
    {
        if (_busy || _paid || _failed)
        {
            return;
        }
        var ready = _selectedPeriodDays.HasValue || _customKopeks.HasValue;
        btnPay.Opacity = ready ? 1.0 : 0.5;
    }

    // ── оплата ──

    private async Task OnPayAsync()
    {
        if (_busy || _paid)
        {
            return;
        }
        // уже созданный платёж: «Проверить ещё раз» / «Повторить»
        if (_paymentId.IsNotEmpty() && !_failed)
        {
            await CheckPaymentAsync(true);
            return;
        }

        if (!_selectedPeriodDays.HasValue && !_customKopeks.HasValue)
        {
            return;
        }
        _busy = true;
        _failed = false;
        txtPay.Text = "Создаём платёж…";
        btnPay.Opacity = 0.7;
        SetStatus(string.Empty, null);

        var order = await MozhnoPaymentService.CreateRenewAsync(_selectedPeriodDays, _selectedPeriodDays.HasValue ? null : _customKopeks);
        _busy = false;

        if (!order.Ok)
        {
            txtPay.Text = "Оплатить";
            UpdatePayState();
            if (order.Error == "no_subscription")
            {
                noSubPanel.IsVisible = true;
                optionsPanel.IsVisible = false;
                customPanel.IsVisible = false;
                btnPay.IsVisible = false;
            }
            var text = ErrorText(order.Error);
            if (order.Error == "subscription_active_enough")
            {
                text = "Подписка уже продлена надолго — оплата сейчас не нужна";
            }
            SetStatus(text, RedBrush);
            return;
        }

        _paymentId = order.PaymentId;
        _paymentKind = order.Kind;
        _paidAmountKopeks = order.AmountKopeks;
        _pollTicks = 0;

        var expires = MozhnoBrand.FormatExpire(order.ExpiresAt);
        var sum = MozhnoBrand.FormatRubles(order.AmountKopeks);
        txtPay.Text = "Проверить оплату";
        btnPay.Opacity = 1.0;
        SetStatus(
            order.Kind == "topup"
                ? $"Создан платёж на {sum} — открываем страницу оплаты в браузере…"
                : $"Создан платёж на {sum}{(expires.Length > 0 ? $" (подписка до {expires})" : string.Empty)} — открываем страницу оплаты в браузере…",
            null);

        if (order.ConfirmationUrl.IsNotEmpty())
        {
            try
            {
                ProcUtils.ProcessStart(order.ConfirmationUrl!);
            }
            catch (Exception ex)
            {
                Logging.SaveLog("RenewView.OpenBrowser", ex);
            }
        }
        AppendStatus("Вернитесь в приложение после оплаты — проверим автоматически.");

        _poll.Start();
        await PollOnceAsync();
    }

    private async Task PollOnceAsync()
    {
        if (string.IsNullOrEmpty(_paymentId) || _paid || _failed || _busy)
        {
            return;
        }
        var refresh = _pollTicks % 2 == 1;
        _pollTicks++;
        if (_pollTicks > 100)
        {
            // 5 минут — перестаём опрашивать, но оставляем кнопку «Проверить оплату».
            _poll.Stop();
            SetStatus("Оплата ещё обрабатывается, статус обновится по кнопке «Проверить оплату».", null);
            return;
        }
        var status = await MozhnoPaymentService.GetPaymentAsync(_paymentId, refresh);
        if (!status.Ok)
        {
            // сеть/таймаут — просто ждём следующего тика
            return;
        }
        if (status.Paid || status.Status == "paid")
        {
            _poll.Stop();
            _paid = true;
            _customKopeks = null;
            _selectedPeriodDays = null;
            var until = MozhnoBrand.FormatExpire(status.SubscriptionExpiresAt);
            if (status.Kind == "topup")
            {
                txtPay.Text = "Хорошо";
                SetStatus($"Оплата прошла — баланс пополнен на {MozhnoBrand.FormatRubles(status.AmountKopeks > 0 ? status.AmountKopeks : _paidAmountKopeks)}", GreenBrush);
            }
            else
            {
                txtPay.Text = "Хорошо";
                SetStatus(until.Length > 0 ? $"Оплата прошла — подписка продлена до {until}" : "Оплата прошла — подписка продлена", GreenBrush);
            }
            _ = RefreshAccountAsync();
            return;
        }
        if (status.Status == "failed")
        {
            _poll.Stop();
            _failed = true;
            txtPay.Text = "Повторить";
            SetStatus("Оплата не прошла — попробуйте ещё раз", RedBrush);
            return;
        }
        SetStatus("Проверяем оплату…", null);
        AppendStatus("Вернитесь в приложение после оплаты — проверим автоматически.");
    }

    private async Task CheckPaymentAsync(bool refresh)
    {
        if (string.IsNullOrEmpty(_paymentId))
        {
            return;
        }
        _failed = false;
        txtPay.Text = "Проверяем…";
        var status = await MozhnoPaymentService.GetPaymentAsync(_paymentId, refresh);
        if (!status.Ok)
        {
            txtPay.Text = "Повторить";
            SetStatus(ErrorText(status.Error), RedBrush);
            return;
        }
        if (status.Paid || status.Status == "paid")
        {
            _poll.Stop();
            _paid = true;
            var until = MozhnoBrand.FormatExpire(status.SubscriptionExpiresAt);
            txtPay.Text = "Хорошо";
            SetStatus(
                status.Kind == "topup"
                    ? $"Оплата прошла — баланс пополнен на {MozhnoBrand.FormatRubles(status.AmountKopeks > 0 ? status.AmountKopeks : _paidAmountKopeks)}"
                    : (until.Length > 0 ? $"Оплата прошла — подписка продлена до {until}" : "Оплата прошла — подписка продлена"),
                GreenBrush);
            _ = RefreshAccountAsync();
            return;
        }
        if (status.Status == "failed")
        {
            _failed = true;
            txtPay.Text = "Повторить";
            SetStatus("Оплата не прошла — попробуйте ещё раз", RedBrush);
            return;
        }
        txtPay.Text = "Проверить оплату";
        SetStatus("Оплата ещё обрабатывается, статус обновится автоматически", null);
        _pollTicks = 0;
        _poll.Start();
    }

    private async Task RefreshAccountAsync()
    {
        try
        {
            await MozhnoAccountService.RefreshAsync(true);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("RenewView.RefreshAccount", ex);
        }
    }

    /// <summary>Золотой акцент темы: в тёмной #FEC901, в светлой — тёмное золото (#B58900).</summary>
    private IBrush AccentBrush()
    {
        if (Application.Current != null
            && Application.Current.TryGetResource("SemiColorLink", ActualThemeVariant, out var res)
            && res is IBrush brush)
        {
            return brush;
        }
        return GoldBrush;
    }

    // ── текст статуса ──

    private void SetStatus(string text, IBrush? brush)
    {
        txtStatus.Text = text;
        txtStatus.Foreground = brush ?? new SolidColorBrush(Color.Parse(MozhnoBrand.TextMuted));
    }

    private void AppendStatus(string line)
    {
        var current = txtStatus.Text ?? string.Empty;
        if (current.Contains(line))
        {
            return;
        }
        txtStatus.Text = current.Length == 0 ? line : $"{current}\n{line}";
    }

    private static string ErrorText(string? code) => code switch
    {
        null => string.Empty,
        "network" => "Нет связи — проверьте интернет и попробуйте ещё раз",
        "rate_limited" => "Слишком часто — попробуйте через несколько минут",
        "no_subscription" => "Нет подписки для продления",
        "subscription_active_enough" => "Подписка уже продлена надолго — оплата сейчас не нужна",
        "amount_below_min" => "Сумма меньше минимальной",
        "amount_above_max" => "Сумма больше максимальной",
        "invalid_period" => "Этот период сейчас недоступен — закройте и откройте окно заново",
        "topup_restricted" or "subscription_restricted" => "Продление недоступно для этого аккаунта",
        "payment_method_unavailable" => "Оплата временно недоступна — попробуйте позже",
        "payment_create_failed" => "Не удалось создать платёж — попробуйте ещё раз",
        "payment_not_found" => "Платёж не найден — попробуйте ещё раз",
        "binding_not_found" or "invalid_hwid" => "Это устройство не привязано к аккаунту — примите подписку по QR-коду",
        "blocked" or "user_inactive" => "Аккаунт заблокирован — напишите в поддержку",
        _ => "Не удалось выполнить оплату — попробуйте ещё раз",
    };
}
