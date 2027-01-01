using v2rayN.Desktop.Base;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

public partial class PairQrWindow : WindowBase<PairQrViewModel>
{
    private Bitmap? _qrBitmap;

    public PairQrWindow()
    {
        InitializeComponent();

        this.WhenActivated(disposables =>
        {
            this.OneWayBind(ViewModel, vm => vm.PairCode, v => v.txtCode.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.TimerText, v => v.txtTimer.Text).DisposeWith(disposables);
            this.OneWayBind(ViewModel, vm => vm.StatusText, v => v.txtStatus.Text).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.RefreshCmd, v => v.btnRefresh).DisposeWith(disposables);
            this.BindCommand(ViewModel, vm => vm.CloseCmd, v => v.btnClose).DisposeWith(disposables);

            this.WhenAnyValue(x => x.ViewModel!.QrUrl)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(url => UpdateQr(url))
                .DisposeWith(disposables);
        });
    }

    private void UpdateQr(string? url)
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
            Logging.SaveLog("PairQrWindow.UpdateQr", ex);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _qrBitmap?.Dispose();
        _qrBitmap = null;
    }
}
