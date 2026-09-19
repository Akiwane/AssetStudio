using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;

namespace AssetStudioAvalonia
{
    public sealed class SessionBackupEntry
    {
        public string OriginalPath { get; set; }
        public string BackupPath { get; set; }
        public DateTime CreatedAt { get; set; }

        public string DisplayText => $"{CreatedAt:yyyy-MM-dd HH:mm:ss}  {Path.GetFileName(OriginalPath)}";
    }

    /// <summary>
    /// 本次进程内的隐藏备份与自动解压临时目录；关闭应用时删除。
    /// </summary>
    internal static class SessionFileBackup
    {
        private const string TempFolderName = "AssetStudioMod";
        private const string UnpackPrefix = "unpack-";
        private const string BackupFolderName = "asbak";

        private static readonly List<string> TempDirectories = new List<string>();
        private static readonly Dictionary<string, string> UnpackByBundle =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static ObservableCollection<SessionBackupEntry> Entries { get; } = new ObservableCollection<SessionBackupEntry>();

        public static IReadOnlyDictionary<string, string> UnpackDirectories => UnpackByBundle;

        private static string SessionRoot => Path.Combine(Path.GetTempPath(), TempFolderName);

        private static string BackupRoot => Path.Combine(SessionRoot, BackupFolderName);

        public static string Backup(string originalPath)
        {
            if (string.IsNullOrEmpty(originalPath) || !File.Exists(originalPath))
                throw new FileNotFoundException("找不到要备份的文件", originalPath);

            // 备份只活在本次进程里，写到系统临时目录，避免污染资源所在工作区。
            Directory.CreateDirectory(BackupRoot);
            var name = Path.GetFileName(originalPath);
            var stamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            // 时间戳 + guid：不同目录下的同名文件不会互相覆盖。
            var backupPath = Path.Combine(BackupRoot, $"{stamp}-{Guid.NewGuid():N}-{name}.asbak");
            File.Copy(originalPath, backupPath, overwrite: false);
            // 清掉旧版本写在资源同目录的 .*.asbak-*，避免继续污染工作区。
            TryDeleteLegacySiblingBackups(originalPath, name);
            Entries.Add(new SessionBackupEntry
            {
                OriginalPath = originalPath,
                BackupPath = backupPath,
                CreatedAt = DateTime.Now
            });
            return backupPath;
        }

        public static void Restore(SessionBackupEntry entry)
        {
            if (entry == null || !File.Exists(entry.BackupPath))
                throw new FileNotFoundException("备份文件不存在");
            File.Copy(entry.BackupPath, entry.OriginalPath, overwrite: true);
        }

        /// <summary>
        /// 在系统临时目录下建本次自动解压根目录，关闭或回打完成后删除。
        /// </summary>
        public static string CreateTempUnpackRoot()
        {
            var root = SessionRoot;
            Directory.CreateDirectory(root);
            var dir = Path.Combine(root, UnpackPrefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            TempDirectories.Add(dir);
            return dir;
        }

        public static void RegisterUnpack(string bundlePath, string unpackedDir)
        {
            if (string.IsNullOrEmpty(bundlePath) || string.IsNullOrEmpty(unpackedDir))
                return;
            UnpackByBundle[bundlePath] = unpackedDir;
        }

        /// <summary>
        /// 关掉文件句柄后删除本次自动解压目录。
        /// </summary>
        public static void DeleteTempDirectories()
        {
            foreach (var dir in TempDirectories)
                TryDeleteDirectory(dir);
            TempDirectories.Clear();
            UnpackByBundle.Clear();
        }

        /// <summary>
        /// 清掉上次崩溃残留的 unpack-* 目录和 asbak 备份。
        /// </summary>
        public static void DeleteOrphanTempUnpackDirs()
        {
            var root = SessionRoot;
            if (!Directory.Exists(root))
                return;
            // 自动解压残留
            foreach (var dir in Directory.GetDirectories(root, UnpackPrefix + "*"))
                TryDeleteDirectory(dir);
            // 会话备份残留
            TryDeleteDirectory(BackupRoot);
        }

        public static void DeleteSessionFiles()
        {
            foreach (var entry in Entries)
            {
                try
                {
                    if (File.Exists(entry.BackupPath))
                        File.Delete(entry.BackupPath);
                }
                catch (Exception ex)
                {
                    AssetStudio.Logger.Warning($"删除备份失败: {entry.BackupPath} ({ex.Message})");
                }
            }
            Entries.Clear();
            DeleteTempDirectories();
            DeleteOrphanTempUnpackDirs();
        }

        /// <summary>
        /// 删除 original 同目录下旧命名的会话备份（`.文件名.asbak-时间戳`）。
        /// </summary>
        private static void TryDeleteLegacySiblingBackups(string originalPath, string name)
        {
            var dir = Path.GetDirectoryName(originalPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return;
            string[] leftovers;
            try
            {
                leftovers = Directory.GetFiles(dir, "." + name + ".asbak-*");
            }
            catch
            {
                return;
            }
            foreach (var leftover in leftovers)
            {
                try
                {
                    File.Delete(leftover);
                }
                catch (Exception ex)
                {
                    AssetStudio.Logger.Warning($"删除旧备份失败: {leftover} ({ex.Message})");
                }
            }
        }

        private static void TryDeleteDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return;
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex)
            {
                AssetStudio.Logger.Warning($"删除临时目录失败: {dir} ({ex.Message})");
            }
        }
    }
}
