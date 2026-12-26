using fNbt;
using System;
using System.Collections.Generic;
using System.IO;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>servers.dat（多人游戏服务器列表）里的一条记录。</summary>
    public class MultiplayerServer
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string Ip { get; set; }
    }

    /// <summary>
    /// 读写 Minecraft 的 servers.dat（NBT 格式）。
    /// 结构：根 compound 里一个名为 servers 的 list，每项是 { name: 名称, ip: 地址 }。
    /// 原版写入的是未压缩 NBT；这里按文件头自动识别 gzip。
    /// </summary>
    public static class ServerListStore
    {
        public static string GetPath(string gameDir)
        {
            return Path.Combine(gameDir ?? "", "servers.dat");
        }

        /// <summary>读取全部服务器条目；文件不存在时返回空列表。</summary>
        public static List<MultiplayerServer> Load(string gameDir, out string error)
        {
            var result = new List<MultiplayerServer>();
            error = null;

            try
            {
                string path = GetPath(gameDir);
                if (!File.Exists(path)) return result;

                NbtCompression compression;
                NbtFile file = LoadFile(path, out compression);

                var list = GetServerList(file);
                if (list == null) return result;

                for (int i = 0; i < list.Count; i++)
                {
                    var compound = list[i] as NbtCompound;
                    if (compound == null) continue;

                    result.Add(new MultiplayerServer
                    {
                        Index = i,
                        Name = GetString(compound, "name"),
                        Ip = GetString(compound, "ip"),
                    });
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[Servers] 读取 servers.dat 失败: " + ex.Message);
            }

            return result;
        }

        /// <summary>新增一条；servers.dat 不存在时自动创建。</summary>
        public static bool Add(string gameDir, string name, string ip, out string error)
        {
            error = null;

            try
            {
                string path = GetPath(gameDir);
                NbtCompression compression = NbtCompression.None;
                NbtFile file;

                if (File.Exists(path))
                {
                    file = LoadFile(path, out compression);
                }
                else
                {
                    // NbtFile 默认就带一个空名字的根 compound，不需要自己造
                    file = new NbtFile();
                    file.RootTag.Add(new NbtList("servers", NbtTagType.Compound));
                }

                var list = GetServerList(file);
                if (list == null)
                {
                    list = new NbtList("servers", NbtTagType.Compound);
                    file.RootTag.Add(list);
                }

                // ★ 关键：NbtList 里的元素必须是无名标签。
                //   new NbtCompound("") 的名字是空字符串（不为 null），
                //   fNbt 会当成"named tag"直接抛：
                //   "Named tag given. A list may only contain unnamed tags."
                var entry = new NbtCompound();
                entry.Add(new NbtString("name", name ?? ""));
                entry.Add(new NbtString("ip", ip ?? ""));
                list.Add(entry);

                try { File.Copy(path, path + ".bak", true); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Server/ServerListStore.cs:106");
 }

                file.SaveToFile(path, compression);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[Servers] 新增 servers.dat 条目失败: " + ex.Message);
                return false;
            }
        }

        /// <summary>修改某一条的名称和地址。</summary>
        public static bool Update(string gameDir, int index, string name, string ip, out string error)
        {
            return Modify(gameDir, out error, list =>
            {
                if (index < 0 || index >= list.Count)
                    throw new ArgumentOutOfRangeException("index");

                var compound = list[index] as NbtCompound;
                if (compound == null) throw new Exception("该条目的 NBT 结构不是 compound");

                compound["name"] = new NbtString("name", name ?? "");
                compound["ip"] = new NbtString("ip", ip ?? "");
            });
        }

        /// <summary>删除某一条。</summary>
        public static bool Delete(string gameDir, int index, out string error)
        {
            return Modify(gameDir, out error, list =>
            {
                if (index < 0 || index >= list.Count)
                    throw new ArgumentOutOfRangeException("index");

                list.Remove(list[index]);
            });
        }

        private static bool Modify(string gameDir, out string error, Action<NbtList> action)
        {
            error = null;

            try
            {
                string path = GetPath(gameDir);
                if (!File.Exists(path))
                    throw new FileNotFoundException(
                        "servers.dat 不存在，请先在游戏里添加一个服务器。", path);

                NbtCompression compression;
                NbtFile file = LoadFile(path, out compression);

                var list = GetServerList(file);
                if (list == null)
                    throw new Exception("servers.dat 中没有 servers 列表");

                action(list);

                // 先备份，写失败还能还原
                try { File.Copy(path, path + ".bak", true); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Server/ServerListStore.cs:169");
 }

                file.SaveToFile(path, compression);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                App.AppLog.recordLog(App.AppLog.LogLevel.Warn,
                    "[Servers] 修改 servers.dat 失败: " + ex.Message);
                return false;
            }
        }

        private static NbtList GetServerList(NbtFile file)
        {
            if (file == null || file.RootTag == null) return null;
            return file.RootTag.Get<NbtList>("servers");
        }

        private static string GetString(NbtCompound compound, string key)
        {
            var tag = compound.Get<NbtString>(key);
            return tag != null ? tag.Value : "";
        }

        private static NbtFile LoadFile(string path, out NbtCompression compression)
        {
            compression = DetectCompression(path);

            var file = new NbtFile();
            file.LoadFromFile(path, compression, null);
            return file;
        }

        /// <summary>按文件头判断压缩方式：原版 servers.dat 通常未压缩，gzip 头为 1F 8B。</summary>
        private static NbtCompression DetectCompression(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    int b0 = fs.ReadByte();
                    int b1 = fs.ReadByte();

                    if (b0 == 0x1F && b1 == 0x8B)
                        return NbtCompression.GZip;
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Server/ServerListStore.cs:218");
 }

            return NbtCompression.None;
        }
    }
}
