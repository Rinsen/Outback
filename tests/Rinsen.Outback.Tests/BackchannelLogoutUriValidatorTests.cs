using Xunit;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-011: the <see cref="BackchannelLogoutUriValidator"/> rejects values
    /// that would turn the provider's outbound logout POST into a server-side
    /// request forgery (SSRF) vector, while still accepting the absolute
    /// http(s) URIs a legitimate Relying Party registers (including loopback
    /// and private hosts used by self-hosted deployments).
    /// </summary>
    public class BackchannelLogoutUriValidatorTests
    {
        [Theory]
        [InlineData("https://rp.example/backchannel-logout")]
        [InlineData("http://rp.example/backchannel-logout")]
        [InlineData("https://rp.example:8443/path?x=1")]
        [InlineData("http://localhost:5000/backchannel-logout")]
        [InlineData("http://192.168.1.10:5000/backchannel-logout")]
        [InlineData("http://[::1]:5000/backchannel-logout")]
        public void TryValidate_AcceptableUri_ReturnsTrue(string uri)
        {
            Assert.True(BackchannelLogoutUriValidator.TryValidate(uri, out var error));
            Assert.Null(error);
        }

        [Theory]
        // The cloud metadata endpoint — the canonical SSRF target.
        [InlineData("http://169.254.169.254/latest/meta-data/")]
        [InlineData("https://169.254.0.1/x")]
        // IPv6 link-local.
        [InlineData("http://[fe80::1]/logout")]
        [InlineData("http://[febf:ffff:ffff:ffff:ffff:ffff:ffff:ffff]/x")]
        public void TryValidate_LinkLocalIpLiteral_ReturnsFalse(string uri)
        {
            Assert.False(BackchannelLogoutUriValidator.TryValidate(uri, out var error));
            Assert.Contains("link-local", error);
        }

        [Theory]
        [InlineData("file:///etc/passwd")]
        [InlineData("ftp://rp.example/logout")]
        public void TryValidate_NonHttpScheme_ReturnsFalse(string uri)
        {
            Assert.False(BackchannelLogoutUriValidator.TryValidate(uri, out var error));
            Assert.Contains("http or https", error);
        }

        [Theory]
        [InlineData("/backchannel-logout")]
        [InlineData("backchannel-logout")]
        [InlineData("not a uri at all")]
        public void TryValidate_RelativeOrInvalid_ReturnsFalse(string uri)
        {
            Assert.False(BackchannelLogoutUriValidator.TryValidate(uri, out var error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void TryValidate_Empty_ReturnsFalse(string? uri)
        {
            Assert.False(BackchannelLogoutUriValidator.TryValidate(uri, out var error));
            Assert.Contains("empty", error);
        }
    }
}
