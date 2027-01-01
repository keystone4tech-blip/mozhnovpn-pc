using Avalonia.Controls.Notifications;
using Avalonia.Controls.Primitives;
using DialogHostAvalonia;
using v2rayN.Desktop.Base;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.Manager;
using System.Runtime.InteropServices;

namespace v2rayN.Desktop.Views;

/// <summary>
/// Главное окно MozhnoVPN (стиль ТВ/мобильного приложения): шапка с логотипом-щитом и
/// вордмарком «MozhnoVPN», три вкладки (Главный · Подписка · Настройки), компактное меню «Справка».
/// </summary>
public partial class MainWindow : WindowBase<MainWindowViewModel>
{
    private static Config _config;
    private readonly WindowNotificationManager? _manager;
    private CheckUpdateView? _checkUpdateView;
    private bool _blCloseByUser;
    private bool _viewsAttached;
    private int _tab;

    public MainWindow()
    {
        InitializeComponent();

        // Подписи вкладок — как в ТВ/мобильном приложении (Подключение · Подписка · Настройки / Connection · Subscription · Settings).
        tabHome.Content = MozhnoL10n.Pick("Подключение", "Connection");
        tabSub.Content = MozhnoL10n.Pick("Подписка", "Subscription");
        tabSettings.Content = MozhnoL10n.Pick("Настройки", "Settings");

        _config = ConfigTextHandler.Config;
        _manager = new WindowNotificationManager(TopLevel.GetTopLevel(this)) { MaxItems = 3, Position = NotificationPosition.TopRight };

        KeyDown += MainWindow_KeyDown;

        tabHome.Click += (_, _) => ShowTab(0);
        tabSub.Click += async (_, _) =>
        {
            ShowTab(1);
            await subView.OnShownAsync();
        };
        tabSettings.Click += (_, _) =>
        {
            ShowTab(2);
            settingsView.LoadState();
        };
        btnUpdateSubs.Click += async (_, _) => await UpdateSubscriptionsAsync();
        btnNewUpdate.Click += (_, _) => ShowCheckUpdate();
        btnHelp.Click += (_, _) => ShowHelpFlyout();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.BlNewUpdate, v => v.btnNewUpdate.IsVisible).DisposeWith(disposables);

