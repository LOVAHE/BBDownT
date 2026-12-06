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

    internal interface IFileOperations
    {
        bool FileExists(string path);
        bool DirectoryExists(string path);
        void Copy(string sourceFileName, string destFileName);
        void Move(string sourceFileName, string destFileName);
        void Delete(string path);
        void RestrictToOwner(string path) { }
    }

    private sealed class RealFileOperations : IFileOperations
    {
        public bool FileExists(string path) => File.Exists(path);
        public bool DirectoryExists(string path) => Directory.Exists(path);
        public void Copy(string sourceFileName, string destFileName) => File.Copy(sourceFileName, destFileName);
        public void Move(string sourceFileName, string destFileName) => File.Move(sourceFileName, destFileName);
        public void Delete(string path) => File.Delete(path);

        public void RestrictToOwner(string path)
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
    }

    // Called only by the explicit migrate command, never during normal startup.
    internal static int Run(string directory, string? timestamp = null, IFileOperations? operations = null)
    {
        operations ??= new RealFileOperations();
        var migrated = 0;
        var failed = 0;
        foreach (var (oldName, newName) in Files)
        {
            try
            {
                var oldPath = Path.Combine(directory, oldName);
                if (!operations.FileExists(oldPath)) continue;
                var newPath = Path.Combine(directory, newName);
                if (operations.FileExists(newPath))
                {
                    Log(T($"{newName}已存在，跳过{oldName}", $"{newName} already exists; skipped {oldName}"));
                    continue;
                }

                var tempPath = $"{newPath}.migrating-{Guid.NewGuid():N}";
                var stamp = timestamp ?? DateTime.Now.ToString("yyyyMMddHHmmss");
                var backupPath = $"{oldPath}.migrated-{stamp}";
                var index = 1;
                while (operations.FileExists(backupPath) || operations.DirectoryExists(backupPath))
                    backupPath = $"{oldPath}.migrated-{stamp}-{index++}";

                var backupCreated = false;
                try
                {
                    operations.Copy(oldPath, tempPath);
                    operations.RestrictToOwner(tempPath);
                    operations.Move(oldPath, backupPath);
                    backupCreated = true;
                    operations.RestrictToOwner(backupPath);
                    operations.Move(tempPath, newPath);
                }
                catch
                {
                    TryDelete(operations, tempPath);
                    if (backupCreated)
                    {
                        if (!operations.FileExists(oldPath) && operations.FileExists(backupPath))
                            TryMove(operations, backupPath, oldPath);
                    }
                    throw;
                }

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

    private static void TryDelete(IFileOperations operations, string path)
    {
        try
        {
            if (!operations.FileExists(path)) return;
            operations.Delete(path);
            if (operations.FileExists(path))
                LogWarn(T($"迁移临时文件仍然存在 {path}，请手动检查并删除", $"Migration temp file still exists: {path}. Check and delete it manually"));
        }
        catch (Exception error)
        {
            LogWarn(T($"无法清理迁移临时文件 {path}: {ErrorText.Describe(error)}，请手动检查并删除",
                $"Couldn't clean up migration temp file {path}: {ErrorText.Describe(error)}. Check and delete it manually"));
        }
    }

    private static void TryMove(IFileOperations operations, string sourcePath, string destinationPath)
    {
        try
        {
            operations.Move(sourcePath, destinationPath);
            if (operations.FileExists(sourcePath))
                LogWarn(T($"迁移备份仍未恢复 {sourcePath} -> {destinationPath}，请手动检查备份文件",
                    $"Migration backup not restored: {sourcePath} -> {destinationPath}. Check the backup file manually"));
        }
        catch (Exception error)
        {
            LogWarn(T($"无法恢复迁移备份 {sourcePath} -> {destinationPath}: {ErrorText.Describe(error)}，请手动检查备份文件",
                $"Couldn't restore migration backup {sourcePath} -> {destinationPath}: {ErrorText.Describe(error)}. Check the backup file manually"));
        }
    }
}
