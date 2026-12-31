using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class OfficialToolResult
    {
        public int FilesCopied;
        public long BytesCopied;
        public int VersionsChecked;
        public int ProfilesAdded;
        public int FilesSkipped;
        public string TargetPath;
        public List<string> Errors = new List<string>();
    }

    /// <summary>
    /// 官启（官方启动器）工具：数据迁移、导入当前 .minecraft、导出官启目录、修复版本显示。
    /// </summary>
    public static class OfficialLauncherTools
    {
        public static string GetOfficialDir()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
        }

        /// <summary>
        /// 官方启动器是否正在运行。
        /// 主要依据：官方启动器运行期间会一直占用官启 .minecraft 下的 launcher_log.txt /
        /// launcher_cef_log.txt（无法以独占方式打开）。这比按进程名猜测更可靠，也不依赖
        /// 官方启动器的安装位置。
        /// 进程名只作为启动早期日志尚未创建时的补充判断。
        /// </summary>
        public static bool IsOfficialLauncherRunning()
        {
            try
            {
                string officialDir = GetOfficialDir();
                if (IsFileLocked(Path.Combine(officialDir, "launcher_log.txt"))) return true;
                if (IsFileLocked(Path.Combine(officialDir, "launcher_cef_log.txt"))) return true;
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/OfficialLauncherTools.cs:49");
 }
            return IsOfficialLauncherProcessRunning();
        }

        /// <summary>
        /// 尝试以 FileShare.None 独占打开（只读访问）。文件被其它进程占用时会抛出
        /// IOException（共享冲突），说明官方启动器正持有该日志文件。
        /// </summary>
        private static bool IsFileLocked(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    return false;
                }
            }
            catch (IOException)
            {
                // 文件被占用（共享冲突）正是“官方启动器正在运行”的预期检测信号，不是错误，不能每秒写异常日志。
                return true;
            }
            catch (UnauthorizedAccessException ex)
            {
                RecordProbeErrorOnce(ex, "IsFileLocked 无权限访问官方启动器日志: " + path);
                return false;
            }
            catch (Exception ex)
            {
                RecordProbeErrorOnce(ex, "IsFileLocked 检查官方启动器日志失败: " + path);
                return false;
            }
        }

        private static DateTime _lastProbeErrorUtc = DateTime.MinValue;
        private static int _suppressedProbeErrorCount;
        private static readonly object _probeErrorLogLock = new object();

        /// <summary>
        /// 官启监测每秒运行一次；对预期会频繁出现的探测异常做限流，避免把日志刷爆。
        /// 被限流的异常不会被静默丢弃：计数后在下一次实际记录时把期间累计次数一并写入日志。
        /// </summary>
        private static void RecordProbeErrorOnce(Exception ex, string context)
        {
            try
            {
                int suppressed;
                lock (_probeErrorLogLock)
                {
                    DateTime now = DateTime.UtcNow;
                    if (now - _lastProbeErrorUtc < TimeSpan.FromMinutes(5))
                    {
                        _suppressedProbeErrorCount++;
                        return;
                    }
                    suppressed = _suppressedProbeErrorCount;
                    _suppressedProbeErrorCount = 0;
                    _lastProbeErrorUtc = now;
                }
                App.AppLog.RecordCaught(ex, context +
                    "（探测异常已限流：5 分钟窗口；此前窗口另有 " + suppressed + " 次同类异常累计于此）");
            }
            catch (Exception logEx)
            {
                System.Diagnostics.Trace.WriteLine("[OfficialLauncherTools] 记录探测异常失败: " + logEx);
                lock (_probeErrorLogLock) { _suppressedProbeErrorCount++; }
            }
        }

        private static bool IsOfficialLauncherProcessRunning()
        {
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        string name = p.ProcessName ?? "";
                        if (name.IndexOf("MinecraftLauncher", StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;

                        // 新版官方启动器（包括 Microsoft Store / MSIX 版）的进程名是 Minecraft.exe。
                        // 安装位置可以任意设置：MSIX 可以通过系统移动到其它磁盘，Get-Process 的
                        // Path 可能显示 WindowsApps 虚拟路径，任务管理器则显示实际安装目录。
                        // 因此这里只按官方启动器的固定进程名判断，不依赖安装路径。
                        // Java 游戏本体是 javaw.exe，基岩版是 Minecraft.Windows.exe，不会误判。
                        if (string.Equals(name, "Minecraft", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch (Exception ex)
                    {
                        // 不读取 MainModule / MainWindowTitle：32 位启动器读取 64 位进程的模块会抛
                        // “32 位进程无法访问 64 位进程的模块”，每秒每进程一条会刷爆日志。
                        // 只用不触发跨位数访问的 ProcessName；意外失败做限流记录。
                        RecordProbeErrorOnce(ex, "枚举官方启动器进程名失败");
                    }
                    finally
                    {
                        try { p.Dispose(); }
                        catch (Exception disposeEx) { RecordProbeErrorOnce(disposeEx, "释放 Process 对象失败"); }
                    }
                }
            }
            catch (Exception ex)
            {
                RecordProbeErrorOnce(ex, "Process.GetProcesses 枚举进程失败");
            }
            return false;
        }

        // 导出官启目录时保留的 Minecraft 运行时 / 游戏数据顶层项。
        // 官方启动器的 launcher_*（账户、日志、UI 状态等）、缓存、下载临时目录均不在白名单中。
        private static readonly HashSet<string> ExportKeepDirs =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "assets", "libraries", "versions", "runtime", "bin", "natives",
                "saves", "mods", "config", "defaultconfigs", "resourcepacks", "shaderpacks",
                "kubejs", "scripts", "schematics", "screenshots", "replay_recordings",
                "local", "icons", "datapacks",
            };

        private static readonly HashSet<string> ExportKeepFiles =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "options.txt", "optionsof.txt", "optionsshaders.txt",
                "servers.dat", "servers.dat_old", "realms_persistence.json",
                "usercache.json", "usernamecache.json",
                "banned-ips.json", "banned-players.json", "ops.json", "whitelist.json",
                "commands.yml", "help.yml", "permissions.yml", "tablist.yml", "eula.txt",
            };

        // ============================================================
        //  1. 数据迁移：移动 .minecraft 后 mklink /J
        // ============================================================

        public static OfficialToolResult MigrateGameData(string officialDir, string targetDir,
            Action<string> log = null)
        {
            if (string.IsNullOrEmpty(officialDir) || !Directory.Exists(officialDir))
                throw new DirectoryNotFoundException("找不到官方启动器目录：" + officialDir);

            if (string.IsNullOrEmpty(targetDir))
                throw new ArgumentException("目标目录为空");

            string sourceFull = Path.GetFullPath(officialDir).TrimEnd('\\');
            string targetFull = Path.GetFullPath(targetDir).TrimEnd('\\');

            if (IsReparsePoint(sourceFull))
                throw new InvalidOperationException("这个目录已经是目录联接（或符号链接），无需重复迁移。");

            if (string.Equals(sourceFull, targetFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("目标目录不能与原目录相同。");

            if ((targetFull + "\\").StartsWith(sourceFull + "\\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("目标目录不能位于原 .minecraft 目录内部。");

            if (Directory.Exists(targetFull) && Directory.GetFileSystemEntries(targetFull).Length > 0)
                throw new IOException("目标目录已存在且不为空：" + targetFull);
            if (File.Exists(targetFull))
                throw new IOException("目标路径已存在同名文件：" + targetFull);

            var result = new OfficialToolResult { TargetPath = targetFull };
            string parent = Path.GetDirectoryName(targetFull);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

            log?.Invoke("[迁移] 正在移动 .minecraft 到 " + targetFull);
            bool moved = false;
            try
            {
                try
                {
                    Directory.Move(sourceFull, targetFull);
                }
                catch (IOException)
                {
                    // 跨磁盘卷时 Directory.Move 可能失败：复制完整目录后删除原目录
                    CopyTree(sourceFull, targetFull, result, log, skipReparse: true, merge: false);
                    if (result.Errors.Count > 0)
                        throw new IOException("移动时有文件复制失败：" + result.Errors[0]);
                    Directory.Delete(sourceFull, true);
                }
                moved = true;

                log?.Invoke("[迁移] 正在创建目录联接 mklink /J");
                CreateJunction(sourceFull, targetFull);

                result.FilesCopied = result.FilesCopied == 0 ? 1 : result.FilesCopied;
                log?.Invoke("[迁移] 完成：" + sourceFull + " -> " + targetFull);
                return result;
            }
            catch
            {
                // 目录联接没建成功时尽量把数据搬回原位置，避免官方启动器找不到 .minecraft
                if (moved)
                {
                    try
                    {
                        if (!Directory.Exists(sourceFull) && Directory.Exists(targetFull))
                        {
                            try { Directory.Move(targetFull, sourceFull); }
                            catch (Exception __jclEx) {
                                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/OfficialLauncherTools.cs:204");
 CopyTree(targetFull, sourceFull, new OfficialToolResult(), null, true, false); }
                        }
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/OfficialLauncherTools.cs:207");
 }
                }
                throw;
            }
        }

        private static bool IsReparsePoint(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/OfficialLauncherTools.cs:216");
 return false; }
        }

        private static void CreateJunction(string linkPath, string targetPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c mklink /J \"" + linkPath + "\" \"" + targetPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.Default,
                StandardErrorEncoding = Encoding.Default,
            };

            using (var p = Process.Start(psi))
            {
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                p.WaitForExit();

                if (p.ExitCode != 0 || !Directory.Exists(linkPath))
                    throw new IOException("创建目录联接失败：" + (stderr ?? stdout).Trim());
            }
        }

        // ============================================================
        //  2. 导入当前 .minecraft 到官方启动器
        // ============================================================

        public static OfficialToolResult ImportCurrentMinecraft(string officialDir,
            Action<string> log = null)
        {
            string source = App.minecraftPath;
            if (string.IsNullOrEmpty(source) || !Directory.Exists(source))
                throw new DirectoryNotFoundException("找不到当前启动器的 .minecraft 目录：" + source);
            if (string.IsNullOrEmpty(officialDir))
                throw new ArgumentException("官方启动器目录为空");

            string srcFull = Path.GetFullPath(source).TrimEnd('\\');
            string dstFull = Path.GetFullPath(officialDir).TrimEnd('\\');
            if (string.Equals(srcFull, dstFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("当前 .minecraft 就是官方启动器目录，无需导入。");
            if (Directory.Exists(dstFull) && IsReparsePoint(dstFull) &&
                string.Equals(srcFull, dstFull, StringComparison.OrdinalIgnoreCase))
                return new OfficialToolResult();

            var result = new OfficialToolResult { TargetPath = dstFull };
            Directory.CreateDirectory(dstFull);

            bool isolated = true;
            try { isolated = SettingsManager.GetIsolationGameData(); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/OfficialLauncherTools.cs:269");
 }

            log?.Invoke("[导入] 开始复制到官方启动器：" + dstFull);

            if (isolated)
            {
                foreach (var sub in new[] { "assets", "libraries", "versions" })
                {
                    string s = Path.Combine(srcFull, sub);
                    if (Directory.Exists(s))
                    {
                        log?.Invoke("[导入] 正在合并 " + sub + " ...");
                        CopyTree(s, Path.Combine(dstFull, sub), result, log, skipReparse: true, merge: true);
                    }
                }
            }
            else
            {
                // 未启用版本隔离：旧项目的做法是合并整个 .minecraft
                foreach (var file in Directory.GetFiles(srcFull))
                {
                    string name = Path.GetFileName(file);
                    if (string.Equals(name, "launcher_profiles.json", StringComparison.OrdinalIgnoreCase))
                        continue; // 官启自己的 profiles 不能覆盖
                    CopySingleFile(file, Path.Combine(dstFull, name), result, log, merge: true);
                }
                foreach (var dir in Directory.GetDirectories(srcFull))
                {
                    string name = Path.GetFileName(dir);
                    if (IsReparsePoint(dir)) { log?.Invoke("[导入] 跳过目录联接：" + name); continue; }
                    CopyTree(dir, Path.Combine(dstFull, name), result, log, skipReparse: true, merge: true);
                }
            }

            // 为官方启动器中现有（包括刚导入）的版本补齐 launcher_profiles.json 配置
            EnsureOfficialProfiles(dstFull, log, result);
            log?.Invoke("[导入] 完成：复制 " + result.FilesCopied + " 个文件，补回 " + result.ProfilesAdded + " 个版本配置");
            return result;
        }

        // ============================================================
        //  3. 导出官方启动器 .minecraft（过滤私有/非运行时文件）
        // ============================================================

        public static OfficialToolResult ExportOfficialMinecraft(string officialDir, string destDir,
            Action<string> log = null)
        {
            if (string.IsNullOrEmpty(officialDir) || !Directory.Exists(officialDir))
                throw new DirectoryNotFoundException("找不到官方启动器目录：" + officialDir);
            if (string.IsNullOrEmpty(destDir))
                throw new ArgumentException("目标目录为空");

            string srcFull = Path.GetFullPath(officialDir).TrimEnd('\\');
            string dstFull = Path.GetFullPath(destDir).TrimEnd('\\');
            if (string.Equals(srcFull, dstFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("导出目录不能与官方启动器目录相同。");
            if ((dstFull + "\\").StartsWith(srcFull + "\\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("导出目录不能位于官方启动器目录内部。");

            if (Directory.Exists(dstFull) && Directory.GetFileSystemEntries(dstFull).Length > 0)
                throw new IOException("导出目标已存在且不为空：" + dstFull);
            if (File.Exists(dstFull))
                throw new IOException("导出目标路径已有同名文件：" + dstFull);

            var result = new OfficialToolResult { TargetPath = dstFull };
            Directory.CreateDirectory(dstFull);
            log?.Invoke("[导出] 开始筛选并复制运行时 / 游戏数据文件...");

            // 只复制白名单顶层目录/文件；launcher_*、logs、cache 等私有/缓存内容不会进入导出目录。
            foreach (var dir in Directory.GetDirectories(srcFull))
            {
                string name = Path.GetFileName(dir);
                if (!ExportKeepDirs.Contains(name)) continue;
                if (IsReparsePoint(dir)) { log?.Invoke("[导出] 跳过目录联接：" + name); continue; }
                CopyTree(dir, Path.Combine(dstFull, name), result, log, skipReparse: true, merge: false);
            }

            foreach (var file in Directory.GetFiles(srcFull))
            {
                string name = Path.GetFileName(file);
                if (!ExportKeepFiles.Contains(name)) continue;
                CopySingleFile(file, Path.Combine(dstFull, name), result, log, merge: false);
            }

            log?.Invoke("[导出] 完成：已过滤官方启动器私有文件，复制 " + result.FilesCopied + " 个文件");
            return result;
        }

        // ============================================================
        //  4. 修复官方启动器版本显示
        // ============================================================

        public static OfficialToolResult FixVersionDisplay(string officialDir, Action<string> log = null)
        {
            if (string.IsNullOrEmpty(officialDir) || !Directory.Exists(officialDir))
                throw new DirectoryNotFoundException("找不到官方启动器目录：" + officialDir);

            var result = new OfficialToolResult { TargetPath = officialDir };
            EnsureOfficialProfiles(officialDir, log, result);
            log?.Invoke("[官启] 检查 " + result.VersionsChecked + " 个版本，补回 " + result.ProfilesAdded + " 个配置");
            return result;
        }

        private static void EnsureOfficialProfiles(string officialDir, Action<string> log,
            OfficialToolResult result)
        {
            string versionsDir = Path.Combine(officialDir, "versions");
            if (!Directory.Exists(versionsDir))
            {
                log?.Invoke("[官启] 找不到 versions 目录：" + versionsDir);
                return;
            }

            string profilePath = Path.Combine(officialDir, "launcher_profiles.json");
            bool missing = !File.Exists(profilePath) || new FileInfo(profilePath).Length == 0;
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

            Dictionary<string, object> root = null;
            if (!missing)
            {
                try
                {
                    root = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(profilePath));
                }
                catch (Exception ex)
                {
                    throw new InvalidDataException("launcher_profiles.json 解析失败，未做修改：" + ex.Message, ex);
                }
            }
            if (root == null) root = new Dictionary<string, object>();

            Dictionary<string, object> profiles = null;
            object rawProfiles;
            if (root.TryGetValue("profiles", out rawProfiles))
                profiles = rawProfiles as Dictionary<string, object>;

            if (profiles == null)
            {
                profiles = new Dictionary<string, object>();
                root["profiles"] = profiles;
            }

            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pv in profiles.Values)
            {
                var pd = pv as Dictionary<string, object>;
                if (pd == null) continue;
                string lv = pd.ContainsKey("lastVersionId") && pd["lastVersionId"] != null
                    ? pd["lastVersionId"].ToString() : null;
                if (!string.IsNullOrEmpty(lv)) existing.Add(lv);
            }

            int added = 0, checkedCount = 0;
            string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

            foreach (var dir in Directory.GetDirectories(versionsDir))
            {
                string versionId = Path.GetFileName(dir);
                string jsonPath = Path.Combine(dir, versionId + ".json");
                if (!File.Exists(jsonPath)) continue;

                checkedCount++;
                if (existing.Contains(versionId)) continue;

                string profileId = Guid.NewGuid().ToString("N");
                while (profiles.ContainsKey(profileId)) profileId = Guid.NewGuid().ToString("N");

                profiles[profileId] = new Dictionary<string, object>
                {
                    { "name", versionId },
                    { "type", "custom" },
                    { "created", now },
                    { "lastUsed", now },
                    { "lastVersionId", versionId },
                    { "icon", "Grass" },
                };
                existing.Add(versionId);
                added++;
                log?.Invoke("[官启] 补回版本配置：" + versionId);
            }

            result.VersionsChecked += checkedCount;
            result.ProfilesAdded += added;

            if (added > 0 || missing)
            {
                if (!root.ContainsKey("settings")) root["settings"] = new Dictionary<string, object>();
                if (!root.ContainsKey("version")) root["version"] = 3;
                File.WriteAllText(profilePath, ser.Serialize(root), new UTF8Encoding(false));
            }
        }

        // ============================================================
        //  递归复制
        // ============================================================

        private static void CopySingleFile(string src, string dst, OfficialToolResult result,
            Action<string> log, bool merge)
        {
            try
            {
                if (merge && File.Exists(dst)) { result.FilesSkipped++; return; }
                string dir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                long len = new FileInfo(src).Length;
                File.Copy(src, dst, !merge);
                result.FilesCopied++;
                result.BytesCopied += len;
            }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/OfficialLauncherTools.cs:478");

                result.Errors.Add(Path.GetFileName(src) + ": " + ex.Message);
                log?.Invoke("[复制失败] " + src + " -> " + dst + " : " + ex.Message);
            }
        }

        private static void CopyTree(string sourceDir, string destDir, OfficialToolResult result,
            Action<string> log, bool skipReparse, bool merge)
        {
            if (!Directory.Exists(sourceDir)) return;
            try { Directory.CreateDirectory(destDir); }
            catch (Exception ex)
            {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/OfficialLauncherTools.cs:490");

                result.Errors.Add(destDir + ": " + ex.Message);
                return;
            }

            string[] files;
            try { files = Directory.GetFiles(sourceDir); }
            catch (Exception ex) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/OfficialLauncherTools.cs:498");
 result.Errors.Add(sourceDir + ": " + ex.Message); files = new string[0]; }

            foreach (var file in files)
                CopySingleFile(file, Path.Combine(destDir, Path.GetFileName(file)), result, log, merge);

            string[] dirs;
            try { dirs = Directory.GetDirectories(sourceDir); }
            catch (Exception ex) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(ex, "Java/OfficialLauncherTools.cs:505");
 result.Errors.Add(sourceDir + ": " + ex.Message); dirs = new string[0]; }

            foreach (var dir in dirs)
            {
                if (skipReparse && IsReparsePoint(dir))
                {
                    log?.Invoke("[复制] 跳过目录联接：" + dir);
                    continue;
                }
                CopyTree(dir, Path.Combine(destDir, Path.GetFileName(dir)), result, log, skipReparse, merge);
            }
        }
    }
}
