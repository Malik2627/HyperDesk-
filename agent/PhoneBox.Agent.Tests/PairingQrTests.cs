using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

[Collection("Pairing")]
public sealed class PairingQrTests
{
    [Fact]
    public void QrCodeSvgProducesValidSvgForPairingPayload()
    {
        var payload = JsonSerializer.Serialize(new
        {
            app = "HyperDesk",
            name = "TEST-LAPTOP",
            hosts = new[] { "192.168.1.42" },
            port = 8766,
            pin = new string('a', 64),
            token = new string('b', 32),
        });
        var svg = QrCodeSvg.GenerateSvg(payload);
        Assert.StartsWith("<svg ", svg);
        Assert.Contains("viewBox=", svg);
        Assert.Contains("<path ", svg);
    }

    [Fact]
    public void SingleDeviceLockRejectsSecondPhoneUntilUnlinked()
    {
        PairingSecurityService.UnlinkDevice();
        try
        {
            Assert.False(PairingSecurityService.IsAuthorized("phone-a"));
            Assert.True(PairingSecurityService.PairDevice("phone-a", "Phone A", "Model A", "Wi-Fi", "192.168.1.50"));
            Assert.True(PairingSecurityService.IsAuthorized("phone-a"));
            Assert.False(PairingSecurityService.IsAuthorized("phone-b"));

            // Second phone cannot overwrite while Phone A is linked
            Assert.False(PairingSecurityService.PairDevice("phone-b", "Phone B", "Model B", "USB", "127.0.0.1"));
            Assert.True(PairingSecurityService.IsAuthorized("phone-a"));
            Assert.False(PairingSecurityService.IsAuthorized("phone-b"));

            // After unlink, Phone B can pair
            PairingSecurityService.UnlinkDevice();
            Assert.False(PairingSecurityService.IsAuthorized("phone-a"));
            Assert.True(PairingSecurityService.PairDevice("phone-b", "Phone B", "Model B", "Wi-Fi", "192.168.1.51"));
            Assert.True(PairingSecurityService.IsAuthorized("phone-b"));
        }
        finally
        {
            PairingSecurityService.UnlinkDevice();
        }
    }

    [Fact]
    public void RotatingQrPayloadIncludesHyperDeskAndLanPort()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hyperdesk-qr-test-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{}");
        try
        {
            var cfg = new ConfigStore(path);
            var svc = new PairingSecurityService();
            var json = JsonSerializer.SerializeToElement(svc.GetRotatingQrPayload(cfg, 8766, forceRefresh: true));
            Assert.Equal("HyperDesk", json.GetProperty("app").GetString());
            Assert.Equal(8766, json.GetProperty("port").GetInt32());
            var token = json.GetProperty("token").GetString()!;
            var code = json.GetProperty("code").GetString()!;
            Assert.True(svc.VerifyRotatingToken(token));
            Assert.True(svc.VerifyRotatingToken(code));
            Assert.False(svc.VerifyRotatingToken("invalid"));
            Assert.True(json.GetProperty("lanActive").GetBoolean());
            Assert.StartsWith("<svg ", json.GetProperty("qrSvg").GetString());

            var inactive = JsonSerializer.SerializeToElement(svc.GetRotatingQrPayload(cfg, 8766, forceRefresh: false, lanActive: false));
            Assert.False(inactive.GetProperty("lanActive").GetBoolean());
            Assert.Equal("", inactive.GetProperty("pin").GetString());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
