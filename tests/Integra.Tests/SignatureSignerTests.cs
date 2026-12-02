using Integra.Models;
using Integra.Services;
using Xunit;

namespace Integra.Tests;

public sealed class SignatureSignerTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "integra-sig-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Unsigned(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "not a signed program");
        return path;
    }

    [Fact]
    public void Unsigned_file_has_no_signer()
    {
        Assert.Null(SignatureVerifier.GetSignerThumbprint(Unsigned("a.exe")));
    }

    [Fact]
    public void Missing_file_has_no_signer()
    {
        Assert.Null(SignatureVerifier.GetSignerThumbprint(Path.Combine(_dir, "missing.exe")));
    }

    [Fact]
    public void Unsigned_running_copy_cannot_vouch_for_an_installer()
    {
        var ex = Assert.Throws<UserFacingException>(() =>
            SignatureVerifier.RequireSameSigner(Unsigned("setup.exe"), Unsigned("Integra.exe")));
        Assert.Contains("isn't signed", ex.Message);
    }
}
