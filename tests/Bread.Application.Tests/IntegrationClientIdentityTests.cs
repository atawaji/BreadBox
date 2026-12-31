namespace Bread.Application.Tests;

using Bread.Application.Integrations;

public sealed class IntegrationClientIdentityTests
{
    private static readonly string Digest = new('a', IntegrationClientIdentity.Sha256HexLength);

    [Fact]
    public void TryCreate_NormalizesPathAndLowercasesDigest()
    {
        var identity = IntegrationClientIdentity.TryCreate(
            @"C:\Apps\Sample\client.exe",
            Digest.ToUpperInvariant(),
            4096);

        Assert.NotNull(identity);
        Assert.Equal(@"C:\Apps\Sample\client.exe", identity!.ExecutablePath);
        Assert.Equal(Digest, identity.ExecutableSha256);
        Assert.Equal(4096, identity.ExecutableSizeBytes);
        Assert.Equal("client.exe", identity.ExecutableFileName);
        Assert.Equal("client.exe", identity.ToString());
        Assert.True(identity.Matches(IntegrationClientIdentity.TryCreate(
            @"c:\apps\sample\CLIENT.EXE",
            Digest,
            4096)));
    }

    [Fact]
    public void TryCreate_AcceptsPathLimitsAndSizeLimitsAtBoundary()
    {
        var maxSize = IntegrationClientIdentity.TryCreate(@"C:\a.exe", Digest, IntegrationClientIdentity.MaxExecutableSizeBytes);
        Assert.NotNull(maxSize);

        var root = @"C:\";
        var extension = ".exe";
        var path = root + new string('x', IntegrationClientIdentity.MaxExecutablePathLength - root.Length - extension.Length) + extension;
        Assert.Equal(IntegrationClientIdentity.MaxExecutablePathLength, path.Length);
        Assert.NotNull(IntegrationClientIdentity.TryCreate(path, Digest, 1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("C:\\bad\nname.exe")]
    public void TryCreate_InvalidPath_ReturnsNull(string? path)
    {
        Assert.Null(IntegrationClientIdentity.TryCreate(path, Digest, 100));
    }

    [Fact]
    public void TryCreate_PathOverLimit_ReturnsNull()
    {
        var root = @"C:\";
        var extension = ".exe";
        var path = root + new string('x', IntegrationClientIdentity.MaxExecutablePathLength - root.Length - extension.Length + 1) + extension;
        Assert.Null(IntegrationClientIdentity.TryCreate(path, Digest, 100));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zz")]
    public void TryCreate_InvalidDigest_ReturnsNull(string? digest)
    {
        Assert.Null(IntegrationClientIdentity.TryCreate(@"C:\a.exe", digest, 100));
        Assert.Null(IntegrationClientIdentity.TryCreate(@"C:\a.exe", new string('g', 64), 100));
        Assert.Null(IntegrationClientIdentity.TryCreate(@"C:\a.exe", new string('a', 63), 100));
        Assert.Null(IntegrationClientIdentity.TryCreate(@"C:\a.exe", new string('a', 65), 100));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(IntegrationClientIdentity.MaxExecutableSizeBytes + 1)]
    public void TryCreate_SizeOutOfRange_ReturnsNull(long size)
    {
        Assert.Null(IntegrationClientIdentity.TryCreate(@"C:\a.exe", Digest, size));
    }

    [Fact]
    public void Matches_RequiresSamePathDigestAndSize()
    {
        var identity = IntegrationClientIdentity.TryCreate(@"C:\Apps\client.exe", Digest, 100)!;
        var otherPath = IntegrationClientIdentity.TryCreate(@"C:\Other\client.exe", Digest, 100)!;
        var otherDigest = IntegrationClientIdentity.TryCreate(@"C:\Apps\client.exe", new string('b', 64), 100)!;
        var otherSize = IntegrationClientIdentity.TryCreate(@"C:\Apps\client.exe", Digest, 101)!;

        Assert.True(identity.Matches(identity));
        Assert.False(identity.Matches(null));
        Assert.False(identity.Matches(otherPath));
        Assert.False(identity.Matches(otherDigest));
        Assert.False(identity.Matches(otherSize));
    }
}