            ViewModel.ReadTextFromClipboardInteraction.RegisterHandler(async interaction =>
            {
                var result = await AvaUtils.GetClipboardData(this);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.ScanScreenInteraction.RegisterHandler(async interaction =>
            {
                ShowHideWindow(false);
                await Task.Delay(200);
                var result = QRCodeAvaloniaUtils.CaptureScreen();
                ShowHideWindow(true);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.BrowseImageFileInteraction.RegisterHandler(async interaction =>
            {
                var result = await UI.OpenFileDialog(null);
                interaction.SetOutput(result);
            }).DisposeWith(disposables);

            ViewModel.ShowHideWindowInteraction.RegisterHandler(interaction =>
            {
                ShowHideWindow(interaction.Input);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            // Interaction из ProfilesViewModel/StatusBarViewModel: апстрим регистрировал их в
            // ProfilesView (DataGrid), а в нашем UI ProfilesView не создаётся — без регистрации
            // каждое обновление списка писало в лог «Failed to find a registration for an Interaction»
            // (8.0.14–8.0.16). HomeView перестраивает строки сам, здесь только подтверждаем вызов.
            ViewModel.ProfilesViewModel.DispatcherRefreshServersBizInteraction.RegisterHandler(interaction =>
            {
                Dispatcher.UIThread.Post(() => homeView.NotifyServersChanged(), DispatcherPriority.Default);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ProfilesViewModel.AdjustMainLvColWidthInteraction.RegisterHandler(interaction =>
            {
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ProfilesViewModel.ProfilesFocusInteraction.RegisterHandler(interaction =>
            {
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ProfilesViewModel.SetClipboardDataInteraction.RegisterHandler(async interaction =>
            {
                await AvaUtils.SetClipboardData(this, interaction.Input ?? string.Empty);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ProfilesViewModel.ShareServerInteraction.RegisterHandler(async interaction =>
            {
                if (interaction.Input.IsNotEmpty())
                {
                    await AvaUtils.SetClipboardData(this, interaction.Input);
                    NoticeManager.Instance.Enqueue(ResUI.OperationSuccess);
                }
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.ProfilesViewModel.ShowYesNoInteraction.RegisterHandler(interaction =>
            {
                // Диалог подтверждения в новом UI не подключён: отвечаем «Нет», чтобы не удалять данные молча.
                Logging.SaveLog("ProfilesViewModel.ShowYesNoInteraction (нет диалога): " + interaction.Input + " -> false");
                interaction.SetOutput(false);
            }).DisposeWith(disposables);

            ViewModel.ProfilesViewModel.SaveFileDialogInteraction.RegisterHandler(interaction =>
            {
                interaction.SetOutput(false);
            }).DisposeWith(disposables);

            ViewModel.StatusBarViewModel.SetClipboardDataInteraction.RegisterHandler(async interaction =>
            {
                await AvaUtils.SetClipboardData(this, interaction.Input ?? string.Empty);
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            ViewModel.StatusBarViewModel.DispatcherRefreshIconInteraction.RegisterHandler(interaction =>
            {
                interaction.SetOutput(RxVoid.Default);
            }).DisposeWith(disposables);

            AppEvents.SendSnackMsgRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(async content => await DelegateSnackMsg(content))
              .DisposeWith(disposables);

            AppEvents.AppExitRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(_ => StorageUI())
              .DisposeWith(disposables);

            AppEvents.ShutdownRequested
              .AsObservable()
              .ObserveOn(RxSchedulers.MainThreadScheduler)
              .Subscribe(Shutdown)
              .DisposeWith(disposables);

            if (!_viewsAttached)
            {
                _viewsAttached = true;
                homeView.Attach(ViewModel);
                subView.Attach(ViewModel);
                settingsView.Attach(ViewModel);
            }
        });

        if (Utils.IsWindows())
        {
            Title = "MozhnoVPN";

            if (!Design.IsDesignMode)
            {
                ThreadPool.RegisterWaitForSingleObject(Program.ProgramStarted, OnProgramStarted, null, -1, false);
                HotkeyManager.Instance.Init(_config, OnHotkeyHandler);
            }
        }
        else
        {
            Title = $"{Global.AppName} {Utils.GetVersionInfo()}";
        }

        if (_config.UiItem.AutoHideStartup && Utils.IsWindows())
        {
            WindowState = WindowState.Minimized;
        }
    }

    #region Tabs & menu

    private void ShowTab(int index)
    {
        _tab = index;
        homeView.IsVisible = index == 0;
        subView.IsVisible = index == 1;
        settingsView.IsVisible = index == 2;
        SetTabClass(tabHome, index == 0);
        SetTabClass(tabSub, index == 1);
        SetTabClass(tabSettings, index == 2);
    }

    private static void SetTabClass(Button tab, bool active)
    {
        if (active)
        {
            if (!tab.Classes.Contains("active"))
            {
                tab.Classes.Add("active");
            }
        }
        else
        {
            tab.Classes.Remove("active");
        }
    }

    private async Task UpdateSubscriptionsAsync()
    {
        if (ViewModel == null)
        {
            return;
        }
        try
        {
            await ViewModel.UpdateSubscriptionProcess(string.Empty, false);
            await MozhnoAccountService.RefreshAsync(true);
            NoticeManager.Instance.Enqueue(ResUI.OperationSuccess);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("UpdateSubscriptionsAsync", ex);
        }
    }

    private void ShowCheckUpdate()
    {
        _checkUpdateView ??= new CheckUpdateView();
        _checkUpdateView.ViewModel = ViewModel?.CheckUpdateViewModel;
        DialogHost.Show(_checkUpdateView);
        AppEvents.HasUpdateNotified.Publish(false);
    }

    private void ShowHelpFlyout()
    {
        var panel = new StackPanel { Spacing = 2, MinWidth = 240 };
        void AddLink(string header, string? url)
        {
            if (url.IsNullOrEmpty())
            {
                return;
            }
            var button = new Button
            {
                Content = header,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(12, 7),
            };
            button.Click += (_, _) => ProcUtils.ProcessStart(url);
            panel.Children.Add(button);
        }

        AddLink("Личный кабинет", Global.MozhnoCabinetUrl);
        AddLink("Бот в Telegram", Global.MozhnoBotUrl);
        AddLink("Канал MozhnoVPN", Global.MozhnoChannelUrl);
        AddLink("Политика конфиденциальности", Global.MozhnoPrivacyUrl);
        panel.Children.Add(new Border { Height = 1, Margin = new Thickness(6, 4), Background = Brushes.Transparent });

        var checkUpdate = new Button
        {
            Content = "Проверить обновления",
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 7),
        };
        checkUpdate.Click += (_, _) => ShowCheckUpdate();
        panel.Children.Add(checkUpdate);

        var version = new TextBlock
        {
            Text = $"Версия {Utils.GetVersionInfo()}",
            Margin = new Thickness(12, 6, 12, 4),
            FontSize = 12,
            Opacity = 0.7,
        };
        panel.Children.Add(version);

        var flyout = new Flyout
        {
            Content = panel,
            Placement = PlacementMode.BottomEdgeAlignedRight,
        };
        flyout.ShowAt(btnHelp);
    }

    #endregion Tabs & menu

    #region Event

    private void OnProgramStarted(object state, bool timeout)
    {
        // Второй запуск MozhnoVPN.exe: показываем и поднимаем уже существующее окно
        // (свернутое из трея — разворачиваем), второй процесс сразу выходит.
        Dispatcher.UIThread.Post(BringToFront, DispatcherPriority.Default);
    }

    /// <summary>Показать окно поверх остальных (в т.ч. из трея и из-под другого приложения).</summary>
    public void BringToFront()
    {
        try
        {
            Logging.SaveLog($"BringToFront: был IsVisible={IsVisible} state={WindowState}");
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            ShowHideWindow(true);
            Activate();
            Focus();
            if (OperatingSystem.IsWindows())
            {
                var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (hwnd != IntPtr.Zero)
                {
                    ShowWindow(hwnd, SwRestore);
                    // Windows не даёт фоновому процессу вывести окно на передний план (foreground lock):
                    // короткий Topmost-трюк надёжно поднимает окно над активным приложением.
                    Topmost = true;
                    Topmost = false;
                    SetForegroundWindow(hwnd);
                }
            }
            Logging.SaveLog($"BringToFront: стал IsVisible={IsVisible} state={WindowState} hwnd={(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero)}");
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MainWindow.BringToFront", ex);
        }
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private async Task DelegateSnackMsg(string content)
    {
        _manager?.Show(new Avalonia.Controls.Notifications.Notification(null, content, NotificationType.Information));
        await Task.CompletedTask;
    }

    private void OnHotkeyHandler(EGlobalHotkey e)
    {
        switch (e)
        {
            case EGlobalHotkey.ShowForm:
                Dispatcher.UIThread.Post(() => ShowHideWindow(null));
                break;

            case EGlobalHotkey.SystemProxyClear:
            case EGlobalHotkey.SystemProxySet:
            case EGlobalHotkey.SystemProxyUnchanged:
            case EGlobalHotkey.SystemProxyPac:
                AppEvents.SysProxyChangeRequested.Publish((ESysProxyType)((int)e - 1));
                break;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        if (_blCloseByUser)
        {
            return;
        }

        try
        {
            Logging.SaveLog("OnClosing -> " + e.CloseReason.ToString());

            switch (e.CloseReason)
            {
                case WindowCloseReason.OwnerWindowClosing or WindowCloseReason.WindowClosing:
                    // Сохраняем размер/позицию и при уходе в трей — не только при выходе.
                    StorageUI();
                    if (_config.UiItem.Hide2TrayWhenClose)
                    {
                        e.Cancel = true;
                        ShowHideWindow(false);
                    }
                    else
                    {
                        // Пользователь выключил «Скрывать в трей при закрытии» — выходим из приложения.
                        _blCloseByUser = true;
                        StorageUI();
                        await AppManager.Instance.AppExitAsync(true);
                    }
                    break;

                case WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown:
                    await AppManager.Instance.AppExitAsync(false);
                    break;
            }
        }
        catch (Exception ex)
        {
            // Never let the async void closing handler take the process down.
            Logging.SaveLog("OnClosing", ex);
        }

        base.OnClosing(e);
    }

    private async void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            switch (e.Key)
            {
                case Key.V:
                    await AddServerViaClipboardAsync();
                    break;

                case Key.S:
                    await ScanScreenTaskAsync();
                    break;
            }
        }
        else
        {
            if (e.Key == Key.F5)
            {
                ViewModel?.Reload();
            }
        }
    }

    public async Task AddServerViaClipboardAsync()
    {
        var clipboardData = await AvaUtils.GetClipboardData(this);
        if (clipboardData.IsNotEmpty() && ViewModel != null)
        {
            await ViewModel.AddServerViaClipboardAsync(clipboardData);
        }
    }

    public async Task ScanScreenTaskAsync()
    {
        ShowHideWindow(false);

        await Task.Delay(200);

        var bytes = QRCodeAvaloniaUtils.CaptureScreen();
        if (bytes != null && ViewModel != null)
        {
            await ViewModel.ScanScreenResult(bytes);
        }

        ShowHideWindow(true);
    }

    private void Shutdown(bool obj)
    {
        if (obj is bool b && _blCloseByUser == false)
        {
            _blCloseByUser = b;
        }
        StorageUI();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            HotkeyManager.Instance.Dispose();
            desktop.Shutdown();
        }
    }

    #endregion Event

    #region UI

    public void ShowHideWindow(bool? blShow)
    {
        var bl = blShow ??
                    (Utils.IsLinux() || Utils.IsMacOS()
                    ? (!AppManager.Instance.ShowInTaskbar ^ (WindowState == WindowState.Minimized))
                    : !AppManager.Instance.ShowInTaskbar);
        if (bl)
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
            Activate();
            Focus();
        }
        else
        {
            if (Utils.IsLinux() && _config.UiItem.Hide2TrayWhenClose == false)
            {
                WindowState = WindowState.Minimized;
                return;
            }

            foreach (var ownedWindow in OwnedWindows)
            {
                ownedWindow.Close();
            }
            Hide();
        }

        AppManager.Instance.ShowInTaskbar = bl;
    }

    protected override void OnLoaded(object? sender, RoutedEventArgs e)
    {
        base.OnLoaded(sender, e);
        // Всегда стартуем на вкладке «Подключение» (владелец 01.01.2027 17:35).
        ShowTab(0);
        ApplyPlacement(isStartup: true, "startup");
        HookScreenChanges();
        if (_config.UiItem.AutoHideStartup)
        {
            ShowHideWindow(false);
        }
        // Диагностика запуска: по этой строке в guiLogs видно состояние окна (для проверки с ноутбука,
        // где Get-Process через SSH-сессию всегда даёт MainWindowHandle = 0).
        try
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            Logging.SaveLog($"MainWindow loaded: hwnd={hwnd} IsVisible={IsVisible} state={WindowState} bounds={Bounds} pos={Position} taskbar={AppManager.Instance.ShowInTaskbar}");
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MainWindow.OnLoaded log", ex);
        }
    }

    private const double DesignWidth = 1240;
    private const double DesignHeight = 780;
    private const double DesignMinWidth = 940;
    private const double DesignMinHeight = 620;
    private const double ScreenMargin = 40; // обязательный зазор до края экрана, DIP
    private bool _screenHooked;

    /// <summary>
    /// Пересчёт размера/позиции при смене масштаба Windows (DPR) или параметров монитора.
    /// </summary>
    private void HookScreenChanges()
    {
        if (_screenHooked)
        {
            return;
        }
        _screenHooked = true;
        try
        {
            Screens.Changed += (_, _) => Reflow("screens-changed");
            ScalingChanged += (_, _) => Reflow("scaling-changed");
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MainWindow.HookScreenChanges", ex);
        }
    }

    private void Reflow(string reason)
    {
        Dispatcher.UIThread.Post(() => ApplyPlacement(isStartup: false, reason), DispatcherPriority.Background);
    }

    /// <summary>
    /// Окно обязано целиком влезать в «безопасную зону» экрана С УЧЁТОМ масштаба дисплея.
    /// screen.WorkingArea и screen.Bounds — в физических пикселях, а Width/Height окна Avalonia
    /// считает в DIP, поэтому рабочая область переводится в DIP делением на screen.Scaling
    /// (1.25 при 125%). Безопасная зона = пересечение рабочей области с физическим
    /// прямоугольником (bounds / scaling) — при 1920×1200 @125% это 1536×960 px, то есть ровно
    /// та область, которую владелец видит на скриншотах (DPI-unaware съёмка показывает левый
    /// верхний физический кусок 1536×960 px, и окно 1200 DIP = 1500 px уходило за 1536).
    /// Пределы Min/MaxWidth/Height считаются от безопасной зоны минус зазор ScreenMargin DIP.
    /// При старте сохранённый из конфига размер/позиция ПРОВЕРЯЮТСЯ всегда (не только при первом
    /// запуске): размер режется до лимита, а если окно выходило за зону — оно центрируется.
    /// </summary>
    private void ApplyPlacement(bool isStartup, string reason)
    {
        try
        {
            var screen = (isStartup ? Screens.ScreenFromWindow(this) : null)
                         ?? Screens.ScreenFromPoint(Position)
                         ?? Screens.Primary;
            if (screen == null)
            {
                return;
            }
            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var workArea = screen.WorkingArea;
            var bounds = screen.Bounds;
            var workW = workArea.Width / scaling;
            var workH = workArea.Height / scaling;
            if (workW < 200 || workH < 200)
            {
                return;
            }
            var frame = (FrameSize ?? ClientSize) - ClientSize;

            // Безопасная зона (физические px) и её размер в DIP.
            var safePxW = Math.Min(workArea.Width, (int)Math.Floor(bounds.Width / scaling));
            var safePxH = Math.Min(workArea.Height, (int)Math.Floor(bounds.Height / scaling));
            var safeW = Math.Min(workW, safePxW / scaling);
            var safeH = Math.Min(workH, safePxH / scaling);

            // Лимит клиентской части окна (DIP): безопасная зона минус зазор и рамка окна.
            var limitW = safeW - ScreenMargin - frame.Width;
            var limitH = safeH - ScreenMargin - frame.Height;
            if (limitW < DesignMinWidth)
            {
                limitW = Math.Max(DesignMinWidth / 2, safeW - frame.Width);
            }
            if (limitH < DesignMinHeight)
            {
                limitH = Math.Max(DesignMinHeight / 2, safeH - frame.Height);
            }

            MinWidth = Math.Round(Math.Min(DesignMinWidth, limitW));
            MinHeight = Math.Round(Math.Min(DesignMinHeight, limitH));
            MaxWidth = Math.Round(limitW);
            MaxHeight = Math.Round(limitH);

            var saved = isStartup ? ConfigTextHandler.GetWindowSizeItem(GetType().Name) : null;
            double wantW, wantH;
            if (saved != null)
            {
                wantW = saved.Width;
                wantH = saved.Height;
            }
            else if (!isStartup)
            {
                wantW = Width;
                wantH = Height;
            }
            else
            {
                wantW = DesignWidth;
                wantH = DesignHeight;
            }
            // Жёсткая валидация: сохранённый размер (DIP) не может быть больше лимита
            // (рабочая область/безопасная зона − зазор 40 DIP).
            var width = Math.Clamp(wantW, MinWidth, MaxWidth);
            var height = Math.Clamp(wantH, MinHeight, MaxHeight);
            Width = Math.Round(width);
            Height = Math.Round(height);

            var totalWidth = (Width + frame.Width) * scaling;
            var totalHeight = (Height + frame.Height) * scaling;
            var minX = workArea.X;
            var minY = workArea.Y;
            var maxX = (int)Math.Max(minX, minX + safePxW - totalWidth);
            var maxY = (int)Math.Max(minY, minY + safePxH - totalHeight);
            // Центр безопасной зоны — куда ставим окно, если сохранённая позиция не помещается.
            var centerX = (int)(minX + (safePxW - totalWidth) / 2);
            var centerY = (int)(minY + (safePxH - totalHeight) / 2);

            int x = centerX, y = centerY;
            if (saved?.X is int sx && saved.Y is int sy)
            {
                // Позиция из конфига принимается, только если окно целиком внутри зоны;
                // иначе центрируем (раньше прижимали к краю — окно залипало в углу).
                if (sx >= minX && sx <= maxX && sy >= minY && sy <= maxY)
                {
                    x = sx;
                    y = sy;
                }
            }
            else if (!isStartup)
            {
                var cx = Position.X;
                var cy = Position.Y;
                if (cx >= minX && cx <= maxX && cy >= minY && cy <= maxY)
                {
                    x = cx;
                    y = cy;
                }
            }
            Position = new PixelPoint(Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));

            // Сохранённый в конфиге размер мог быть подрезан — сразу держим в памяти конфига
            // корректные значения (в DIP), чтобы при выходе на диск ушёл уже подрезанный размер.
            if (isStartup)
            {
                ConfigTextHandler.SaveWindowSizeItem(GetType().Name, Width, Height, Position.X, Position.Y);
            }

            Logging.SaveLog($"MainWindow placement[{reason}]: scaling={scaling:0.###} screen={bounds.Width}x{bounds.Height}px work={workArea.Width}x{workArea.Height}px({workW:0}x{workH:0}dip) safe={safePxW}x{safePxH}px limits={MinWidth}x{MinHeight}..{MaxWidth}x{MaxHeight} size={Width}x{Height}dip pos={Position} frame={frame.Width:0}x{frame.Height:0} bounds={Bounds}");
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MainWindow.ApplyPlacement", ex);
        }
    }

    private void StorageUI()
    {
        if (WindowState != WindowState.Normal)
        {
            return;
        }
        ConfigTextHandler.SaveWindowSizeItem(GetType().Name, Width, Height, Position.X, Position.Y);
    }

    #endregion UI
}
