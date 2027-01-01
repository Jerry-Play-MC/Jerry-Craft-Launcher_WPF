using System;
using System.IO;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 布局 1 → 布局 2：
    ///   .minecraft                  → JavaEdition\Client
    ///   Server（启动器根目录）       → JavaEdition\Server
    /// 新的 BedrockEdition\Client 与 BedrockEdition\Server 由启动阶段创建。
    /// 旧目录按整体移动，移动前写入事务日志；目标已有非空数据时保留旧目录，不合并覆盖。
    /// </summary>
    public sealed class LayoutMigrationV1ToV2 : LauncherLayoutMigrationStep
    {
        public override int FromVersion { get { return 1; } }
        public override int ToVersion { get { return 2; } }
        public override string Id { get { return "legacy-edition-roots-to-v2"; } }
        public override string Description
        {
            get { return "迁移 Java 客户端、Java 服务端到 JavaEdition 目录布局"; }
        }

        public override void Apply(LayoutMigrationContext context)
        {
            if (context == null) throw new ArgumentNullException("context");
            MoveLegacyDirectory(context, ".minecraft", Path.Combine("JavaEdition", "Client"));
            MoveLegacyDirectory(context, "Server", Path.Combine("JavaEdition", "Server"));
        }

        private static void MoveLegacyDirectory(LayoutMigrationContext context,
            string legacyRelative, string targetRelative)
        {
            string source = Path.Combine(context.Root, legacyRelative);
            string target = Path.Combine(context.Root, targetRelative);

            if (!Directory.Exists(source))
            {
                if (File.Exists(source))
                    context.Log("旧布局路径不是目录，保留原样：" + source);
                return;
            }

            if (File.Exists(target))
                throw new LayoutMigrationException("新布局目录位置被同名文件占用，不能迁移：" + target);

            if (Directory.Exists(target))
            {
                if (Directory.GetFileSystemEntries(target).Length == 0)
                {
                    Directory.Delete(target, false);
                    context.Log("移除空的布局目标目录，准备迁移：" + target);
                }
                else
                {
                    context.Log("新旧目录同时存在且新目录非空，保留旧目录并使用新目录：" +
                                source + " -> " + target);
                    return;
                }
            }

            context.MoveDirectory(source, target);
        }
    }
}
