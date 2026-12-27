using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using PhoneBox.Agent;
using Xunit;

// #2032: macOS checks revocation only over OCSP, so a CRL-only certificate (Gmail's) ends as "unknown"; that alone is accepted
public class MailRevocationTests
{
    private const X509ChainStatusFlags Unknown = X509ChainStatusFlags.RevocationStatusUnknown;
    private const X509ChainStatusFlags Offline = X509ChainStatusFlags.OfflineRevocation;

    [Fact]
    public void AGoodChainIsAccepted() => Assert.True(MailMonitor.RevocationOnlyUnknown(SslPolicyErrors.None, null));

    [Fact]
    public void OnlyAnUnknownRevocationIsAccepted()
    {
        Assert.True(MailMonitor.RevocationOnlyUnknown(SslPolicyErrors.RemoteCertificateChainErrors, [Unknown | Offline, Unknown | Offline]));
        Assert.True(MailMonitor.RevocationOnlyUnknown(SslPolicyErrors.RemoteCertificateChainErrors, [Unknown, X509ChainStatusFlags.NoError]));
    }

    [Theory]
    [InlineData(X509ChainStatusFlags.Revoked)]
    [InlineData(X509ChainStatusFlags.Revoked | X509ChainStatusFlags.RevocationStatusUnknown)]
    [InlineData(X509ChainStatusFlags.NotTimeValid)]
    [InlineData(X509ChainStatusFlags.UntrustedRoot)]
    [InlineData(X509ChainStatusFlags.PartialChain | X509ChainStatusFlags.RevocationStatusUnknown)]
    public void AnyOtherChainProblemIsStillRefused(X509ChainStatusFlags flags) =>
        Assert.False(MailMonitor.RevocationOnlyUnknown(SslPolicyErrors.RemoteCertificateChainErrors, [flags, Unknown]));

    [Fact]
    public void ANameMismatchOrNoCertificateIsStillRefused()
    {
        Assert.False(MailMonitor.RevocationOnlyUnknown(SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors, [Unknown]));
        Assert.False(MailMonitor.RevocationOnlyUnknown(SslPolicyErrors.RemoteCertificateNotAvailable, null));
        Assert.False(MailMonitor.RevocationOnlyUnknown(SslPolicyErrors.RemoteCertificateChainErrors, []));
        Assert.False(MailMonitor.RevocationOnlyUnknown(SslPolicyErrors.RemoteCertificateChainErrors, [X509ChainStatusFlags.NoError]));
    }
}
