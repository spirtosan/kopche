using Kopche.Core.Devices;
using Microsoft.Extensions.Time.Testing;

namespace Kopche.Core.Tests;

public class PairingServiceTests
{
    [Fact]
    public void Secret_expires_after_five_minutes()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var svc = new PairingService(time);
        var offer = svc.CreateOffer("a", "PC", ["192.168.1.2"], 48200);
        time.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        Assert.Equal(PairingService.Result.Expired, svc.TryConsume(offer.Secret));
    }

    [Fact]
    public void Secret_is_valid_within_five_minutes_and_only_once()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var svc = new PairingService(time);
        var offer = svc.CreateOffer("a", "PC", ["192.168.1.2"], 48200);
        time.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(PairingService.Result.Ok, svc.TryConsume(offer.Secret));
        Assert.Equal(PairingService.Result.Invalid, svc.TryConsume(offer.Secret));
    }

    [Fact]
    public void Cancel_invalidates_the_offer()
    {
        var svc = new PairingService();
        var offer = svc.CreateOffer("a", "PC", [], 48200);
        svc.Cancel();
        Assert.Equal(PairingService.Result.Invalid, svc.TryConsume(offer.Secret));
    }

    [Fact]
    public void Device_names_are_made_unique()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kopche-reg-" + Guid.NewGuid().ToString("N")[..6]);
        var reg = new DeviceRegistry(dir);
        Assert.Equal("Moto", reg.Add("Moto", null).device.Name);
        Assert.Equal("Moto 2", reg.Add("Moto", null).device.Name);
        Directory.Delete(dir, true);
    }
}
