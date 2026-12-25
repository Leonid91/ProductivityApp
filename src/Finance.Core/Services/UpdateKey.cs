namespace ProductivityApp.Finance.Services;

/// <summary>
/// The public half of the key the published versions are signed with. The private half stays on the computer the versions
/// are made on (~/.productivityapp/update-signing-key.pem), never in the repository: tools/Package signs with it.
/// </summary>
public static class UpdateKey
{
    public const string Published = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEz9XOAd4Wy6Y2rJT+xMQdvehebS+A
        MvR9JZqVCzObieW8zwj1CQiJkaK6BAsvZrP5IBrhCLqGsIiv+3d10WuDdQ==
        -----END PUBLIC KEY-----
        """;
}
