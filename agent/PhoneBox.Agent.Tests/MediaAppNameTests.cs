using PhoneBox.Agent;
using Xunit;

// The player name Now playing shows (and the lyrics widget's per-player offset matches on): well known players get a
// friendly name, anything else is the app's ID without its last dotted part.
public sealed class MediaAppNameTests
{
    [Theory]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", "Apple Music")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("Chrome", "Chrome")]
    [InlineData("Claude_pzs8sxrjxfjjc", "Claude")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    [InlineData("org.videolan.vlc", "VLC")]
    [InlineData("VideoLAN.VLC_paz6r1rewnh0a!App", "VLC")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\VideoLAN\VLC\vlc.exe", "VLC")]
    [InlineData("Vivaldi.Q7K2VLCAEXAMPLEONLY234567Z", "Vivaldi")] // the hash only happens to hold "vlc"
    [InlineData("SomeCompany.SomePlayer!App", "SomeCompany")]
    [InlineData("F0DC299D809B9700", "Zen")] // #2017: Zen's id is a hash of its install folder, like Firefox's
    [InlineData("zen", "Zen")]
    [InlineData(@"C:\Program Files\Zen Browser\zen.exe", "Zen")]
    [InlineData("citizen", "citizen")]
    public void KnownPlayersGetTheirNameAndOthersTheirId(string id, string expected)
        => Assert.Equal(expected, MediaAppName.Friendly(id));
}
