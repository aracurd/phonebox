using PhoneBox.Agent;
using Xunit;

/// <summary>The settings page's tab icon: Safari shows none from an ICO whose entries are PNG, so it is also served as a PNG (#2201).</summary>
public sealed class FaviconTests
{
    [Fact]
    public void ThePngIconIsA32PixelPngAndTheIcosOwn32PixelPicture()
    {
        using var png = AppPaths.Resource("favicon-32.png");
        Assert.NotNull(png);
        var bytes = new MemoryStream();
        png!.CopyTo(bytes);
        var b = bytes.ToArray();
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, b[..4]);
        // IHDR: width and height, big-endian, at bytes 16-23
        Assert.Equal(32, (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19]);
        Assert.Equal(32, (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]);

        // the same picture as the ICO's 32 px entry, so the two can't drift apart
        using var ico = AppPaths.Resource("phonebox.ico");
        var all = new MemoryStream();
        ico!.CopyTo(all);
        var i = all.ToArray();
        var count = BitConverter.ToUInt16(i, 4);
        byte[]? entry = null;
        for (var n = 0; n < count; n++)
        {
            var at = 6 + 16 * n;
            if (i[at] != 32) continue;
            var size = BitConverter.ToInt32(i, at + 8);
            var offset = BitConverter.ToInt32(i, at + 12);
            entry = i[offset..(offset + size)];
        }
        Assert.Equal(entry, b);
    }

    [Fact]
    public void TheSettingsPageNamesThePngIconBeforeTheIco()
    {
        using var page = AppPaths.Resource("settings.html");
        var html = new StreamReader(page!).ReadToEnd();
        // the whole tags, so a commented-out or re-purposed link (rel="preload") does not pass
        const string pngTag = "<link rel=\"icon\" type=\"image/png\" sizes=\"32x32\" href=\"/favicon-32.png\">";
        const string icoTag = "<link rel=\"icon\" href=\"/favicon.ico\">";
        var png = html.IndexOf(pngTag, StringComparison.Ordinal);
        var ico = html.IndexOf(icoTag, StringComparison.Ordinal);
        Assert.True(png >= 0 && ico > png);
        Assert.DoesNotContain("<!-- " + pngTag, html);
    }
}
