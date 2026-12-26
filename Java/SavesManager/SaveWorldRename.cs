using System;
using System.IO;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 存档改名：同时同步文件夹名、level.dat 的 LevelName，以及 level.dat_old / level.dat.old 备份。
    /// </summary>
    public static class SaveWorldRename
    {
        public static string SanitizeFolderName(string displayName)
        {
            string name = (displayName ?? "").Trim();
            if (name.Length == 0) name = "存档";
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            name = name.TrimEnd('.', ' ');
            if (name.Length == 0) name = "存档";
            if (name.Length > 120) name = name.Substring(0, 120).TrimEnd('.', ' ');
            return name;
        }

        private static string NormalizeDir(string path)
        {
            return Path.GetFullPath((path ?? "").TrimEnd('\\', '/'));
        }

        public static string PlanFolderRename(string worldFolder, string newDisplayName)
        {
            string source = NormalizeDir(worldFolder);
            if (!Directory.Exists(source))
                throw new DirectoryNotFoundException("存档文件夹不存在：" + source);
            string parent = Path.GetDirectoryName(source);
            if (string.IsNullOrEmpty(parent))
                throw new IOException("无法确定存档的上一级目录：" + source);
            string destination = Path.Combine(parent, SanitizeFolderName(newDisplayName));
            if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
                return destination;
            if (Directory.Exists(destination) || File.Exists(destination))
                throw new IOException("已存在同名存档文件夹：" + destination);
            return destination;
        }

        public static string MoveSaveFolder(string worldFolder, string newDisplayName)
        {
            string source = NormalizeDir(worldFolder);
            string destination = PlanFolderRename(source, newDisplayName);
            if (string.Equals(source, destination, StringComparison.Ordinal))
                return source;
            if (!string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(source, destination);
                return destination;
            }

            // Windows 上仅大小写变化：需要经过临时目录，否则 Directory.Move 可能直接返回或报错。
            string temp = source + ".__jcl_case_" + Guid.NewGuid().ToString("N");
            Directory.Move(source, temp);
            try
            {
                Directory.Move(temp, destination);
                return destination;
            }
            catch
            {
                try { Directory.Move(temp, source); } catch { }
                throw;
            }
        }

        /// <summary>右键菜单「重命名」：文件夹、level.dat、level.dat_old 全部同步更新。</summary>
        public static string RenameSave(string worldFolder, string newDisplayName)
        {
            string folderName = SanitizeFolderName(newDisplayName);
            string original = NormalizeDir(worldFolder);
            string newPath = MoveSaveFolder(original, folderName);
            try
            {
                LevelDatManager.ApplyModification(newPath, "LevelName", folderName);
                LevelDatManager.UpdateLevelNameInBackupFiles(newPath, folderName);
                return newPath;
            }
            catch
            {
                try
                {
                    if (!string.Equals(newPath, original, StringComparison.OrdinalIgnoreCase))
                        MoveSaveFolder(newPath, Path.GetFileName(original));
                }
                catch (Exception rollbackEx)
                {
                    App.AppLog.RecordCaught(rollbackEx, "SaveWorldRename.RenameSave 回滚文件夹失败");
                }
                throw;
            }
        }
    }
}
