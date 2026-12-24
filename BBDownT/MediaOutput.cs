using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static class MediaOutput
{
    internal static bool Write(string destination, Func<string, int> write)
    {
        destination = Path.GetFullPath(destination);
        var directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        var staged = StagedPath(destination);
        using var writeLock = AcquireWriteLock(staged, destination);
        try
        {
            File.Delete(staged);
            if (write(staged) != 0 || !File.Exists(staged) || new FileInfo(staged).Length == 0)
                return false;
            File.Move(staged, destination, overwrite: true);
            return true;
        }
        finally
        {
            if (File.Exists(staged)) File.Delete(staged);
        }
    }

    internal static string StagedPath(string destination)
    {
        destination = Path.GetFullPath(destination);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(destination)))[..32].ToLowerInvariant();
        return Path.Combine(Path.GetDirectoryName(destination)!, $".bbdownt-{key}.partial{Path.GetExtension(destination)}");
    }

    private static FileStream AcquireWriteLock(string staged, string destination)
    {
        try
        {
            return new FileStream(staged + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1,
                FileOptions.DeleteOnClose);
        }
        catch (IOException ex) when (IsLockConflict(ex))
        {
            throw new IOException(T($"另一个BBDownT进程正在写入{destination}", $"Another BBDownT process is writing to {destination}"), ex);
        }
    }

    internal static bool IsLockConflict(Exception error)
        => ErrorText.Causes(error).Any(cause => cause.GetType() == typeof(IOException)
            && (OperatingSystem.IsWindows() ? cause.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)
                : cause.HResult == (OperatingSystem.IsLinux() ? 11 : 35)));

    internal static void SetTime(string path, DateTime time)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.SetLastWriteTimeUtc(path, time);
                if ((File.GetLastWriteTimeUtc(path) - time).Duration() <= TimeSpan.FromSeconds(2)) return;
                throw new IOException(T($"磁盘不支持修改文件时间：{path}", $"The disk doesn't support changing file times: {path}"));
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }

    internal static void DeleteInput(string input, string destination)
    {
        if (string.IsNullOrEmpty(input)) return;
        if (!string.Equals(Path.GetFullPath(input), Path.GetFullPath(destination), OutputPathPolicy.PathComparison))
        {
            File.Delete(input);
            File.Delete(input + ".resume");
        }
    }
}
