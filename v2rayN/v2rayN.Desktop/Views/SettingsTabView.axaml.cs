namespace v2rayN.Desktop.Views;

/// <summary>Вкладка «Настройки»: простые переключатели (тема, язык, автозапуск, трей, прокси, TUN) + свёрнутые «Расширенные».</summary>
public partial class SettingsTabView : UserControl
{
    private MainWindowViewModel? _vm;
    private bool _loading;

    public SettingsTabView()
    {
        InitializeComponent();

        segLight.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(segLight).Properties.IsLeftButtonPressed)
            {
                await SetThemeAsync(false);
            }
        };
        segDark.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(segDark).Properties.IsLeftButtonPressed)
            {
                await SetThemeAsync(true);
            }
        };
        segRu.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(segRu).Properties.IsLeftButtonPressed)
            {
                await SetLanguageAsync("ru");
            }
        };
        segEn.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(segEn).Properties.IsLeftButtonPressed)
            {
                await SetLanguageAsync("en");
            }
        };

        chkAutoRun.IsCheckedChanged += async (_, _) =>
        {
            if (_loading)
            {
                return;
            }
            var on = chkAutoRun.IsChecked == true;
            try
            {
                var config = ConfigTextHandler.Config;
                config.GuiItem.AutoRun = on;
                await AutoStartupHandler.UpdateTask(config);
                await ConfigTextHandler.SaveConfig();
            }
            catch (Exception ex)
            {
                Logging.SaveLog("SettingsTabView.AutoRun", ex);
            }
        };

        chkHide2Tray.IsCheckedChanged += async (_, _) =>
        {
            if (_loading)
            {
                return;
            }
            ConfigTextHandler.Config.UiItem.Hide2TrayWhenClose = chkHide2Tray.IsChecked == true;
            await ConfigTextHandler.SaveConfig();
        };

        chkSysProxy.IsCheckedChanged += async (_, _) =>
        {
            if (_loading)
            {
                return;
            }
            var on = chkSysProxy.IsChecked == true;
            StatusBarViewModel.Instance.SystemProxySelected = on
                ? (int)ESysProxyType.ForcedChange
                : (int)ESysProxyType.ForcedClear;
            await ConfigTextHandler.SaveConfig();
        };

        chkTun.IsCheckedChanged += async (_, _) =>
        {
            if (_loading)
            {
                return;
            }
            StatusBarViewModel.Instance.EnableTun = chkTun.IsChecked == true;
            await ConfigTextHandler.SaveConfig();
        };

        btnAdv.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(btnAdv).Properties.IsLeftButtonPressed)
            {
                return;
            }
            advPanel.IsVisible = !advPanel.IsVisible;
            txtAdv.Text = advPanel.IsVisible ? "Свернуть" : "Показать";
        };

        WireButton(btnRouting, async () => await SafeRunAsync(vm => vm.OpenRoutingSettingsAsync()));
        WireButton(btnDns, async () => await SafeRunAsync(vm => vm.OpenDnsSettingsAsync()));
        WireButton(btnHotkey, async () => await SafeRunAsync(vm => vm.OpenHotkeySettingsAsync()));
        WireButton(btnSubSetting, async () => await SafeRunAsync(vm => vm.OpenSubSettingsAsync()));
        WireButton(btnAllOptions, async () => await SafeRunAsync(vm => vm.OpenOptionSettingsAsync()));
        WireButton(btnFolder, async () => await SafeRunAsync(vm => vm.OpenFileLocationAsync()));

        WireButton(btnCabinet, () => OpenUrl(Global.MozhnoCabinetUrl));
        WireButton(btnBot, () => OpenUrl(MozhnoAccountService.Current.BotUrl ?? Global.MozhnoBotUrl));
        WireButton(btnChannel, () => OpenUrl(Global.MozhnoChannelUrl));
        WireButton(btnPrivacy, () => OpenUrl(Global.MozhnoPrivacyUrl));
        WireButton(btnSource, () => OpenUrl(Global.MozhnoSourceUrl));

        // «Выйти» — то же, что пункт «Выход» в трее: остановить ядро, снять прокси, сохранить конфиг, закрыть приложение.
        WireButton(btnExit, async () =>
        {
            try
            {
                await AppManager.Instance.AppExitAsync(false);
                AppManager.Instance.Shutdown(true);
            }
            catch (Exception ex)
            {
                Logging.SaveLog("SettingsTabView.Exit", ex);
            }
        });
    }

    public void Attach(MainWindowViewModel vm)
    {
        _vm = vm;
        LoadState();
    }

    private static void WireButton(Border element, Func<Task> action)
    {
        element.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(element).Properties.IsLeftButtonPressed)
            {
                await action();
            }
        };
    }

    private static void WireButton(Border element, Action action)
    {
        element.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(element).Properties.IsLeftButtonPressed)
            {
                action();
            }
        };
    }

    private async Task SafeRunAsync(Func<MainWindowViewModel, Task> action)
    {
        if (_vm == null)
        {
            return;
        }
        try
        {
            await action(_vm);
            LoadState();
        }
        catch (Exception ex)
        {
            Logging.SaveLog("SettingsTabView", ex);
        }
    }

    private static void OpenUrl(string? url)
    {
        if (url.IsNotEmpty())
        {
            ProcUtils.ProcessStart(url);
        }
    }

    public void LoadState()
    {
        _loading = true;
        try
        {
            var config = ConfigTextHandler.Config;
            var dark = (config.UiItem.CurrentTheme ?? nameof(ETheme.Dark)) != nameof(ETheme.Light);
            SetSeg(segDark, dark);
            SetSeg(segLight, !dark);

            var ru = (config.UiItem.CurrentLanguage ?? "ru") == "ru";
            SetSeg(segRu, ru);
            SetSeg(segEn, !ru);

            chkAutoRun.IsChecked = config.GuiItem.AutoRun;
            chkHide2Tray.IsChecked = config.UiItem.Hide2TrayWhenClose;
            chkSysProxy.IsChecked = config.SystemProxyItem.SysProxyType == ESysProxyType.ForcedChange;
            chkTun.IsChecked = config.TunModeItem.EnableTun;
            txtVersion.Text = $"Версия {Utils.GetVersionInfo()}";
        }
        catch (Exception ex)
        {
            Logging.SaveLog("SettingsTabView.LoadState", ex);
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task SetThemeAsync(bool dark)
    {
        var config = ConfigTextHandler.Config;
        config.UiItem.CurrentTheme = dark ? nameof(ETheme.Dark) : nameof(ETheme.Light);
        if (Application.Current != null)
        {
            Application.Current.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        }
        await ConfigTextHandler.SaveConfig();
        SetSeg(segDark, dark);
        SetSeg(segLight, !dark);
    }

    private async Task SetLanguageAsync(string lang)
    {
        var config = ConfigTextHandler.Config;
        if (config.UiItem.CurrentLanguage == lang)
        {
            return;
        }
        config.UiItem.CurrentLanguage = lang;
        Thread.CurrentThread.CurrentUICulture = new(lang);
        CultureInfo.DefaultThreadCurrentUICulture = new(lang);
        await ConfigTextHandler.SaveConfig();
        SetSeg(segRu, lang == "ru");
        SetSeg(segEn, lang != "ru");
        NoticeManager.Instance.Enqueue(ResUI.NeedRebootTips);
    }

    private static void SetSeg(Border element, bool active)
    {
        if (active)
        {
            if (!element.Classes.Contains("active"))
            {
                element.Classes.Add("active");
            }
        }
        else
        {
            element.Classes.Remove("active");
        }
    }
}
