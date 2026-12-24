using System.Runtime.Versioning;

namespace BBDownT.Tests;

public class LegacyLocalFileMigrationTests
{
    [Theory]
    [InlineData("BBDown.data", "BBDownT.data")]
    [InlineData("BBDownTV.data", "BBDownTTV.data")]
    [InlineData("BBDown.archives", "BBDownT.archives")]
    public void ExplicitMigration_CopiesAndBacksUpEachSupportedFile(string oldName, string newName)
    {
        var directory = CreateDirectory();
        var old = Path.Combine(directory, oldName);
        var current = Path.Combine(directory, newName);
        var backup = old + ".migrated-fixture";
        try
        {
            File.WriteAllText(old, "synthetic legacy contents\n");

            Assert.Equal(0, LegacyLocalFileMigration.Run(directory, "fixture"));

            Assert.False(File.Exists(old));
            Assert.Equal("synthetic legacy contents\n", File.ReadAllText(current));
            Assert.Equal(File.ReadAllText(current), File.ReadAllText(backup));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(current));
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(backup));
            }
            Assert.Equal(0, LegacyLocalFileMigration.Run(directory, "fixture"));
        }
        finally
        {
            File.Delete(old);
            File.Delete(current);
            File.Delete(backup);
            Directory.Delete(directory);
        }
    }

    [Fact]
    public void ExistingCurrentFile_IsNotOverwrittenAndLegacyFileIsKept()
    {
        var directory = CreateDirectory();
        var old = Path.Combine(directory, "BBDown.config");
        var current = Path.Combine(directory, "BBDownT.config");
        try
        {
            File.WriteAllText(old, "legacy");
            File.WriteAllText(current, "current");

            Assert.Equal(0, LegacyLocalFileMigration.Run(directory, "fixture"));

            Assert.Equal("legacy", File.ReadAllText(old));
            Assert.Equal("current", File.ReadAllText(current));
            Assert.Equal(2, Directory.GetFiles(directory).Length);
        }
        finally
        {
            File.Delete(old);
            File.Delete(current);
            Directory.Delete(directory);
        }
    }

    [Fact]
    public void ExistingBackup_IsPreservedWithANumberedBackup()
    {
        var directory = CreateDirectory();
        var old = Path.Combine(directory, "BBDown.data");
        var current = Path.Combine(directory, "BBDownT.data");
        var backup = old + ".migrated-fixture";
        var numbered = backup + "-1";
        try
        {
            File.WriteAllText(old, "legacy");
            File.WriteAllText(backup, "keep backup");

            Assert.Equal(0, LegacyLocalFileMigration.Run(directory, "fixture"));

            Assert.Equal("keep backup", File.ReadAllText(backup));
            Assert.Equal("legacy", File.ReadAllText(numbered));
        }
        finally
        {
            File.Delete(old);
            File.Delete(current);
            File.Delete(backup);
            File.Delete(numbered);
            Directory.Delete(directory);
        }
    }

    [Fact]
    public void FailedTargetCommit_KeepsTheSourceWithoutACopyAndAllowsRetry()
    {
        var directory = CreateDirectory();
        var old = Path.Combine(directory, "BBDown.config");
        var current = Path.Combine(directory, "BBDownT.config");
        var backup = old + ".migrated-fixture";
        try
        {
            File.WriteAllText(old, "legacy");
            Directory.CreateDirectory(current);

            Assert.Equal(1, LegacyLocalFileMigration.Run(directory, "fixture"));
            Assert.Equal("legacy", File.ReadAllText(old));
            Assert.True(Directory.Exists(current));
            Assert.Equal(new[] { old }, Directory.GetFiles(directory));

            Directory.Delete(current);
            Assert.Equal(0, LegacyLocalFileMigration.Run(directory, "fixture"));
            Assert.False(File.Exists(old));
            Assert.Equal("legacy", File.ReadAllText(current));
            Assert.Equal("legacy", File.ReadAllText(backup));
        }
        finally
        {
            if (Directory.Exists(current)) Directory.Delete(current);
            File.Delete(old);
            File.Delete(current);
            File.Delete(backup);
            Directory.Delete(directory);
        }
    }

    [UnixNonRootFact]
    [UnsupportedOSPlatform("windows")]
    public void FailedBackup_KeepsTheSourceAndCreatesNoTarget()
    {
        var directory = CreateDirectory();
        var old = Path.Combine(directory, "BBDown.data");
        try
        {
            File.WriteAllText(old, "legacy");
            File.SetUnixFileMode(old, UnixFileMode.None);

            Assert.Equal(1, LegacyLocalFileMigration.Run(directory, "fixture"));

            Assert.Equal(new[] { old }, Directory.GetFiles(directory));
            File.SetUnixFileMode(old, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Assert.Equal("legacy", File.ReadAllText(old));
        }
        finally
        {
            File.Delete(old);
            Directory.Delete(directory);
        }
    }

    private static string CreateDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bbd-migration-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
