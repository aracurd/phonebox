using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class LinuxRaplStatusTests
{
    [Fact]
    public void CheckStatus_returns_unavailable_when_zone_does_not_exist()
    {
        var missing = Path.Combine(Path.GetTempPath(), "pb-rapl-missing-" + Guid.NewGuid().ToString("N"));
        Assert.Equal("unavailable", RaplPower.CheckStatus(missing));
    }

    [Fact]
    public void CheckStatus_returns_available_when_energy_uj_is_readable()
    {
        var zone = Path.Combine(Path.GetTempPath(), "pb-rapl-ok-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(zone);
            File.WriteAllText(Path.Combine(zone, "energy_uj"), "123456\n");
            Assert.Equal("available", RaplPower.CheckStatus(zone));
        }
        finally
        {
            if (Directory.Exists(zone)) Directory.Delete(zone, recursive: true);
        }
    }

    [Fact]
    public void CheckStatus_returns_permission_when_energy_uj_is_unreadable_on_linux()
    {
        if (!OperatingSystem.IsLinux() || Environment.UserName == "root") return;
        var zone = Path.Combine(Path.GetTempPath(), "pb-rapl-perm-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(zone, "energy_uj");
        try
        {
            Directory.CreateDirectory(zone);
            File.WriteAllText(file, "123456\n");
            File.SetUnixFileMode(file, UnixFileMode.None);
            Assert.Equal("permission", RaplPower.CheckStatus(zone));
        }
        finally
        {
            if (File.Exists(file)) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            if (Directory.Exists(zone)) Directory.Delete(zone, recursive: true);
        }
    }

    [Fact]
    public void HasTmpfilesRule_reflects_file_presence_on_linux()
    {
        if (!OperatingSystem.IsLinux()) return;
        var path = Path.Combine(Path.GetTempPath(), "pb-rapl-rule-" + Guid.NewGuid().ToString("N") + ".conf");
        try
        {
            Assert.False(RaplPower.HasTmpfilesRule(path));
            File.WriteAllText(path, "z /sys/class/powercap/intel-rapl:0/energy_uj 0444 root root -\n");
            Assert.True(RaplPower.HasTmpfilesRule(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
