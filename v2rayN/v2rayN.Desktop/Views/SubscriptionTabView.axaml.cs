namespace v2rayN.Desktop.Views;

/// <summary>Вкладка «Подписка»: статус, дни/трафик/дата окончания, устройства, продление, QR на бота и «Добавить с телефона».</summary>
public partial class SubscriptionTabView : UserControl
{
    private MainWindowViewModel? _vm;
    private Bitmap? _qrBitmap;
    private readonly DispatcherTimer _timer;
    private bool _attached;

    public SubscriptionTabView()
    {
        InitializeComponent();

        btnRenew.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(btnRenew).Properties.IsLeftButtonPressed)
            {
                ProcUtils.ProcessStart(MozhnoAccountService.Current.BotUrl ?? Global.MozhnoBotUrl);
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
        UpdateQr(info.BotUrl ?? Global.MozhnoBotUrl);

        if (!info.HasData)
        {
            txtTitle.Text = info.Status == "none" ? "Подписка не добавлена" : "Подписка";
            txtBody.Text = info.Status == "none"
                ? "На этом компьютере ещё нет подписки. Добавьте её с телефона по QR-коду или в личном кабинете."
                : "Загружаем данные подписки…";
            txtSummary.Text = string.Empty;
            txtExpires.Text = string.Empty;
            txtDevices.Text = "Устройств: —";
            btnRenew.IsVisible = false;
            return;
        }

        if (info.IsExpired)
        {
            txtTitle.Text = "Подписка закончилась";
            txtBody.Text = "Доступ к серверам приостановлен. Продлите подписку, чтобы снова подключиться.";
            txtSummary.Text = string.Empty;
            txtExpires.Text = string.Empty;
            btnRenew.IsVisible = true;
        }
        else
        {
            txtTitle.Text = info.IsTrial ? "Пробный период" : "Подписка активна";
            txtBody.Text = "Серверы доступны. Продлите подписку заранее, чтобы не потерять доступ.";
            var days = MozhnoBrand.DaysWord(info.DaysLeft);
            var traffic = info.TrafficLimitGb > 0
                ? $"{MozhnoBrand.FormatTraffic(info.TrafficUsedGb)} из {MozhnoBrand.FormatTraffic(info.TrafficLimitGb)}"
                : "трафик безлимитный";
            txtSummary.Text = $"Осталось {info.DaysLeft} {days} · {traffic}";
            var expire = MozhnoBrand.FormatExpire(info.ExpiresAt);
            txtExpires.Text = expire.Length > 0 ? $"Действует до {expire}" : string.Empty;
            btnRenew.IsVisible = MozhnoBrand.ShowRenew(info.Status, info.IsTrial, info.DaysLeft);
        }

        var used = info.DevicesUsed.HasValue ? info.DevicesUsed.Value.ToString() : "?";
        txtDevices.Text = info.DeviceLimit > 0
            ? $"Устройств: {used} из {info.DeviceLimit}"
            : $"Устройств: {used}";
    }

    private void UpdateQr(string url)
    {
        if (url.IsNullOrEmpty())
        {
            return;
        }
        try
        {
            _qrBitmap?.Dispose();
            _qrBitmap = null;
            var bytes = QRCodeUtils.GenQRCode(url);
            if (bytes == null)
            {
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
