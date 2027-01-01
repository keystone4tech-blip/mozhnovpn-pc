using DialogHostAvalonia;

namespace v2rayN.Desktop.Views;

/// <summary>
/// Вкладка «Подписка»: статус, дни/трафик/дата окончания, устройства, продление и блок
/// QR привязки устройства (pair) — вместо QR на бота (владелец 01.01.2027 17:10 / 17:20).
/// </summary>
public partial class SubscriptionTabView : UserControl
{
    private MainWindowViewModel? _vm;
    private Bitmap? _qrBitmap;
    private readonly DispatcherTimer _timer;
    private bool _attached;

    /// <summary>
    /// QR привязки устройства: тот же поток, что окно «Получение подписки по QR»
    /// (PairQrViewModel): POST /api/app/pair/create → QR на https://lk.mozhnovpn.tech/pair/&lt;код&gt;
    /// → опрос → подписка появляется на ПК сама. Пока код актуален — ViewModel опрашивает сервер.
    /// </summary>
    private PairQrViewModel? _pairVm;
    private readonly List<IDisposable> _pairSubs = new();

    public SubscriptionTabView()
    {
        InitializeComponent();

        btnRenew.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(btnRenew).Properties.IsLeftButtonPressed)
            {
                _ = DialogHost.Show(new RenewView(_vm));
            }
        };
        btnAddPhone.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(btnAddPhone).Properties.IsLeftButtonPressed && _vm != null)
            {
                await _vm.AddSubscriptionFromPhoneAsync(null);
                await MozhnoAccountService.RefreshAsync(true);
            }
        };
        btnRefreshSub.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(btnRefreshSub).Properties.IsLeftButtonPressed && _vm != null)
            {
                await _vm.UpdateSubscriptionProcess(string.Empty, false);
                await MozhnoAccountService.RefreshAsync(true);
            }
        };
        btnQrRefresh.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(btnQrRefresh).Properties.IsLeftButtonPressed)
            {
                _pairVm?.Refresh();
            }
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += async (_, _) =>
        {
            await MozhnoAccountService.RefreshAsync();
            UpdateUi();
        };
    }

    public void Attach(MainWindowViewModel vm)
    {
        _vm = vm;
        if (_attached)
        {
            return;
        }
        _attached = true;
        MozhnoAccountService.Changed += OnAccountChanged;
        _timer.Start();
    }

    private void OnAccountChanged()
    {
        Dispatcher.UIThread.Post(UpdateUi);
    }

    /// <summary>Вызывается при открытии вкладки.</summary>
    public async Task OnShownAsync()
    {
        UpdateUi();
        await MozhnoAccountService.RefreshAsync(true);
        UpdateUi();
    }

    public void UpdateUi()
    {
        var info = MozhnoAccountService.Current;

        // Правый блок — pairing-QR всегда на вкладке «Подписка» (владелец 01.01.2027 17:20:
        // «должно быть легче» — QR уже на вкладке, без нажатия «Подключить подписку по QR»).
        UpdatePairPanel(true);

        if (!info.HasData)
        {
            txtTitle.Text = info.Status == "none" ? "Подписка не добавлена" : "Подписка";
            txtBody.Text = info.Status == "none"
                ? "На этом компьютере ещё нет подписки. Отсканируйте QR справа в приложении MozhnoVPN на телефоне — подписка появится здесь автоматически."
                : "Загружаем данные подписки…";
            txtSummary.Text = string.Empty;
            txtExpires.Text = string.Empty;
            pgTraffic.IsVisible = false;
            pgTraffic.SetFraction(0);
            txtDevices.Text = "Устройств: —";
            btnRenew.IsVisible = false;
            return;
        }

        if (info.IsExpired)
        {
            txtTitle.Text = MozhnoSubscriptionSummary.ExpiredTitle;
            txtBody.Text = "Доступ к серверам приостановлен. Продлите подписку или добавьте новую — отсканируйте QR справа в приложении MozhnoVPN на телефоне.";
            txtSummary.Text = string.Empty;
            txtExpires.Text = string.Empty;
            pgTraffic.IsVisible = false;
            pgTraffic.SetFraction(0);
            btnRenew.IsVisible = true;
        }
        else
        {
            txtTitle.Text = info.IsTrial ? "Пробный период" : "Подписка активна";
            txtBody.Text = "Серверы доступны. Продлите подписку заранее, чтобы не потерять доступ.";
            // Формат как на ТВ (TvSubscriptionSummarySpec, владелец 01.01.2027 18:22):
            // «Осталось 277 дней  ·  использовано 5,7 ГБ · безлимит» /
            // «… использовано 43,7 ГБ из 100 ГБ». Данные — ровно из bootstrap (used/total Remnawave).
            txtSummary.Text = MozhnoSubscriptionSummary.Summary(
                info.DaysLeft, false, info.TrafficUsedGb, info.TrafficLimitGb);
            // Шкала: заполнение used/total при лимите, пустая дорожка при безлимите
            // (высота одна и та же — вёрстка не прыгает между лимитом и безлимитом).
            pgTraffic.IsVisible = true;
            pgTraffic.SetFraction(MozhnoBrand.TrafficFraction(info.TrafficUsedGb, info.TrafficLimitGb));
            var expire = MozhnoBrand.FormatExpire(info.ExpiresAt);
            txtExpires.Text = expire.Length > 0 ? $"Действует до {expire}" : string.Empty;
            btnRenew.IsVisible = MozhnoBrand.ShowRenew(info.Status, info.IsTrial, info.DaysLeft);
        }

        var used = info.DevicesUsed.HasValue ? info.DevicesUsed.Value.ToString() : "?";
        txtDevices.Text = info.DeviceLimit > 0
            ? $"Устройств: {used} из {info.DeviceLimit}"
            : $"Устройств: {used}";
    }

    /// <summary>Показать/скрыть правый блок pairing-QR и запустить/остановить поток привязки.</summary>
    private void UpdatePairPanel(bool visible)
    {
        pnlQr.IsVisible = visible;
        rootGrid.ColumnDefinitions[1].Width = new GridLength(visible ? 18 : 0);
        rootGrid.ColumnDefinitions[2].Width = new GridLength(visible ? 330 : 0);
        if (!visible)
        {
            StopPairQr();
            return;
        }
        if (_pairVm == null)
        {
            StartPairQr();
        }
    }

    /// <summary>Создать код привязки и подписаться на состояние (QR, код, таймер, статус).</summary>
    private void StartPairQr()
    {
        var vm = new PairQrViewModel();
        _pairVm = vm;
        _pairSubs.Add(vm.WhenAnyValue(x => x.QrUrl)
            .Subscribe(url => Dispatcher.UIThread.Post(() => UpdateQr(url))));
        _pairSubs.Add(vm.WhenAnyValue(x => x.PairCode)
            .Subscribe(code => Dispatcher.UIThread.Post(() =>
                txtPairCode.Text = code.IsNullOrEmpty() ? string.Empty : $"Код: {code}")));
        _pairSubs.Add(vm.WhenAnyValue(x => x.TimerText)
            .Subscribe(timer => Dispatcher.UIThread.Post(() =>
                txtPairTimer.Text = timer.IsNullOrEmpty() ? string.Empty : $"действует {timer}")));
        _pairSubs.Add(vm.WhenAnyValue(x => x.StatusText)
            .Subscribe(status => Dispatcher.UIThread.Post(() =>
            {
                txtPairStatus.Text = status;
                txtPairStatus.IsVisible = !status.IsNullOrEmpty();
            })));
        _pairSubs.Add(vm.WhenAnyValue(x => x.IsFinished)
            .Subscribe(done =>
            {
                if (!done)
                {
                    return;
                }
                // Подписка получена и добавлена в приложение — применяем её сразу:
                // серверы, карточка подписки (дни/устройства из bootstrap), выбранный сервер.
                Dispatcher.UIThread.Post(async () =>
                {
                    if (_vm != null)
                    {
                        await _vm.ApplyPairedSubscriptionAsync(vm.AddedSubId);
                    }
                    await MozhnoAccountService.RefreshAsync(true);
                    UpdateUi();
                });
            }));
    }

    /// <summary>Остановить опрос привязки и очистить блок QR.</summary>
    private void StopPairQr()
    {
        foreach (var sub in _pairSubs)
        {
            sub.Dispose();
        }
        _pairSubs.Clear();
        var vm = _pairVm;
        _pairVm = null;
        vm?.Stop();
        imgQr.Source = null;
        txtPairCode.Text = string.Empty;
        txtPairTimer.Text = string.Empty;
        txtPairStatus.Text = string.Empty;
        txtPairStatus.IsVisible = false;
    }

    private void UpdateQr(string url)
    {
        if (url.IsNullOrEmpty())
        {
            imgQr.Source = null;
            return;
        }
        try
        {
            _qrBitmap?.Dispose();
            _qrBitmap = null;
            var bytes = QRCodeUtils.GenQRCode(url);
            if (bytes == null)
            {
                imgQr.Source = null;
                return;
            }
            using var ms = new MemoryStream(bytes);
            _qrBitmap = new Bitmap(ms);
            imgQr.Source = _qrBitmap;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("SubscriptionTabView.UpdateQr", ex);
        }
    }
}
