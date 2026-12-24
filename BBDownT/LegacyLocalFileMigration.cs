using System;
using System.IO;
using BBDownT.Core.Util;
using static BBDownT.Core.Logger;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal static class LegacyLocalFileMigration
{
    private static readonly (string OldName, string NewName)[] Files =
    [
        ("BBDown.config", "BBDownT.config"),
        ("BBDown.data", "BBDownT.data"),
        ("BBDownTV.data", "BBDownTTV.data"),
        ("BBDownApp.data", "BBDownTApp.data"),
        ("BBDown.archives", "BBDownT.archives")
    ];

    // Called only by the explicit migrate command, never during normal startup.
    internal static int Run(string directory, string? timestamp = null)
    {
        var migrated = 0;
        var failed = 0;
        foreach (var (oldName, newName) in Files)
        {
            try
            {
                var oldPath = Path.Combine(directory, oldName);
                if (!File.Exists(oldPath)) continue;
                var newPath = Path.Combine(directory, newName);
                if (File.Exists(newPath))
                {
                    Log(T($"{newName}已存在，跳过{oldName}", $"{newName} already exists; skipped {oldName}"));
                    continue;
                }

                var stamp = timestamp ?? DateTime.Now.ToString("yyyyMMddHHmmss");
                var backupPath = $"{oldPath}.migrated-{stamp}";
                var index = 1;
                while (Path.Exists(backupPath))
                    backupPath = $"{oldPath}.migrated-{stamp}-{index++}";

                try
                {
                    File.Copy(oldPath, backupPath);
                    RestrictToOwner(backupPath);
                    File.Move(oldPath, newPath);
                }
                catch
                {
                    TryDelete(backupPath);
                    throw;
                }
                RestrictToOwner(newPath);

                migrated++;
                Log(T($"已迁移{oldName} -> {newName}，旧文件备份为{Path.GetFileName(backupPath)}",
                    $"Migrated {oldName} -> {newName}; old file backed up as {Path.GetFileName(backupPath)}"));
            }
            catch (Exception error)
            {
                failed++;
                LogWarn(T($"迁移{oldName}失败: {ErrorText.Describe(error)}", $"Couldn't migrate {oldName}: {ErrorText.Describe(error)}"));
            }
        }
        Log(T($"迁移完成：成功{migrated}个，失败{failed}个", $"Migration finished: {migrated} succeeded, {failed} failed"));
        return failed == 0 ? 0 : 1;
    }

    private static void RestrictToOwner(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogWarn(T($"无法将{Path.GetFileName(path)}设为仅本人可读写：{ErrorText.Describe(error)}",
                $"Couldn't restrict {Path.GetFileName(path)} to owner-only access: {ErrorText.Describe(error)}"));
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error)
        {
            LogWarn(T($"无法清理迁移临时文件 {path}: {ErrorText.Describe(error)}，请手动检查并删除",
                $"Couldn't clean up migration temp file {path}: {ErrorText.Describe(error)}. Check and delete it manually"));
        }
    }
}
