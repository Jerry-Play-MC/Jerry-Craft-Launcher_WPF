using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public sealed class LayoutMigrationException : Exception
    {
        public LayoutMigrationException(string message) : base(message) { }
        public LayoutMigrationException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// 一个目录布局版本迁移步骤。步骤只负责声明和执行业务迁移，
    /// 状态提交、事务日志和失败回滚由布局迁移执行器统一处理。
    /// </summary>
    public abstract class LauncherLayoutMigrationStep
    {
        public abstract int FromVersion { get; }
        public abstract int ToVersion { get; }
        public abstract string Id { get; }
        public virtual string Description { get { return Id; } }
        public abstract void Apply(LayoutMigrationContext context);
    }

    public sealed class LayoutMigrationOperation
    {
        public string Kind { get; set; }
        public string Source { get; set; }
        public string Destination { get; set; }
    }

    public sealed class LayoutMigrationJournal
    {
        public int FromVersion { get; set; }
        public int ToVersion { get; set; }
        public string StartedUtc { get; set; }
        public List<LayoutMigrationOperation> Operations { get; set; }
    }

    /// <summary>
    /// 迁移步骤可使用的目录操作。所有操作都会先写入事务日志再执行，
    /// 遇到失败或断电重启时可以按日志反向移回。
    /// </summary>
    public sealed class LayoutMigrationContext
    {
        private readonly LauncherLayoutPaths _paths;
        private readonly Action<LayoutMigrationJournal> _persistJournal;

        internal LayoutMigrationContext(LauncherLayoutPaths paths, LayoutMigrationJournal journal,
            Action<LayoutMigrationJournal> persistJournal, Action<string> log)
        {
            _paths = paths;
            Journal = journal;
            _persistJournal = persistJournal;
            Log = log ?? delegate { };
        }

        public LauncherLayoutPaths Paths { get { return _paths; } }
        public string Root { get { return _paths.Root; } }
        public LayoutMigrationJournal Journal { get; private set; }
        public Action<string> Log { get; private set; }

        public bool MoveDirectoryIfExists(string sourcePath, string destinationPath)
        {
            string source = ResolveUnderRoot(sourcePath);
            string destination = ResolveUnderRoot(destinationPath);

            if (Directory.Exists(source) && !Directory.Exists(destination))
            {
                string parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                AddOperation("MoveDirectory", source, destination);
                Directory.Move(source, destination);
                Log("移动目录：" + source + " -> " + destination);
                return true;
            }

            if (!Directory.Exists(source) && Directory.Exists(destination))
            {
                Log("目录已迁移，跳过：" + destination);
                return false;
            }

            if (Directory.Exists(source) && Directory.Exists(destination))
                throw new IOException("迁移目标目录已存在，不能合并覆盖：" + destination);
            return false;
        }

        public void MoveDirectory(string sourcePath, string destinationPath)
        {
            string source = ResolveUnderRoot(sourcePath);
            if (!MoveDirectoryIfExists(source, destinationPath))
            {
                string destination = ResolveUnderRoot(destinationPath);
                if (Directory.Exists(destination)) return;
                throw new DirectoryNotFoundException("迁移源目录不存在：" + source);
            }
        }

        public bool MoveFileIfExists(string sourcePath, string destinationPath)
        {
            string source = ResolveUnderRoot(sourcePath);
            string destination = ResolveUnderRoot(destinationPath);

            if (File.Exists(source) && !File.Exists(destination))
            {
                string parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                AddOperation("MoveFile", source, destination);
                File.Move(source, destination);
                Log("移动文件：" + source + " -> " + destination);
                return true;
            }

            if (!File.Exists(source) && File.Exists(destination))
            {
                Log("文件已迁移，跳过：" + destination);
                return false;
            }

            if (File.Exists(source) && File.Exists(destination))
                throw new IOException("迁移目标文件已存在，不能覆盖：" + destination);
            return false;
        }

        public void MoveFile(string sourcePath, string destinationPath)
        {
            string source = ResolveUnderRoot(sourcePath);
            if (!MoveFileIfExists(source, destinationPath))
            {
                string destination = ResolveUnderRoot(destinationPath);
                if (File.Exists(destination)) return;
                throw new FileNotFoundException("迁移源文件不存在：" + source, source);
            }
        }

        private void AddOperation(string kind, string source, string destination)
        {
            if (Journal.Operations == null) Journal.Operations = new List<LayoutMigrationOperation>();
            Journal.Operations.Add(new LayoutMigrationOperation
            {
                Kind = kind,
                Source = source,
                Destination = destination,
            });
            _persistJournal(Journal);
        }

        private string ResolveUnderRoot(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("迁移路径不能为空", "path");
            string full = Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(_paths.Root, path));
            return LayoutMigrationFileSystem.EnsureWithinRoot(_paths.Root, full);
        }
    }

    public static class LayoutMigrationFileSystem
    {
        public static string EnsureWithinRoot(string root, string fullPath)
        {
            string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string normalizedPath = Path.GetFullPath(fullPath);
            if (!normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("迁移路径超出启动器根目录：" + fullPath);
            return normalizedPath;
        }
    }

    public static class LayoutMigrationJournalStore
    {
        public static LayoutMigrationJournal Read(string path)
        {
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                var journal = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .Deserialize<LayoutMigrationJournal>(json);
                if (journal == null || journal.Operations == null)
                    throw new InvalidDataException("事务日志内容无效");
                return journal;
            }
            catch (InvalidDataException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new LayoutMigrationException("无法读取目录迁移事务日志：" + path, ex);
            }
        }

        public static void Write(string path, LayoutMigrationJournal journal)
        {
            if (journal == null) throw new ArgumentNullException("journal");
            if (journal.Operations == null) journal.Operations = new List<LayoutMigrationOperation>();

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(journal);
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, json, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temporary, path);
        }

        public static void DeleteIfExists(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
        }

        public static void Rollback(LauncherLayoutPaths paths, LayoutMigrationJournal journal, Action<string> log)
        {
            log = log ?? delegate { };
            if (journal == null) return;
            var operations = journal.Operations == null
                ? new List<LayoutMigrationOperation>()
                : new List<LayoutMigrationOperation>(journal.Operations);
            for (int i = operations.Count - 1; i >= 0; i--)
            {
                var operation = operations[i];
                if (operation == null) continue;
                string source = LayoutMigrationFileSystem.EnsureWithinRoot(paths.Root, operation.Source);
                string destination = LayoutMigrationFileSystem.EnsureWithinRoot(paths.Root, operation.Destination);

                if (string.Equals(operation.Kind, "MoveDirectory", StringComparison.OrdinalIgnoreCase))
                {
                    if (Directory.Exists(destination) && !Directory.Exists(source))
                    {
                        string parent = Path.GetDirectoryName(source);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        Directory.Move(destination, source);
                        log("回滚目录：" + destination + " -> " + source);
                    }
                    else if (Directory.Exists(source) && Directory.Exists(destination))
                    {
                        throw new IOException("回滚冲突，源目录和目标目录同时存在：" + destination);
                    }
                    else if (!Directory.Exists(source) && !Directory.Exists(destination))
                    {
                        throw new IOException("回滚时源目录和目标目录均不存在：" + source);
                    }
                }
                else if (string.Equals(operation.Kind, "MoveFile", StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(destination) && !File.Exists(source))
                    {
                        string parent = Path.GetDirectoryName(source);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        File.Move(destination, source);
                        log("回滚文件：" + destination + " -> " + source);
                    }
                    else if (File.Exists(source) && File.Exists(destination))
                    {
                        throw new IOException("回滚冲突，源文件和目标文件同时存在：" + destination);
                    }
                    else if (!File.Exists(source) && !File.Exists(destination))
                    {
                        throw new IOException("回滚时源文件和目标文件均不存在：" + source);
                    }
                }
                else
                {
                    throw new InvalidDataException("未知的目录迁移操作：" + operation.Kind);
                }
            }
        }
    }

    public static class LauncherLayoutMigrationRegistry
    {
        private static readonly LauncherLayoutMigrationStep[] Steps =
        {
            new LayoutMigrationV1ToV2(),
            // 后续增加目录布局版本时，在这里按 FromVersion 递增顺序登记步骤。
        };

        public static IReadOnlyList<LauncherLayoutMigrationStep> All
        {
            get { return Steps; }
        }
    }

    public static class LauncherLayoutCompatibility
    {
        public static LauncherLayoutState EnsureCurrentLayout()
        {
            return EnsureCurrentLayout(LauncherLayout.Current, LauncherLayout.CurrentVersion,
                LauncherLayoutMigrationRegistry.All, null);
        }

        public static LauncherLayoutState EnsureCurrentLayout(Action<string> log)
        {
            return EnsureCurrentLayout(LauncherLayout.Current, LauncherLayout.CurrentVersion,
                LauncherLayoutMigrationRegistry.All, log);
        }

        public static LauncherLayoutState EnsureCurrentLayout(LauncherLayoutPaths paths, int targetVersion,
            IEnumerable<LauncherLayoutMigrationStep> steps, Action<string> log)
        {
            if (paths == null) throw new ArgumentNullException("paths");
            if (targetVersion < LauncherLayout.BaselineVersion)
                throw new ArgumentOutOfRangeException("targetVersion");
            log = log ?? delegate { };

            var state = LauncherLayoutStateStore.ReadOrBaseline(paths.LayoutStateFile);
            if (File.Exists(paths.LayoutJournalFile))
            {
                var recoveryJournal = LayoutMigrationJournalStore.Read(paths.LayoutJournalFile);
                if (recoveryJournal.ToVersion <= state.LayoutVersion)
                {
                    log("目录布局迁移已提交，清理事务日志。");
                }
                else
                {
                    log("检测到未完成的目录布局迁移，正在回滚。");
                    LayoutMigrationJournalStore.Rollback(paths, recoveryJournal, log);
                }
                LayoutMigrationJournalStore.DeleteIfExists(paths.LayoutJournalFile);
                state = LauncherLayoutStateStore.ReadOrBaseline(paths.LayoutStateFile);
            }

            if (state.LayoutVersion > targetVersion)
                throw new LayoutMigrationException(
                    "当前数据目录布局版本为 " + state.LayoutVersion + "，高于此启动器支持的版本 " +
                    targetVersion + "。请使用更新版本的启动器，避免用旧版本继续操作数据目录。");

            if (state.LayoutVersion == targetVersion)
            {
                if (!File.Exists(paths.LayoutStateFile))
                    LauncherLayoutStateStore.Write(paths.LayoutStateFile,
                        LauncherLayoutStateStore.CreateCurrentState(targetVersion, ""));
                return state;
            }

            var orderedSteps = (steps ?? Enumerable.Empty<LauncherLayoutMigrationStep>())
                .OrderBy(s => s.FromVersion).ToList();
            var chain = BuildChain(orderedSteps, state.LayoutVersion, targetVersion);

            var journal = new LayoutMigrationJournal
            {
                FromVersion = state.LayoutVersion,
                ToVersion = targetVersion,
                StartedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                Operations = new List<LayoutMigrationOperation>(),
            };
            LayoutMigrationJournalStore.Write(paths.LayoutJournalFile, journal);

            var context = new LayoutMigrationContext(paths, journal, delegate(LayoutMigrationJournal j)
            {
                LayoutMigrationJournalStore.Write(paths.LayoutJournalFile, j);
            }, log);

            try
            {
                foreach (var step in chain)
                {
                    log("开始目录布局迁移 " + step.FromVersion + " -> " + step.ToVersion + "：" + step.Description);
                    step.Apply(context);
                }
            }
            catch (Exception ex)
            {
                log("目录布局迁移失败，开始回滚：" + ex.Message);
                try
                {
                    LayoutMigrationJournalStore.Rollback(paths, context.Journal, log);
                    LayoutMigrationJournalStore.DeleteIfExists(paths.LayoutJournalFile);
                }
                catch (Exception rollbackEx)
                {
                    throw new LayoutMigrationException(
                        "目录布局迁移失败，且自动回滚未完成。事务日志已保留：" + paths.LayoutJournalFile +
                        "。迁移错误：" + ex.Message + "；回滚错误：" + rollbackEx.Message,
                        new AggregateException(ex, rollbackEx));
                }
                throw new LayoutMigrationException("目录布局迁移失败，已回滚：" + ex.Message, ex);
            }

            var committed = new LauncherLayoutState
            {
                LayoutVersion = targetVersion,
                LastMigration = chain[chain.Count - 1].Id,
                UpdatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            };
            LauncherLayoutStateStore.Write(paths.LayoutStateFile, committed);
            LayoutMigrationJournalStore.DeleteIfExists(paths.LayoutJournalFile);
            log("目录布局迁移完成，当前布局版本：" + targetVersion);
            return committed;
        }

        private static List<LauncherLayoutMigrationStep> BuildChain(
            List<LauncherLayoutMigrationStep> orderedSteps, int fromVersion, int targetVersion)
        {
            var chain = new List<LauncherLayoutMigrationStep>();
            int version = fromVersion;
            while (version < targetVersion)
            {
                var step = orderedSteps.FirstOrDefault(s => s.FromVersion == version && s.ToVersion == version + 1);
                if (step == null)
                    throw new LayoutMigrationException("缺少目录布局迁移步骤：" + version + " -> " + (version + 1));
                chain.Add(step);
                version = step.ToVersion;
            }
            return chain;
        }
    }
}
