using System.Security.Cryptography;
using ProductivityApp.Finance.Services;

namespace ProductivityApp.Finance.UnitTests.Services;

/// <summary>The key the installed apps check the published versions with.</summary>
public class UpdateKeyTests
{
    [Fact]
    public void Published_Always_IsAPublicKeyOnly()
    {
        using var key = ECDsa.Create();

        key.ImportFromPem(UpdateKey.Published);

        Assert.Equal(256, key.KeySize);
        Assert.Throws<CryptographicException>(() => key.ExportParameters(includePrivateParameters: true));
    }
}
