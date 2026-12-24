using System.Runtime.Versioning;

namespace BBDownT.Tests;

public sealed class LoginFilesTests : IDisposable
{
    private const string Name = "BBDownT.data";
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly string root = Directory.CreateTempSubdirectory("bbdownt-login-").FullName;
    private readonly string program;
    private readonly string user;

    public LoginFilesTests()
    {
        program = Directory.CreateDirectory(Path.Combine(root, "program")).FullName;
        user = Path.Combine(root, "data", "BBDownT");
    }

    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void WritableProgramDirectory_IsReplacedInPlaceWithOwnerOnlyPermissions()
    {
        var path = Path.Combine(program, Name);
        File.WriteAllText(path, "old-credential");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        var files = new LoginFiles(program, user);

        var output = Capture(() => files.Save(Name, "synthetic-credential"));

        Assert.Equal("", output);
        Assert.Equal(path, files.Find(Name));
        Assert.Equal("synthetic-credential", File.ReadAllText(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(program));
        Assert.False(Directory.Exists(user));
        if (!OperatingSystem.IsWindows()) Assert.Equal(OwnerOnly, File.GetUnixFileMode(path));
    }

    [Fact]
    public void UnusableProgramDirectory_SavesPrivatelyInTheUserDirectoryAndSaysWhere()
    {
        var files = new LoginFiles(Blocked(), user);
        var path = Path.Combine(user, Name);
        Assert.Null(files.Find(Name));

        var output = Capture(() => files.Save(Name, "synthetic-credential"));

        Assert.Contains(path, output);
        Assert.DoesNotContain("synthetic-credential", output);
        Assert.Equal(path, files.Find(Name));
        Assert.Equal("synthetic-credential", File.ReadAllText(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(user));
        if (OperatingSystem.IsWindows()) return;
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(path));
        Assert.Equal(OwnerOnly | UnixFileMode.UserExecute, File.GetUnixFileMode(user));
    }

    [Fact]
    public void UnreplaceableFileInAWritableDirectory_ReportsTheErrorInsteadOfSavingElsewhere()
    {
        Directory.CreateDirectory(Path.Combine(program, Name));
        var files = new LoginFiles(program, user);

        var error = Record.Exception(() => files.Save(Name, "synthetic-credential"));

        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.False(Directory.Exists(user));
        Assert.Empty(Directory.GetFiles(program));
    }

    [Fact]
    public void LoginInTheUserDirectory_IsRefreshedWhereItIs()
    {
        var path = Path.Combine(Directory.CreateDirectory(user).FullName, Name);
        File.WriteAllText(path, "old-credential");

        new LoginFiles(program, user).Replace(path, "synthetic-credential");

        Assert.Equal("synthetic-credential", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(program));
    }

    [UnixNonRootFact]
    [UnsupportedOSPlatform("windows")]
    public void ReadOnlyProgramDirectory_KeepsItsFileAndUsesTheNewerLogin()
    {
        var old = Path.Combine(program, Name);
        File.WriteAllText(old, "old-credential");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
        var mode = File.GetUnixFileMode(program);
        var files = new LoginFiles(program, user);
        try
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Capture(() => files.Save(Name, "synthetic-credential"));
        }
        finally
        {
            File.SetUnixFileMode(program, mode);
        }

        Assert.Equal("old-credential", File.ReadAllText(old));
        Assert.Equal(Path.Combine(user, Name), files.Find(Name));

        files.Save(Name, "written-after-the-directory-became-writable");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(old, files.Find(Name));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void FilesInBothPlaces_UseTheNewerOneAndTheProgramDirectoryOnATie(int programAge, bool programWins)
    {
        Directory.CreateDirectory(user);
        var written = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var programPath = Path.Combine(program, Name);
        var userPath = Path.Combine(user, Name);
        File.WriteAllText(programPath, "");
        File.WriteAllText(userPath, "");
        File.SetLastWriteTimeUtc(programPath, written.AddHours(programAge));
        File.SetLastWriteTimeUtc(userPath, written);

        Assert.Equal(programWins ? programPath : userPath, new LoginFiles(program, user).Find(Name));
        Assert.Equal(programPath, new LoginFiles(program, "").Find(Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoUsableUserDirectory_KeepsTheProgramDirectoryError(bool configured)
    {
        var blocked = Blocked();
        var files = new LoginFiles(blocked, configured ? Path.Combine(root, "blocker", "user") : "");
        var expected = Record.Exception(() => File.WriteAllText(Path.Combine(blocked, Name), ""));

        var error = Record.Exception(() => files.Save(Name, "synthetic-credential"));

        Assert.IsType(expected!.GetType(), error);
        Assert.Contains(blocked, error!.Message);
    }

    [Fact]
    public void BrowserProfile_IsKeptInTheUserDirectoryWithoutANotice()
    {
        var files = new LoginFiles(Blocked(), user);
        BBDownT.Core.Util.BrowserRequestProfile? first = null;

        var output = Capture(() => first = AuthenticatedWebProfileStore.LoadOrCreate(files));

        Assert.Equal("", output);
        Assert.Equal(Path.Combine(user, AuthenticatedWebProfileStore.FileName), files.Find(AuthenticatedWebProfileStore.FileName));
        Assert.Equal(first, AuthenticatedWebProfileStore.LoadOrCreate(files));
    }

    private string Blocked()
    {
        var blocker = Path.Combine(root, "blocker");
        File.WriteAllText(blocker, "");
        return Path.Combine(blocker, "program");
    }

    private static string Capture(Action action)
    {
        var console = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            action();
        }
        finally
        {
            Console.SetOut(console);
        }
        return output.ToString();
    }
}
