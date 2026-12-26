using System;
using System.Collections.Generic;
using System.IO;
using fNbt;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public static class LevelDatManager
    {
        public const int MIN_DATA_VERSION_26_1 = 4189; // 26.1 快照6

        public static List<ModificationItem> GetModifications(string worldPath)
        {
            var editor = GetEditor(worldPath);
            return editor.GetModifications();
        }

        public static void ApplyModification(string worldPath, string name, object value)
        {
            var editor = GetEditor(worldPath);
            editor.ApplyModification(name, value);
        }

        public static int GetDataVersion(string worldPath)
        {
            return GetEditor(worldPath).DataVersion;
        }

        /// <summary>
        /// 同步修改存档目录中的 level.dat_old / level.dat.old 备份文件里的世界显示名称。
        /// 兼容两种常见命名；如果备份文件损坏，不会影响已经成功写入的 level.dat。
        /// </summary>
        public static void UpdateLevelNameInBackupFiles(string worldPath, string levelName)
        {
            if (string.IsNullOrEmpty(worldPath) || string.IsNullOrEmpty(levelName)) return;
            foreach (var fileName in new[] { "level.dat_old", "level.dat.old" })
            {
                string backupPath = Path.Combine(worldPath, fileName);
                if (!File.Exists(backupPath)) continue;
                try
                {
                    var file = new NbtFile();
                    file.LoadFromFile(backupPath, NbtCompression.GZip, null);
                    var data = file.RootTag != null ? file.RootTag.Get<NbtCompound>("Data") : null;
                    if (data == null)
                    {
                        App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                            "[存档 NBT] 备份文件缺少 Data 标签，跳过 " + backupPath);
                        continue;
                    }
                    data["LevelName"] = new NbtString("LevelName", levelName);
                    file.SaveToFile(backupPath, NbtCompression.GZip);
                    App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                        "[存档 NBT] 已同步备份文件名: " + backupPath + " -> " + levelName);
                }
                catch (Exception ex)
                {
                    App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                        "[存档 NBT] 更新备份文件失败，已保留 level.dat 修改: " + backupPath + " | " + ex.Message);
                    App.AppLog.RecordCaught(ex, "LevelDatManager.UpdateLevelNameInBackupFiles: " + backupPath);
                }
            }
        }

        private static ILevelDatEditor GetEditor(string worldPath)
        {
            if (string.IsNullOrEmpty(worldPath))
                throw new ArgumentException("存档路径不能为空", nameof(worldPath));

            string levelDatPath = Path.Combine(worldPath, "level.dat");
            if (!File.Exists(levelDatPath))
                throw new FileNotFoundException($"找不到 level.dat: {levelDatPath}");

            int dataVersion = -1;
            try
            {
                var tempFile = new NbtFile();
                // 修复：显式传入 null 作为 selector
                tempFile.LoadFromFile(levelDatPath, NbtCompression.GZip, null);
                var dataTag = tempFile.RootTag?.Get<NbtCompound>("Data");
                var verTag = dataTag?.Get<NbtInt>("DataVersion");
                if (verTag != null) dataVersion = verTag.Value;
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("无法读取 level.dat 的 DataVersion", ex);
            }

            if (dataVersion >= MIN_DATA_VERSION_26_1)
                return new LevelDatEditor26(worldPath);
            else
                return new LevelDatEditorLegacy(levelDatPath);
        }

        /// <summary>
        /// 急救极限模式：不关闭极限模式，仅重置玩家为生存并清除死亡标记
        /// </summary>
        /// <param name="worldPath">存档文件夹路径</param>
        public static void ResurrectHardcorePlayer(string worldPath)
        {
            var editor = GetEditor(worldPath);
            if (editor is LevelDatEditorLegacy legacy)
            {
                legacy.ResurrectPlayerOnly();
                legacy.Save();
            }
            else if (editor is LevelDatEditor26 modern)
            {
                modern.ResurrectPlayerOnly();
                modern.Save();
            }
            else
            {
                throw new NotSupportedException("不支持的存档格式");
            }
        }
    }
}
