using System.Text.Json;
using FactsPDF.CompatHost;
using NUnit.Framework;

namespace FactsPDF.Tests;

[TestFixture]
public sealed class CompatHostTests
{
    private static readonly Renderer EmptyRenderer = new(new HostEnvironment([], new Dictionary<string, string>(), ""));

    private static HostResponse Render(string html, params HostResource[] resources)
        => EmptyRenderer.Render(new HostRequest("1", html, resources));

    [Test]
    public void APageComesBackAsAPdf()
    {
        var response = Render("<p>a</p>");
        Assert.That(response.Pdf, Is.Not.Null);
        Assert.That(Convert.FromBase64String(response.Pdf!)[..5], Is.EqualTo("%PDF-"u8.ToArray()));
    }

    [Test]
    public void ARefusalKeepsItsCodeAndDropsTheLocation()
    {
        var response = Render("<div style='display:contents'>a</div>");
        Assert.That((response.Code, response.Message?.Contains("Location")), Is.EqualTo(("FPDF1202", false)));
        Assert.That(response.Message, Does.Not.StartWith("FPDF1202:"));
    }

    [Test]
    public void InvalidCssIsDroppedAsInABrowser()
        => Assert.That(Render("<p style='color:banana'>a</p>").Pdf, Is.Not.Null);

    [Test]
    public void TheSameCaseGivesTheSameBytes()
        => Assert.That(Render("<p>a</p>").Pdf, Is.EqualTo(Render("<p>a</p>").Pdf));

    [Test]
    public void AMissingResourceFileIsAHostErrorNotARefusal()
        => Assert.That(Render("<p>a</p>", new HostResource("image", "x", "missing.png")).Crash, Does.Contain("FileNotFoundException"));

    [Test]
    public void EmptyJsonObjectEnvironmentUsesBuiltInDefaults()
    {
        var environment = JsonSerializer.Deserialize("{}", HostJsonContext.Default.HostEnvironment)!;
        var response = new Renderer(environment).Render(new HostRequest("1", "<p>a</p>"));
        Assert.That(response.Pdf, Is.Not.Null);
    }

    [Test]
    public void PinnedFamiliesActAsDefaultGlyphFallbackWithinChainLimit()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"factspdf-compat-host-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var primaryPath = Path.Combine(dir, "primary.ttf");
            var fallbackPath = Path.Combine(dir, "fallback.ttf");
            var thirdPath = Path.Combine(dir, "third.ttf");
            File.WriteAllBytes(primaryPath, FontFixture.Create());
            File.WriteAllBytes(fallbackPath, FontFixture.Create(extraScalars: [0x2605]));
            File.WriteAllBytes(thirdPath, FontFixture.Create());

            var environment = new HostEnvironment(
                [
                    new Family("Fallback", fallbackPath, fallbackPath, fallbackPath, fallbackPath),
                    new Family("Primary", primaryPath, primaryPath, primaryPath, primaryPath),
                    new Family("Third", thirdPath, thirdPath, thirdPath, thirdPath),
                    new Family("Primary Alias", primaryPath, primaryPath, primaryPath, primaryPath),
                ],
                new Dictionary<string, string>(),
                "Primary");

            var renderer = new Renderer(environment);
            Assert.That(renderer.Render(new HostRequest("1", "<p>&#x2605;</p>")).Pdf, Is.Not.Null);
            Assert.That(renderer.Render(new HostRequest("2", "<p><b>&#x2605;</b></p>")).Pdf, Is.Not.Null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
