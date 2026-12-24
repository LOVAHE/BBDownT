using System;
using System.IO;
using System.Text;
using static BBDownT.Core.Logger;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal sealed class LoginFiles(string programDirectory, string userDirectory)
{
    internal static LoginFiles Default { get; } = new(Program.APP_DIR, DefaultUserDirectory());

    internal string? Find(string fileName)
    {
        var path = Path.Combine(programDirectory, fileName);
        var userPath = Path.Combine(userDirectory, fileName);
        if (userDirectory.Length == 0 || !File.Exists(userPath)) return File.Exists(path) ? path : null;
        return File.Exists(path) && File.GetLastWriteTimeUtc(path) >= File.GetLastWriteTimeUtc(userPath) ? path : userPath;
    }

    internal void Save(string fileName, string content, bool notify = true)
        => Replace(Path.Combine(programDirectory, fileName), content, notify);

    internal void Replace(string path, string content, bool notify = true)
    {
        try
        {
            WritePrivateFile(path, content);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            && !CanCreateFiles(Path.GetDirectoryName(path)!))
        {
            var userPath = Path.Combine(userDirectory, Path.GetFileName(path));
            if (!TrySaveForUser(userPath, content)) throw;
            if (notify) Log(string.Format(T("文件路径：{0}", "File path: {0}"), userPath));
        }
    }

    private bool TrySaveForUser(string path, string content)
    {
        if (userDirectory.Length == 0) return false;
        try
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(userDirectory);
            else Directory.CreateDirectory(userDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            WritePrivateFile(path, content);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool CanCreateFiles(string directory)
    {
        try
        {
            using var probe = new FileStream(Path.Combine(directory, $".writing-{Guid.NewGuid():N}"),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string DefaultUserDirectory()
    {
        var data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        return data.Length == 0 ? "" : Path.Combine(data, "BBDownT");
    }

    internal static void WritePrivateFile(string path, string content)
    {
        var temporary = path + $".writing-{Guid.NewGuid():N}";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var created = false;
        try
        {
            using (var stream = new FileStream(temporary, options))
            {
                created = true;
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (created && File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
