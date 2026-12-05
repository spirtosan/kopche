using Kopche.Core.Devices;
using Kopche.Core.Network;
using Kopche.Core.Server;
using QRCoder;

namespace Kopche.Agent;

/// <summary>
/// Shows the pairing QR code (only window the agent ever opens, and only on request).
/// The code is renewed when it expires and the window closes itself after a successful pairing.
/// </summary>
internal sealed class PairWindow : Form
{
    private readonly DeckServer _server;
    private readonly PictureBox _qr = new() { SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill, BackColor = Color.White };
    private readonly Label _expires = new() { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Label _address = new() { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DimGray };
    private readonly Label _hint = new() { Dock = DockStyle.Top, Height = 48, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 12f) };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private PairingOffer? _offer;
    private int _knownDevices;

    public PairWindow(DeckServer server)
    {
        _server = server;
        Text = Strings.Get("PairTitle");
        ClientSize = new Size(420, 520);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        BackColor = Color.White;
        Font = new Font("Segoe UI", 10f);

        _hint.Text = Strings.Get("PairHint");
        var renew = new Button { Text = Strings.Get("PairNew"), Dock = DockStyle.Bottom, Height = 36 };
        renew.Click += (_, _) => NewOffer();
        var padding = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24) };
        padding.Controls.Add(_qr);
        Controls.Add(padding);
        Controls.Add(_hint);
        Controls.Add(_address);
        Controls.Add(_expires);
        Controls.Add(renew);

        _knownDevices = server.Registry.All.Count;
        server.Registry.Changed += OnRegistryChanged;
        _timer.Tick += (_, _) => Tick();
        NewOffer();
        _timer.Start();
    }

    private void NewOffer()
    {
        _offer = _server.CreatePairingOffer();
        using var qr = new QRCodeGenerator().CreateQrCode(_offer.Uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(qr).GetGraphic(12);
        _qr.Image?.Dispose();
        _qr.Image = Image.FromStream(new MemoryStream(png));
        var ips = NetworkInfo.LanAddresses();
        _address.Text = ips.Count > 0 ? Strings.Get("PairAddress", string.Join(", ", ips), _server.Options.Port) : Strings.Get("PairNoLan");
        Tick();
    }

    private void Tick()
    {
        if (_offer == null) return;
        var left = _offer.ExpiresAt - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero) { NewOffer(); return; }
        _expires.Text = Strings.Get("PairExpires", $"{(int)left.TotalMinutes}:{left.Seconds:00}");
    }

    private void OnRegistryChanged()
    {
        if (IsDisposed) return;
        BeginInvoke(() =>
        {
            var all = _server.Registry.All;
            if (all.Count <= _knownDevices) { _knownDevices = all.Count; return; }
            _timer.Stop();
            _hint.Text = Strings.Get("PairDone", all[^1].Name);
            _hint.ForeColor = Color.SeaGreen;
            _qr.Image?.Dispose();
            _qr.Image = null;
            var close = new System.Windows.Forms.Timer { Interval = 2000 };
            close.Tick += (_, _) => { close.Stop(); Close(); };
            close.Start();
        });
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _server.Registry.Changed -= OnRegistryChanged;
        _server.Pairing.Cancel(); // a closed window's code must not work any more
        _timer.Dispose();
        _qr.Image?.Dispose();
        base.OnFormClosed(e);
    }
}
