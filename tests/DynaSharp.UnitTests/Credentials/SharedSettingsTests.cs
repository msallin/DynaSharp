using DynaSharp.Configuration;
using static DynaSharp.UnitTests.Credentials.CredentialsTestSupport;

namespace DynaSharp.UnitTests.Credentials;

public sealed class SharedSettingsTests
{
    private static readonly string Home = Path.Combine("/home", "a");
    private static readonly string DefaultConfigPath = Path.Combine(Home, ".aws", "config");

    [Test]
    public async Task Read_VariableSet_WinsOverTheProfile()
    {
        // Arrange
        var files = Files((DefaultConfigPath, "[default]\nsts_regional_endpoints = legacy\n"));

        // Act
        var value = new SharedSettings(Env(("HOME", Home), ("AWS_STS_REGIONAL_ENDPOINTS", "regional")), files).Read("AWS_STS_REGIONAL_ENDPOINTS", "sts_regional_endpoints");

        // Assert
        await Assert.That(value).IsEqualTo("regional");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    public async Task Read_VariableUnsetOrEmpty_ReadsTheSelectedProfile(string? variable)
    {
        // Arrange
        var files = Files((DefaultConfigPath, "[default]\nsts_regional_endpoints = regional\n[profile dev]\nsts_regional_endpoints = legacy\n"));
        var environment = Env(("HOME", Home), ("AWS_PROFILE", "dev"), ("AWS_STS_REGIONAL_ENDPOINTS", variable!));

        // Act
        var value = new SharedSettings(environment, files).Read("AWS_STS_REGIONAL_ENDPOINTS", "sts_regional_endpoints");

        // Assert
        await Assert.That(value).IsEqualTo("legacy");
    }

    [Test]
    public async Task Read_MalformedFile_IsUnset()
    {
        // Arrange
        var files = Files((DefaultConfigPath, "oops\n"));

        // Act
        var value = new SharedSettings(Env(("HOME", Home)), files).Read("AWS_STS_REGIONAL_ENDPOINTS", "sts_regional_endpoints");

        // Assert
        await Assert.That(value).IsNull();
    }

    [Test]
    public async Task Read_NoFile_IsUnset()
    {
        // Arrange (nothing to arrange)

        // Act
        var value = new SharedSettings(Env(("HOME", Home)), NoFiles).Read("AWS_STS_REGIONAL_ENDPOINTS", "sts_regional_endpoints");

        // Assert
        await Assert.That(value).IsNull();
    }

    [Test]
    public async Task Read_ProfileWithoutTheSetting_IsUnset()
    {
        // Arrange
        var files = Files((DefaultConfigPath, "[default]\nregion = eu-west-1\n"));

        // Act
        var value = new SharedSettings(Env(("HOME", Home)), files).Read("AWS_STS_REGIONAL_ENDPOINTS", "sts_regional_endpoints");

        // Assert
        await Assert.That(value).IsNull();
    }

    [Test]
    public async Task Read_TwoSettingsFromTheProfile_ReadsEachFileOnce()
    {
        // Arrange
        var reads = 0;
        var files = Files((DefaultConfigPath, "[default]\nsts_regional_endpoints = legacy\nregion = eu-west-1\n"));
        var shared = new SharedSettings(Env(("HOME", Home)), path =>
        {
            reads++;
            return files(path);
        });

        // Act
        _ = shared.Read("AWS_STS_REGIONAL_ENDPOINTS", "sts_regional_endpoints");
        _ = shared.Read("AWS_REGION", "region");

        // Assert
        await Assert.That(reads).IsEqualTo(2);
    }

    [Test]
    public async Task Read_VariableSet_ReadsNoFile()
    {
        // Arrange
        var reads = 0;
        var shared = new SharedSettings(Env(("HOME", Home), ("AWS_REGION", "eu-west-1")), path =>
        {
            reads++;
            return null;
        });

        // Act
        _ = shared.Read("AWS_REGION", "region");

        // Assert
        await Assert.That(reads).IsEqualTo(0);
    }
}
