using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class LaunchErrorFinding
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Detail { get; set; }
        public string Fix { get; set; }
        public string Evidence { get; set; }
        public int Priority { get; set; }
    }

    public class LaunchErrorAnalysis
    {
        public int ExitCode { get; set; }
        public List<LaunchErrorFinding> Findings { get; set; }
        public List<string> EvidenceFiles { get; set; }
        public string ReportText { get; set; }
        public bool HasFindings { get { return Findings != null && Findings.Count > 0; } }
    }

    /// <summary>
    /// 启动日志错误分析。规则综合了旧项目的 LogErrorAnalyzer、HMCL CrashReportAnalyzer、
    /// PCL CE CrashRuleCatalog、Portal CrashReasons、Axolotl 登录错误提示等实现。
    /// 仅做诊断建议，不会自动修改用户文件或模组。
    /// </summary>
    public static class LaunchErrorAnalyzer
    {
        private class Rule
        {
            public string Id;
            public Regex Pattern;
            public int Priority;
            public Func<Match, string, LaunchErrorFinding> Build;
        }

        private static readonly List<Rule> Rules = BuildRules();

        private static void Add(List<Rule> rules, string id, string pattern, string title,
            string detail, string fix, int priority = 100, bool singleline = false)
        {
            rules.Add(new Rule
            {
                Id = id,
                Priority = priority,
                Pattern = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant |
                    (singleline ? RegexOptions.Singleline : RegexOptions.None)),
                Build = (m, text) => new LaunchErrorFinding
                {
                    Id = id, Title = title, Detail = detail, Fix = fix, Priority = priority,
                    Evidence = Evidence(text, m)
                }
            });
        }

        private static void AddDynamic(List<Rule> rules, string id, string pattern, int priority,
            Func<Match, string, LaunchErrorFinding> builder, bool singleline = false)
        {
            rules.Add(new Rule
            {
                Id = id,
                Priority = priority,
                Pattern = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant |
                    (singleline ? RegexOptions.Singleline : RegexOptions.None)),
                Build = (m, text) =>
                {
                    var f = builder(m, text);
                    f.Id = id;
                    f.Priority = priority;
                    if (string.IsNullOrEmpty(f.Evidence)) f.Evidence = Evidence(text, m);
                    return f;
                }
            });
        }

        private static string SafeGroup(Match m, string name)
        {
            if (m == null || !m.Groups[name].Success) return "";
            return m.Groups[name].Value.Trim();
        }

        private static string Evidence(string text, Match m)
        {
            if (text == null || m == null) return "";
            int idx = Math.Max(0, Math.Min(m.Index, text.Length));
            int lineStart = text.LastIndexOf('\n', Math.Max(0, idx - 1));
            lineStart = lineStart < 0 ? 0 : lineStart + 1;
            int lineEnd = text.IndexOf('\n', Math.Min(text.Length - 1, idx + Math.Max(0, m.Length - 1)));
            if (lineEnd < 0) lineEnd = text.Length;
            if (lineEnd <= lineStart) return text.Substring(idx, Math.Min(m.Length, text.Length - idx)).Trim();
            string line = text.Substring(lineStart, lineEnd - lineStart).Trim();
            if (line.Length > 360) line = line.Substring(0, 360) + "...";
            return line;
        }

        private static LaunchErrorFinding Finding(string title, string detail, string fix, string evidence = "")
        {
            return new LaunchErrorFinding { Title = title, Detail = detail, Fix = fix, Evidence = evidence };
        }

        private static string MajorToJava(int major)
        {
            if (major >= 46) return "Java " + (major - 44);
            switch (major)
            {
                case 45: return "Java 1.1";
                case 46: return "Java 1.2";
                case 47: return "Java 1.3";
                case 48: return "Java 1.4";
                case 49: return "Java 5";
                case 50: return "Java 6";
                case 51: return "Java 7";
                case 52: return "Java 8";
                case 53: return "Java 9";
                case 54: return "Java 10";
                case 55: return "Java 11";
                default: return "Java (class " + major + ")";
            }
        }

        private static List<Rule> BuildRules()
        {
            var r = new List<Rule>();

            // ===================== 登录 / 正版账号 =====================
            Add(r, "AUTH_RELOGIN", @"invalid_grant|AADSTS70000|AADSTS50173|AADSTS700082|AADSTS70008|token has expired or was revoked|Failed to deserialize response to JSON during step RefreshOAuthToken", "Microsoft 登录凭据已失效（密码可能已更改）",
                "保存的 Microsoft 刷新令牌已过期、被撤销，或账户密码/安全信息已更改，无法继续用它自动登录。",
                "在启动器中重新登录该 Microsoft 账户；如果是已保存的角色，请删除/重新添加该正版角色后再试。", 5);
            Add(r, "AUTH_NOT_OWNED", @"尚未购买 Minecraft|未购买 Minecraft|doesn't own Minecraft|does not own Minecraft|Failed to fetch player profile|没有可用的 Minecraft Java 版档案|No Minecraft profile|Minecraft Not Found", "该账户尚未购买 Minecraft 或没有 Java 版档案",
                "Microsoft 登录可能成功，但 Minecraft 服务没有返回 Java 版档案：可能是账号未购买游戏、买错账号，或刚购买/刚改名后档案尚未生成。",
                "确认登录的是已购买 Minecraft: Java 版的 Microsoft 账号；若是刚购买，请先用官方启动器登录并启动一次，等待档案生成后再试。", 5);
            Add(r, "AUTH_RATE_LIMIT", @"HTTP[^\r\n]*\b429\b|Status Code:\s*429|Too Many Requests|尝试次数过多|限制了登录请求", "登录请求被暂时限制（HTTP 429）",
                "Microsoft 或 Minecraft 认证服务因短时间内请求过多而拒绝了登录。",
                "等待约一小时或更久后重试，不要连续点击登录；若仍失败，稍后再试。", 12);
            Add(r, "AUTH_SERVICE_5XX", @"(?:HTTP|Status Code|状态码)[^\r\n]{0,16}\b5\d\d\b|Service Unavailable|Bad Gateway|Gateway Timeout|服务暂时不可用", "Microsoft/Minecraft 登录服务暂时故障",
                "认证服务器返回了 5xx 错误或暂时不可用。",
                "等待几分钟后重试，并检查 Xbox 服务状态；如果官方启动器也登录失败，请等待服务恢复。", 25);
            Add(r, "AUTH_NETWORK", @"UnknownHostException|NameResolutionFailure|SocketTimeoutException|ConnectFailure|Connection refused|SSLHandshakeException|The remote name could not be resolved|无法连接 Microsoft、Xbox 或 Minecraft 登录服务|Could not connect to the Microsoft, Xbox, or Minecraft", "无法连接登录服务（网络/DNS/代理/SSL）",
                "启动器无法连接 Microsoft、Xbox 或 Minecraft 服务，可能是网络断开、DNS 污染、代理/VPN、防火墙、hosts 文件或 SSL 握手失败。",
                "检查网络与系统时间；关闭或切换 VPN/代理；检查防火墙、杀毒软件与 hosts；如果 DNS 解析失败可更换 DNS。", 20);
            Add(r, "AUTH_XSTS_NO_PROFILE", @"2148916233", "Xbox 档案不存在或账号未拥有 Minecraft（XErr 2148916233）",
                "Microsoft 账户没有完成 Xbox 档案设置，或者没有 Minecraft Java 版许可。",
                "确认此账号已购买 Minecraft；按提示完成 Xbox 档案设置；如刚购买请等待档案同步后重试。", 8);
            Add(r, "AUTH_XSTS_REGION", @"2148916235", "Xbox Live 在当前地区不可用（XErr 2148916235）",
                "所在国家/地区不支持 Xbox Live，登录被拒绝。",
                "检查 Xbox 支持的地区列表；无法通过更换本地设置绕过地区限制。", 8);
            Add(r, "AUTH_XSTS_AGE", @"2148916222", "需要完成英国法规年龄验证（XErr 2148916222）",
                "Microsoft/Xbox 要求此账号完成英国年龄验证后才能登录。",
                "前往 Minecraft 登录页面按提示完成年龄验证，然后重试登录。", 8);
            Add(r, "AUTH_XSTS_ADULT", @"214891623[67]", "需要完成韩国成年人验证（XErr 2148916236/7）",
                "根据韩国法规，此账号需要完成成年人身份验证。",
                "登录 Xbox 并按提示完成身份验证，然后重试。", 8);
            Add(r, "AUTH_XSTS_CHILD", @"2148916238", "未成年账号未加入家庭组（XErr 2148916238）",
                "此账号为未成年账号，且尚未加入 Microsoft 家庭组。",
                "查看 Microsoft 家庭组设置指南，由监护人邀请加入家庭组并授予在线游戏权限后重试。", 8);
            Add(r, "AUTH_XSTS_BANNED", @"2148916227", "Xbox 账号被暂停（XErr 2148916227）",
                "此账号因违反 Xbox 社区准则而被暂停。",
                "前往 Xbox 支持页面查看处罚详情，如有需要可提交申诉。", 8);
            Add(r, "AUTH_XSTS_RESTRICTED", @"2148916229", "账号在线游戏权限受限（XErr 2148916229）",
                "此账号受到限制，没有进行在线游戏的权限。",
                "请监护人在 Microsoft Family 中更新在线游戏权限后重试。", 8);
            Add(r, "AUTH_XSTS_TOS", @"2148916234", "账号尚未接受 Xbox 服务条款（XErr 2148916234）",
                "此账号还没有接受 Xbox 服务条款。",
                "登录 Xbox 并接受相关服务条款后重试。", 8);
            Add(r, "AUTH_XSTS_OTHER", @"XErr\b|\bXSTS.*error\b", "Xbox 授权失败（XSTS）",
                "Xbox 服务拒绝了本次登录授权，日志未包含可识别的具体限制代码。",
                "先用官方启动器登录并完成 Microsoft/Xbox 的所有提示；确认使用拥有 Minecraft 的账号；检查系统时间后重试。", 30);
            Add(r, "AUTH_CLOCK", @"Failed to deserialize response to JSON during step SisuAuthenticate|Xbox services rejected the first sign-in response", "Xbox 拒绝了登录响应（检查系统时间）",
                "系统时间或时区不同步时，Xbox 服务可能拒绝登录令牌。",
                "在系统设置中开启自动设置时间/时区并同步时钟，重启启动器后重试登录。", 15);

            // ===================== Java 虚拟机 / 版本 =====================
            Add(r, "JAVA_OPENJ9", @"Open J9 is not supported|OpenJ9 is incompatible|\.J9VMInternals\.", "OpenJ9 虚拟机不受支持",
                "当前使用的是 OpenJ9 JVM，而 Minecraft、Forge/NeoForge 或部分模组工具链不支持它。",
                "改用 HotSpot Java（如 Eclipse Temurin、Microsoft OpenJDK、Oracle JDK），不要使用 OpenJ9。", 10);
            Add(r, "JAVA_TOO_NEW", @"Unable to make protected final java\.lang\.Class java\.lang\.ClassLoader\.defineClass|java\.lang\.NoSuchFieldException: ucp|because module java\.base does not export|Unsupported class file major version|ClassNotFoundException: jdk\.nashorn\.api\.scripting\.NashornScriptEngineFactory|ClassNotFoundException: java\.lang\.invoke\.LambdaMetafactory|ClassCastException:\s*(?:java\.base/jdk|class jdk\.)", "Java 版本过高，与旧版游戏/加载器不兼容",
                "当前 Java 对旧版 Minecraft、Forge、OptiFine 或 Mixin 太新，导致内部类或反射访问失败。",
                "改用该版本要求的 Java：旧版本通常用 Java 8，1.17–1.20.4 常用 Java 17，1.20.5+ 常用 Java 21；同时更新 Forge/NeoForge/Fabric 与模组。", 15);
            AddDynamic(r, "JAVA_TOO_OLD", @"UnsupportedClassVersionError|Unsupported major\.minor version", 12, (m, text) =>
            {
                var mm = Regex.Match(m.Value + " " + text.Substring(m.Index, Math.Min(120, text.Length - m.Index)),
                    @"(?:class file version |major\.minor version )(\d+)\.(\d+)");
                if (!mm.Success)
                    mm = Regex.Match(text, @"(?:class file version |major\.minor version )(\d+)\.(\d+)");
                string need = mm.Success ? MajorToJava(int.Parse(mm.Groups[1].Value)) : "更高版本的 Java";
                return Finding("Java 版本过低", "游戏、加载器或模组由较新的 Java 编译，当前 Java 无法加载，需要 " + need + "。",
                    "安装并切换到 " + need + " 或更高版本（注意：1.12.2 等旧版通常必须使用 Java 8）。");
            });
            Add(r, "JAVA_MOD_NEEDS_11", @"no such method: sun\.misc\.Unsafe\.defineAnonymousClass\(Class,byte\[\],Object\[\]\)Class/invokeVirtual|class file version 55\.0\), this version of the Java Runtime only recognizes class file versions up to 52\.0|requested compatibility level JAVA_11 could not be set", "模组/加载器需要 Java 11 或更高",
                "某个模组或加载器使用了更高版本 Java 的类文件或 API。",
                "为该实例选择 Java 17/21（视 Minecraft 版本要求），或更新/降级对应模组到支持当前 Java 的版本。", 14);
            Add(r, "JAVA_VERIFY", @"java\.lang\.VerifyError", "字节码验证失败", "模组/核心库损坏、下载不完整，或与当前 Java/加载器版本不兼容。",
                "重新下载可疑模组；确认 Java 与模组兼容；逐个禁用最近添加的模组排查类覆盖冲突。", 35);
            Add(r, "JAVA_NO_SUCH_METHOD", @"java\.lang\.NoSuchMethodError", "方法不存在：模组或加载器版本不匹配",
                "调用了当前 Minecraft/Forge/NeoForge/Fabric 中不存在的方法，常见于模组版本不匹配、OptiFine 与加载器不兼容，或加载器安装不完整。",
                "检查报错堆栈中的模组名并更新/移除对应模组；确认所有模组都支持当前游戏版本与加载器版本；若只有 OptiFine，参考 OptiFine 兼容提示。", 60);
            Add(r, "JAVA_NO_CLASS_DEF", @"java\.lang\.NoClassDefFoundError", "找不到类：依赖缺失或版本不完整",
                "某个类和它的依赖没有出现在类路径中，可能是缺少前置模组、加载器库不完整，或文件被清理误删。",
                "先查看日志里缺失的类名；补全该模组的前置依赖，更新模组与加载器，或在版本管理中重新下载/修复该实例。", 62);
            Add(r, "JAVA_CLASS_NOT_FOUND", @"java\.lang\.ClassNotFoundException", "找不到类（ClassNotFoundException）",
                "运行所需的部分库/依赖缺失，或加载器组件不完整。",
                "检查日志里的缺失类名，修复/重装加载器或重新下载版本；确认 libraries 目录没有被清理误删。", 65);
            Add(r, "JAVA_FABRIC_OLD_MIXIN", @"NoClassDefFoundError: org/spongepowered/asm/mixin/transformer/FabricMixinTransformerProxy", "Fabric Loader 版本与游戏/Mixin 不兼容",
                "旧版 Fabric Loader 与当前 Mixin/Java 不兼容。",
                "在版本管理中更新 Fabric Loader 到支持当前 Minecraft 版本的版本，并检查模组兼容性。", 16);
            Add(r, "JAVA_OLD_FORGE_NEW_JAVA", @"ManifestEntryVerifier", "旧版 Forge 与当前 Java 不兼容",
                "旧版 Forge/ModLauncher 使用了新 Java 已移除的 sun.security API。",
                "改用 Java 8；或者升级 Forge 到支持当前 Java 的版本。", 14);
            Add(r, "JAVA_INITIALIZER", @"ExceptionInInitializerError", "类初始化失败", "Java 类初始化时抛出异常，常见于 Java 版本不兼容、依赖缺失或模组冲突。",
                "查看紧随其后的 Caused by 异常和模组名；确认 Java 版本、更新模组与加载器。", 80);
            Add(r, "JAVA_STACK_OVERFLOW", @"StackOverflowError", "栈溢出（StackOverflowError）", "常见于模组递归调用、渲染距离/视距过高、内存参数不合理或某些优化模组冲突。",
                "降低渲染距离，临时禁用优化/渲染类模组（如光影、小地图），检查分配的内存；仍无法解决时逐个排查最近添加的模组。", 45);
            Add(r, "JAVA_ACCESS", @"IllegalAccessError: tried to access class|IllegalAccessException", "非法访问：加载器/模组不兼容",
                "模组或核心库试图访问不可见的类/方法，通常是版本不匹配或 Java 模块访问限制。",
                "更新相关模组与加载器到匹配的版本；若只在升级 Java 后出现，改用该版本要求的 Java。", 55);
            Add(r, "MAIN_CLASS", @"Could not find or load main class|Could not find the main class", "找不到主类（main class）",
                "版本 JSON 中的主类缺失，或类路径中的加载器/游戏 jar 不完整。",
                "重新安装对应加载器/版本，确认版本 JSON 的 mainClass 与 libraries 正确；如果开启了清理，检查是否误删了运行库。", 40);
            Add(r, "JAVA_UNSUPPORTED_OPTION", @"Unrecognized option: (?<opt>--?[^\s]+)|Unrecognized VM option '(?<opt>[^']+)'", "当前 Java 不支持某个 JVM 参数",
                "启动参数包含旧/新 Java 不支持的选项，或自定义 JVM 参数写错。",
                "清除设置中的附加 JVM 参数；或改用支持这些参数的 Java 版本。", 25);
            AddDynamic(r, "JAVA_HEAP_TOO_LARGE", @"Could not reserve enough space for (?<kb>\d+)KB object heap|The specified size exceeds the maximum representable size|Invalid maximum heap size", 18, (m, text) =>
            {
                string kb = SafeGroup(m, "kb");
                string detail = "JVM 无法保留请求的堆内存，常见原因是 32 位 Java 上限约 1.5GB，或给的最大内存超过了可用内存/系统上限。";
                if (!string.IsNullOrEmpty(kb))
                {
                    long val; if (long.TryParse(kb, out val))
                        detail = "JVM 无法保留约 " + (val / 1024) + " MB 的最大堆内存，可能是 32 位 Java 上限（约 1.5GB）或系统可用内存不足。";
                }
                return Finding("分配的内存超过 JVM/系统上限", detail,
                    "首选安装并使用 64 位 Java；如果已是 64 位，把最大内存降到 1024–4096 MB（视物理内存），关闭占用内存的程序。");
            });
            Add(r, "JAVA_OOM", @"java\.lang\.OutOfMemoryError|Out of Memory Error|The system is out of physical RAM or swap space|There is insufficient memory for the Java Runtime Environment|Too small maximum heap|Error occurred during initialization of VM\s*\r?\n?\s*Too small", "内存不足（OutOfMemoryError）",
                "游戏/模组需要的堆内存超过当前分配值，或系统可用内存不足（也可能是显存/元空间问题）。",
                "在启动器设置里适当提高最大内存（如 4096 MB），关闭其他占内存的程序，确认使用 64 位 Java；若日志提示 Metaspace/GC overhead 则检查模组或泄漏。", 30);
            Add(r, "JAVA_VM_INIT", @"Error occurred during initialization of VM", "Java 虚拟机初始化失败",
                "JVM 参数、内存设置或 Java 运行库本身有问题；若同时出现 Unrecognized VM option，请优先按该提示处理。",
                "检查附加 JVM 参数与分配内存；重新选择/下载当前版本要求的 Java；避免混用 32/64 位。", 50);

            // ===================== 加载器 / 模组解析 =====================
            Add(r, "LOADER_MISSING_MIXIN", @"ClassNotFoundException: org\.spongepowered\.asm\.launch\.MixinTweaker", "缺少 Mixin 启动组件",
                "Forge/旧版加载器需要的 MixinBootstrap 或相关库缺失，通常是加载器未安装完整。",
                "重新安装对应 Forge/加载器版本，或修复该实例的文件完整性。", 15);
            Add(r, "FORGE_INCOMPLETE", @"Cannot find launch target fmlclient|Invalid paths argument, contained no existing paths|Could not find net/minecraft/client/Minecraft\.class in classloader SecureModuleClassLoader|Failed to find Minecraft resource version", "Forge/NeoForge 安装不完整或补丁未生成",
                "Forge/NeoForge 所需的补丁 jar、fmlcore 或启动目标没有生成/丢失（可能安装失败，或清理游戏文件时被当作未引用文件删除）。",
                "在启动器中重新安装/修复该 Forge/NeoForge 实例；不要手动删除加载器运行所需的补丁 jar，再确认版本 JSON 引用了它们。", 16);
            Add(r, "FORGE_DUPLICATE_ARGS", @"Found multiple arguments for option fml\.forgeVersion|MultipleArgumentsForOptionException|Found multiple arguments for option", "版本 JSON 中存在重复的 Forge 参数",
                "同一个实例里安装了多份 Forge，或版本 JSON 中重复写入了 fml 参数。",
                "删除重复的 Forge 版本文件夹/重建该实例；检查版本 JSON 并移除重复的 --fml.* 参数。", 18);
            Add(r, "OPTIFINE_DUPLICATE_MODULE", @"ResolutionException: Module optifine reads another module named optifine", "OptiFine 被重复安装",
                "同一个实例中同时存在两份 OptiFine（mods 文件夹中的 OptiFine 与自动安装/版本库中的 OptiFine）。",
                "删除重复的一份 OptiFine（只保留与游戏版本、加载器匹配的那一份）后重试。", 18);
            Add(r, "OPTIFINE_INCOMPATIBLE", @"TRANSFORMER/net\.optifine/net\.optifine\.reflect\.Reflector\.<clinit>|SpriteContents\.<init>|RenderSystem\.getBackendDescription|ForgeGui\.renderSelectedItemName|BakedQuad\.<init>|DistanceManager\.(?:<init>|.)*TicketType|Font\.ellipsize|ChunkManager\$ProxyTicketManager\.shouldForceTicks|Invalid Services found OptiFine|Reflector.*Field not found|OptiFine.*not compatible|OptiFine.*not installed|OptiFine.*requires", "OptiFine 与 Forge/NeoForge/模组不兼容",
                "OptiFine 修改了旧版 Minecraft 的渲染/类方法，与当前 Forge/NeoForge 或模组发生冲突；也可能是 OptiFine 版本与游戏版本不匹配。",
                "移除/更新匹配版本的 OptiFine；Forge/NeoForge 上建议改用 Embeddium/Oculus 等兼容优化模组；确认 OptiFine 与 Minecraft、加载器版本对应。", 12);
            Add(r, "MOD_DUPLICATE", @"Found conflicting mods:|Found duplicate mods:|Found a duplicate mod |Duplicate(?:d)? mod\b|mod id.*already|already.*loaded.*mod", "模组冲突或重复安装",
                "检测到冲突或重复的模组（同一 mod id 被多个 jar 提供，或两个模组互相冲突）。",
                "检查日志列出的模组名/路径，删除重复 jar 或只保留冲突模组中的一个版本；更新冲突模组到兼容版本。", 24);
            Add(r, "MOD_DEP_MISSING", @"ModResolutionException: Could not find required mod:|Missing or unsupported mandatory dependencies:|A mod has been requested that doesn't exist|Mod resolution encountered an error|Mod resolution failed|Incompatible mod set!|Incompatible mods found!|requires version.*but found|ModResolutionException: Found conflicting mods", "模组依赖缺失或版本不匹配",
                "某个模组缺少必需的前置，或前置/模组版本与当前 Minecraft、加载器不匹配。",
                "查看日志中 requires / Missing dependency 列出的模组名和版本要求，补全或更新对应前置；确认所有模组都支持当前 Minecraft 与加载器版本。", 22);
            Add(r, "MOD_RESOLUTION_DETAIL", @"Could not find required mod: |requires \{minecraft @|ModResolutionException: Could not resolve valid mod collection", "模组依赖解析失败（详细）",
                "Forge/NeoForge/Fabric/Quilt 的模组解析器拒绝了当前模组集合：通常缺少前置、版本区间不满足，或模组针对了不同的 Minecraft 版本。",
                "按日志中的 mod id、requires 与版本范围逐项补齐/更新模组；先只保留必要模组测试，再逐个恢复。", 23);
            Add(r, "FABRIC_ENTRYPOINT", @"Could not execute entrypoint stage '.*?' due to errors, provided by '(?<id>[^']+)'", "Fabric 模组入口执行失败",
                "某个 Fabric 模组的入口点在启动时抛出异常；常见于模组版本与 Minecraft/Fabric Loader 不兼容，或缺少依赖。",
                "查看该模组 id 后面的 Caused by 堆栈；更新该模组与其前置到兼容版本，必要时先禁用该模组。", 16);
            Add(r, "FORGE_MODCRASH", @"LoaderExceptionModCrash: Caught exception from (?<name>.*?) \((?<id>.*?)\)", "模组在加载阶段崩溃",
                "Forge/NeoForge 的 LoaderExceptionModCrash 指出某个模组初始化/加载时抛出了异常。",
                "查看日志中该模组名后的 Caused by；更新或禁用该模组，确认它的前置版本和加载器版本匹配。", 16);
            Add(r, "FORGE_GAME_ERROR", @"An exception was thrown, the game will display an error screen and halt", "Forge 报告了启动异常",
                "Forge/NeoForge 在启动阶段捕获了异常并准备显示错误画面；具体原因通常在紧随其后的 Caused by 堆栈或本分析的其他命中项中。",
                "查看日志中该行之后的异常与模组名；优先更新/禁用最近添加或更新的模组，确认 Forge/NeoForge 与模组、Java 版本匹配。", 85);
            Add(r, "MOD_INIT_FAILED", @"Failed to create mod instance\. ModID: |Failed to create mod instance|Could not execute entrypoint|Exception loading (?:mod|plugin)", "模组初始化失败",
                "模组创建实例时抛出异常，可能是缺少依赖、配置文件损坏或与当前游戏/加载器版本不兼容。",
                "查看紧随其后的异常堆栈；更新该模组，删除它损坏的配置（config/ 下对应模组）后重试，仍失败则暂时禁用。", 35);
            Add(r, "MIXIN_FAILED", @"MixinApplyError|Mixin prepare failed|Mixin apply failed|Mixin apply for mod (?<id>.*?) failed|injection\.throwables\.|\.mixins\.json\] FAILED during|Critical injection failure|MixinTransformerError", "Mixin 注入失败",
                "Mixin 无法把模组注入到目标类：常见于模组版本不兼容、模组间 Mixin 冲突、OptiFine/Fabric 混合加载器冲突，或加载器版本过旧。",
                "根据日志中的模组 id 或目标类名更新/禁用相关模组；确认所有模组支持同一游戏与加载器版本；不要混装 Forge/Fabric 专用模组。", 20);
            Add(r, "MIXIN_ANNOTATION", @"Mixin.*annotation.*could not be found|Mixin.*annotation.*not found", "Mixin 注解缺失",
                "模组使用的 Mixin/SpongePowered 版本与当前加载器不兼容。",
                "更新该模组到支持当前加载器/Minecraft 的版本，或切换到该模组要求的旧版加载器。", 28);
            Add(r, "MOD_EXTRACTED", @"The directories below appear to be extracted jar files|Extracted mod jars found, loading will NOT continue", "模组被解压成了文件夹",
                "Forge/加载器不接受被解压的模组 jar/folder，常见于用户手动解压或解压工具误操作。",
                "删除解压出的模组文件夹，保留/重新下载原始 .jar 文件放到 mods 目录。", 18);
            Add(r, "MOD_NAME_INVALID", @"Invalid module name: '' is not a Java identifier", "模组文件名包含不支持的字符",
                "Forge 会把每个模组 jar 当作 JPMS 模块；纯中文或特殊符号的文件名生成的模块名为空。",
                "把对应模组 jar 重命名为包含英文字母和数字的文件名（如 sodium-0.6.0.jar），保留 .jar 后缀。", 18);
            Add(r, "TOO_MANY_MODS", @"maximum id range exceeded", "模组过多，超出 ID 限制",
                "旧版 Forge 的方块/物品/生物 ID 范围被过多模组耗尽。",
                "减少模组数量，移除大型内容模组/重复功能模组；或改用允许更大 ID 范围的新版本 Forge/NeoForge。", 25);
            Add(r, "CONFIG_CORRUPT", @"com\.electronwill\.nightconfig\.core\.io\.ParsingException: Not enough data available|Failed loading config file|Cannot invoke.*getConfig.*because.*null|Couldn't parse config", "模组配置文件损坏",
                "某个模组的配置文件为空、截断或格式错误（常见于异常退出/磁盘写入中断，或 NightConfig 的已知问题）。",
                "到 config/ 目录（版本隔离时在实例目录的 config/）删除或备份对应模组的配置/文件夹后让游戏重新生成；不要删除存档。", 32);
            Add(r, "MOD_CRASH_ENTITY", @"Entity Type: (?<type>.*?)[\s\S]{0,500}?Entity's Exact location:", "实体导致的游戏崩溃",
                "崩溃报告指出某个实体在 ticking/加载时抛出了异常，常见于新增实体的模组、生物模组或与实体有关的模组版本不匹配。",
                "先备份存档；更新/移除提供该实体类型的模组，或尝试避开/清理该实体；查看崩溃报告中的 Entity Type 与堆栈定位模组。", 30, true);
            Add(r, "MOD_CRASH_BLOCK", @"Block: (?<type>.*?)[\s\S]{0,500}?Block location:", "方块导致的游戏崩溃",
                "崩溃报告指出某个方块在加载/刻更新时抛出了异常，常见于内容模组或资源包/模组版本不匹配。",
                "先备份存档；更新/移除提供该方块类型的模组，或使用地图编辑器移走问题方块；查看 Block 字段与堆栈定位模组。", 30, true);
            Add(r, "SHADER_COMPILE", @"Shader.*compilation failed|Could not compile (?:vertex|fragment) shader|GLSL.*error|Program link failed", "光影/着色器编译失败",
                "光影包或渲染模组与当前显卡驱动/游戏版本不兼容，或光影包本身损坏。",
                "关闭/更换光影包，更新显卡驱动；确认 Sodium/Iris/OptiFine 等渲染模组版本匹配当前游戏。", 26);
            Add(r, "TEXTURE_MODEL", @"Could not load texture|Unable to load (?:texture|model)|Missing texture|java\.lang\.NullPointerException.*(?:model|texture|render)", "纹理/模型加载失败",
                "资源包、模组或光影的纹理/模型文件损坏、格式不支持，或渲染相关模组不兼容。",
                "禁用最近添加的资源包/光影包；逐个移除最近的渲染类模组；确认资源包版本适用于当前 Minecraft。", 40);
            Add(r, "OPENGL_RESOURCE_PACK", @"1282: Invalid operation|Maybe try a lower resolution (?:resourcepack|texturepack)\?", "OpenGL 渲染错误/资源包分辨率过高",
                "显卡/驱动或模组进行了无效的 OpenGL 调用，或资源包分辨率超过显卡/内存承受范围。",
                "降低资源包分辨率或暂时禁用高清资源包；更新显卡驱动；关闭光影/优化模组后测试。", 22);
            Add(r, "OPENGL_UNSUPPORTED", @"The driver does not appear to support OpenGL|Pixel format not accelerated|Couldn't set pixel format|GLX: Failed to create context|Failed to find service port for display|No OpenGL context|WGL: (?:Failed|The driver)", "显卡驱动不支持 OpenGL 或初始化失败",
                "显卡驱动过旧、不支持所需的 OpenGL 版本，或在远程桌面/虚拟机中缺少硬件加速。",
                "更新显卡驱动（尤其是核显/独显驱动）；确保没有用远程桌面运行；笔记本可尝试在显卡控制面板指定使用独立显卡。", 20);
            Add(r, "GLFW_ERROR", @"GLFW error|Failed to create GL context|Couldn't create GL context|GLFW could not find", "GLFW/窗口图形上下文创建失败",
                "图形驱动或 OpenGL 库初始化失败；常见于驱动损坏、远程桌面、多显卡切换或 LWJGL natives 不完整。",
                "更新显卡驱动；确认没有强制使用不支持的 OpenGL 后端；重新下载该版本以修复 natives；必要时切换显卡运行。", 30);
            Add(r, "RTSS_SODIUM", @"RivaTuner Statistics Server \(RTSS\) is not compatible with Sodium", "RTSS 与 Sodium 不兼容",
                "RTSS（RivaTuner Statistics Server / MSI Afterburner）钩入渲染时与 Sodium 冲突。",
                "关闭或卸载 RTSS / MSI Afterburner 的屏幕显示功能后再启动游戏。", 18);
            Add(r, "SHADERS_MOD_OPTIFINE", @"Shaders Mod detected\. Please remove it|OptiFine has built-in support for shaders", "Shaders Mod 与 OptiFine 重复",
                "旧版 Shaders Mod 与 OptiFine 内置的光影功能冲突。",
                "移除 mods 中的 Shaders Mod，仅使用 OptiFine 内置光影支持；或改用 Iris 等匹配的光影方案。", 18);

            // ===================== 文件 / 下载 / 权限 =====================
            Add(r, "FILE_MISSING", @"java\.io\.FileNotFoundException|java\.nio\.file\.NoSuchFileException|FileNotFoundException", "文件缺失（FileNotFoundException）",
                "游戏/加载器启动所需的文件不存在，可能是下载未完成、版本不完整、清理误删或路径写错。",
                "在版本管理中重新下载/修复该实例；查看日志中的缺失完整路径与文件名，确认 libraries/assets/版本 jar 没有被清理误删。", 50);
            Add(r, "ZIP_CORRUPT", @"java\.util\.zip\.ZipException|error in opening zip file|zip END header not found|Invalid CEN header|Invalid LOC header", "jar/zip 文件损坏或不完整",
                "某个 jar/zip 文件下载不完整、被中断或被其它程序改写，Java 无法打开它。",
                "根据异常里的文件名找到对应 jar（常见于 mods 或 libraries），删除后重新下载；若磁盘空间不足，先释放空间；检查网络稳定性。", 28);
            Add(r, "FILE_CHANGED", @"SecurityException: SHA1 digest error for|signer information does not match signer information of other classes in the same package", "签名校验失败（文件被修改或版本混用）",
                "核心 jar 被手动修改/替换，或同一个包中的类来自不同签名的 jar，常见于修改版 jar、重复库或下载到错误文件。",
                "重新下载/修复原版核心 jar 和加载器库；删除来源不明或被修改的 jar；不要混用不同版本的库。", 22);
            Add(r, "FILE_EXISTS", @"java\.nio\.file\.FileAlreadyExistsException", "目标文件已存在",
                "某个模组/程序想要创建的文件已经存在，可能是重复安装或上次失败的残留。",
                "根据日志里的文件路径备份后删除或重命名该文件，再重试；不要在游戏运行时修改。", 35);
            Add(r, "NATIVE_MISSING", @"UnsatisfiedLinkError: Failed to locate library|UnsatisfiedLinkError.*(?:lwjgl|glfw|openal)|Can't load library:", "本地运行库（natives）缺失或架构不匹配",
                "LWJGL/OpenAL/GLFW 等本地库无法加载，可能是 natives 没有解压、Java 位数与 natives 不匹配，或被杀毒软件隔离。",
                "确认使用与该实例匹配的 64 位/32 位 Java；重新下载/修复版本以重新解压 natives；检查杀毒软件是否隔离了 DLL。", 24);
            Add(r, "CREATE_PROCESS_FAILED", @"CreateProcess error=2|The system cannot find the file specified|Cannot run program", "找不到 Java 可执行文件或子进程启动失败",
                "启动器指定的 Java 路径不存在、被移动/删除，或子进程可执行文件无法找到。",
                "在启动器设置中重新选择有效的 javaw.exe；让它自动下载/选择对应 Java 版本；检查引用的路径是否存在。", 20);
            Add(r, "ACCESS_DENIED", @"CreateProcess error=5|Access is denied|Permission denied|拒绝访问|UnauthorizedAccessException|CreateProcess error=740", "权限不足或被安全软件拦截",
                "启动器无法访问/执行文件，可能是文件被占用、权限不足、杀毒软件拦截，或需要管理员权限。",
                "关闭占用文件的程序/杀毒软件拦截并重试；把游戏和 Java 目录放在可写位置；必要时以管理员身份运行启动器；不要强行在运行中删除文件。", 30);
            Add(r, "INVALID_EXE", @"The specified executable is not a valid application|not a valid Win32 application|CreateProcess error=193|CreateProcess error=216", "Java 可执行文件无效或架构不匹配",
                "指定的 Java 路径不是有效的可执行文件，或 32/64 位架构与系统不匹配。",
                "重新选择/下载对应架构的 Java（现代 Minecraft 用 64 位），确认 javaw.exe 完整存在。", 20);
            Add(r, "SSL_HANDSHAKE", @"SSLHandshakeException|SSLPeerUnverifiedException|certificate verify failed|certificate has expired|PKIX path building failed|The underlying connection was closed", "SSL/TLS 证书握手失败",
                "系统时间错误、代理/VPN 拦截、证书链缺失或镜像源证书异常。",
                "校准系统日期时间；暂时关闭代理/VPN；检查证书和网络环境；切换官方源/镜像源后重试下载。", 24);

            // ===================== 网络 =====================
            Add(r, "NETWORK_DNS", @"UnknownHostException|NameResolutionFailure|The remote name could not be resolved|No address associated with hostname", "域名解析失败（DNS）",
                "无法解析服务器域名，可能是网络断开、DNS 设置异常、hosts 文件或代理/VPN 问题。",
                "检查网络连接；暂时关闭 VPN/代理；检查 hosts 文件与 DNS；可尝试更换 DNS 或切换下载源。", 24);
            Add(r, "NETWORK_TIMEOUT", @"SocketTimeoutException|ConnectException|Connection timed out|Read timed out|Connection reset|Network is unreachable|Connection refused", "网络连接失败或超时",
                "下载/登录请求连接失败或超时，可能是目标服务器不可达、代理设置错误、网络不稳定或防火墙拦截。",
                "检查网络与代理；切换官方源/镜像源；稍后重试；确保防火墙允许启动器与 Java 访问网络。", 26);

            // ===================== 其它游戏崩溃 =====================
            Add(r, "CORE_REINSTALL", @"Maybe you need to reinstall|Perhaps try a fresh install", "游戏核心文件损坏或版本不完整",
                "Minecraft 核心 jar/资源或加载器文件可能已损坏、下载不完整。",
                "在版本管理里重新下载/修复该实例，不要只替换单个 jar；先备份存档与模组。", 35);
            Add(r, "DEBUG_CRASH", @"Manually triggered debug crash", "手动触发的调试崩溃",
                "这是通过游戏内调试快捷键（如 F3+C）手动触发的调试崩溃，不是真正的故障。",
                "正常关闭游戏后重新启动即可；不需要修复文件。", 15);
            Add(r, "JAVA_MODULE_EXCEPTION", @"java\.lang\.IllegalArgumentException: .*outside of image bounds|java\.lang\.IllegalAccessError|java\.lang\.IncompatibleClassChangeError|java\.lang\.NoSuchFieldError", "模组/渲染组件版本不兼容",
                "某个模组、优化模组、光影或加载器与其他组件版本不匹配，导致类结构/反射调用失败。",
                "查看异常里的类名判断相关模组；更新到支持当前 Minecraft 和加载器的版本；近期添加/更新的模组逐个禁用排查（OptiFine 常常是原因）。", 48);
            Add(r, "QUILT_FILESYSTEM", @"QuiltZipPath.*toFile|Only the default FileSystem supports 'Path\.toFile\(\)'|UnsupportedOperationException:.*Path\.toFile", "Quilt 文件系统兼容性问题",
                "某个模组把 Quilt 的虚拟文件路径当成普通文件路径调用 toFile()，而 Quilt 加载器不支持这种用法。",
                "更新该模组到支持 Quilt 的版本；查看异常堆栈中的 at 模组类名；如果模组只支持 Fabric，请暂时禁用或改用 Fabric 实例。", 20);
            Add(r, "FORGE_CORE_MISSING", @"Class not present.*net\.minecraftforge|Class not present.*net\.minecraft|Class not present", "Forge 核心类缺失或加载器不完整",
                "Forge 运行所需的核心类 missing，可能是 Forge 安装不完整、版本不匹配，或清理时误删了运行库。",
                "在版本管理中重新安装/修复对应 Forge 版本；确认没有混用其它版本的 Forge 核心库。", 40);
            Add(r, "JAVA_NOT_FOUND", @"No suitable Java installation found|We were unable to find a valid version of Java", "系统未检测到有效的 Java 运行时",
                "当前实例要求的 Java 主版本没有安装，或启动器没有找到可用的 Java。",
                "在启动器设置中选择/下载与实例匹配的 Java（旧版用 Java 8，1.17–1.20.4 常用 Java 17，1.20.5+ 常用 Java 21），再重试。", 20);
            Add(r, "NEOFORGE_VERSION", @"NeoForge.*not compatible with this Minecraft version|NeoForge.*not compatible", "NeoForge 版本与 Minecraft 版本不兼容",
                "安装的 NeoForge 版本不是为当前 Minecraft 版本构建的。",
                "重新选择与当前 Minecraft 版本匹配的 NeoForge 版本（不同 Minecraft 版本对应的 NeoForge 大版本不同）。", 22);
            Add(r, "INSTALL_PROFILE_MISSING", @"Install profile not found", "加载器安装配置缺失",
                "安装/修复 Forge、NeoForge 时找不到 install_profile.json，可能是安装包或缓存文件不完整。",
                "重新下载对应加载器的安装包后再安装；检查网络与缓存目录，必要时清理旧缓存重试。", 40);

            Add(r, "LABYMOD_MISSING_VANILLA", @"GameProvider\$DefaultGameProvider|Cannot invoke ""java\.nio\.file\.Path\.getFileSystem\(\)"" because ""path"" is null|DefaultLabyModLoader\.loadAddons|ReflectLabyModLoader\.invokeLoadAddons", "LabyMod 缺少原版客户端 jar 或加载器依赖",
                "LabyMod 的 GameProvider 找不到原版 Minecraft 客户端 jar，常见于加载器隔离安装后原版 jar 被清理，或 LabyMod 依赖不完整。",
                "更新启动器后重新启动 LabyMod，让启动器自动补全原版客户端 jar 到 libraries/net/minecraft/client 缓存；若仍失败，请在版本管理中补全文件或重新安装 LabyMod。", 30);

            return r;
        }

        public static LaunchErrorAnalysis Analyze(string logText, int exitCode)
        {
            return AnalyzeInternal(logText, exitCode, new List<string>(), null);
        }

        /// <summary>收集启动期间捕获的 stdout/stderr、游戏 logs/latest.log 和最新 crash-report 后分析。</summary>
        public static LaunchErrorAnalysis AnalyzeLaunch(string rawLog, int exitCode,
            string gameDir, DateTime launchStartedUtc)
        {
            var sb = new StringBuilder();
            var files = new List<string>();

            if (!string.IsNullOrEmpty(rawLog))
            {
                sb.AppendLine(rawLog);
            }

            try
            {
                if (!string.IsNullOrEmpty(gameDir))
                {
                    string latest = Path.Combine(gameDir, "logs", "latest.log");
                    if (File.Exists(latest) &&
                        File.GetLastWriteTimeUtc(latest) >= launchStartedUtc.ToUniversalTime().AddSeconds(-10))
                    {
                        try
                        {
                            sb.AppendLine();
                            sb.AppendLine("========== logs/latest.log ==========");
                            sb.AppendLine(File.ReadAllText(latest, Encoding.UTF8));
                            files.Add(latest);
                        }
                        catch (Exception __jclEx) {
                            global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/LaunchErrorAnalyzer.cs:429");
 }
                    }

                    string crashDir = Path.Combine(gameDir, "crash-reports");
                    if (Directory.Exists(crashDir))
                    {
                        var candidates = Directory.GetFiles(crashDir, "*.txt")
                            .OrderByDescending(f => File.GetLastWriteTimeUtc(f)).ToList();
                        string crash = candidates.FirstOrDefault();
                        if (!string.IsNullOrEmpty(crash))
                        {
                            DateTime modified = File.GetLastWriteTimeUtc(crash);
                            if (modified >= launchStartedUtc.ToUniversalTime().AddSeconds(-10))
                            {
                                try
                                {
                                    sb.AppendLine();
                                    sb.AppendLine("========== crash-reports/" + Path.GetFileName(crash) + " ==========");
                                    sb.AppendLine(File.ReadAllText(crash, Encoding.UTF8));
                                    files.Add(crash);
                                }
                                catch (Exception __jclEx) {
                                    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/LaunchErrorAnalyzer.cs:450");
 }
                            }
                        }
                    }
                }
            }
            catch (Exception __jclEx) {
                global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/LaunchErrorAnalyzer.cs:456");
 }

            return AnalyzeInternal(sb.ToString(), exitCode, files, HasAnyMods(gameDir));
        }

        private static bool? HasAnyMods(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return null;
            try
            {
                var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                dirs.Add(Path.Combine(gameDir, "mods"));
                try { dirs.Add(Path.Combine(App.Config.GameDir, "mods")); } catch { }
                foreach (string dir in dirs)
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (string f in Directory.GetFiles(dir, "*.jar"))
                        return true;
                }
                return false;
            }
            catch { return null; }
        }

        private static bool IsModRelatedFinding(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (id.StartsWith("MOD_", StringComparison.OrdinalIgnoreCase)) return true;
            return id.Equals("FABRIC_ENTRYPOINT", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("FORGE_MODCRASH", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("MIXIN_FAILED", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("SHADERS_MOD_OPTIFINE", StringComparison.OrdinalIgnoreCase);
        }

        private static LaunchErrorAnalysis AnalyzeInternal(string logText, int exitCode, List<string> files,
            bool? hasMods)
        {
            var result = new LaunchErrorAnalysis
            {
                ExitCode = exitCode,
                Findings = new List<LaunchErrorFinding>(),
                EvidenceFiles = files ?? new List<string>()
            };

            if (string.IsNullOrEmpty(logText))
            {
                result.Findings.Add(Finding("没有可用的启动日志",
                    "启动进程异常退出，但没有捕获到日志输出，也没有找到 logs/latest.log 或崩溃报告。",
                    "确认日志文件没有被清理；以管理员身份运行启动器并再次启动，查看任务管理器中的 Java 是否被安全软件拦截；仍失败时检查 Java 是否完整。"));
            }
            else
            {
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var rule in Rules)
                {
                    Match m;
                    try { m = rule.Pattern.Match(logText); }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/LaunchErrorAnalyzer.cs:484");
 continue; }
                    if (!m.Success) continue;
                    if (hasMods == false && IsModRelatedFinding(rule.Id)) continue;
                    if (!ids.Add(rule.Id)) continue;
                    LaunchErrorFinding f;
                    try { f = rule.Build(m, logText); }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/LaunchErrorAnalyzer.cs:489");
 continue; }
                    if (f == null || titles.Contains(f.Title ?? "")) continue;
                    titles.Add(f.Title ?? "");
                    result.Findings.Add(f);
                }

                result.Findings = result.Findings.OrderBy(f => f.Priority).Take(8).ToList();

                if (result.Findings.Count == 0)
                {
                    result.Findings.Add(Finding("未匹配到已知错误特征",
                        "启动进程失败或异常退出，但日志没有命中当前错误规则库。",
                        "请查看日志末尾的异常堆栈（Caused by / at 行）；确认 Java 版本、游戏版本、加载器、模组与资源包版本相互匹配；若开启了版本隔离，确认模组放对了目录。"));
                }
            }

            var text = new StringBuilder();
            text.AppendLine("启动报错分析");
            text.AppendLine("退出码：" + exitCode);
            if (result.EvidenceFiles.Count > 0)
                text.AppendLine("已检查：" + string.Join("；", result.EvidenceFiles.Select(Path.GetFileName).ToArray()));
            text.AppendLine();

            int n = 0;
            foreach (var f in result.Findings)
            {
                n++;
                text.AppendLine("【" + n + "】" + (f.Title ?? ""));
                if (!string.IsNullOrEmpty(f.Detail)) text.AppendLine("可能原因：" + f.Detail);
                if (!string.IsNullOrEmpty(f.Fix)) text.AppendLine("处理建议：" + f.Fix);
                if (!string.IsNullOrEmpty(f.Evidence)) text.AppendLine("命中日志：" + f.Evidence);
                text.AppendLine();
            }

            if (!string.IsNullOrEmpty(logText))
            {
                text.AppendLine("—— 日志末尾（供复制/进一步排查）——");
                var lines = logText.Replace("\r", "").Split('\n');
                int start = Math.Max(0, lines.Length - 24);
                for (int i = start; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.Length > 500) line = line.Substring(0, 500) + "...";
                    text.AppendLine(line);
                }
            }

            result.ReportText = text.ToString();
            return result;
        }
    }
}
