# Java版皮肤注入agent（1.0.2）

这是一个按“单 JAR、`-javaagent`、authlib 注入、独立 UDP/TCP 同步”纲领写出的**逻辑原型**。
目标是把主要边界和调用链跑通、让可独立验证的部分真正通过测试；**不是可直接分发的成品**。
目前没有启动真实 Minecraft 客户端验证渲染效果，也没有实现刷新已渲染实体的游戏内调用。

## 快速开始

环境：Windows PowerShell；JDK 8 或更高版本（构建脚本优先使用 `SKINAGENT_JDK`、`D:\Program\Java JDK\8`、`JAVA_HOME`、PATH 中的 JDK）。

```powershell
cd "D:\WindowsApp\DSH\Data\Jerry Craft Launcher代码维护\JESkinAgent"

powershell -ExecutionPolicy Bypass -File .\scripts\build.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\test.ps1
```

构建产物：`dist\skin-agent.jar`（约 220 KB，已内嵌 ASM 9.9 的 `org.objectweb.asm` 类，不依赖游戏里的 ASM / Gson / Guava）。

仓库根目录的 `latest.json` 是启动器自动更新清单，字段为 `version`、`notes`、`url`、`sha256`、`size`。启动器从 `JESkinAgent` 分支的清单读取版本，下载 `dist\skin-agent.jar` 并校验大小和 SHA-256。**重新构建 JAR 后必须同步更新 `latest.json` 的 `version`、`sha256` 和 `size`，并与 JAR 一起提交。**

Agent JAR 也可以作为普通主 JAR 启动查询内部版本（不启动 HTTP、同步或字节码转换）：

```powershell
java -jar .\dist\skin-agent.jar -version
```

标准输出只包含当前内部版本号，例如 `1.0.2`，便于启动器检查更新；`--version` 等价。其他参数会在 stderr 输出用法并返回退出码 2。版本号唯一来源是 `AgentVersion.VERSION`；构建脚本从该文件读取版本写入清单的 `Implementation-Version`，并把 `Main-Class` 写为 `AgentMain`。

**启动器 JVM 参数：第 1 个位置参数是必传的 `.JCLSkinAgent` 缓存目录，第 2 个可选皮肤 PNG，第 3 个可选披风 PNG。** Agent JAR 路径之后的语法：

```text
"-javaagent:<项目目录>\dist\skin-agent.jar=<.JCLSkinAgent绝对路径>[|<皮肤PNG绝对路径>[|<披风PNG绝对路径>]]"
```

- **第 1 个参数必传**：`=<.JCLSkinAgent绝对路径>`；不再自动推导或回退默认缓存。该目录是隐藏临时缓存，正常退出时会清理其中的皮肤、披风、catalog 等临时内容，但**保留 `mappings` 映射表目录**。只传这一个参数（不传皮肤/披风）时不导入本地资产。只有明确离线 legacy 会话才启动本地 HTTP、LAN 同步和纹理注入；正版/在线或无法确认的会话完全禁用所有本地纹理功能，保留官方皮肤。
- **第 2 个参数（可选）**：皮肤 PNG 路径；**第 3 个参数（可选）**：披风 PNG 路径，都可留空。例如只传披风：`=<.JCLSkinAgent>||<披风PNG>`。分隔符用 `|` 或 `;` 均可。只有明确离线 legacy 会话才会从 `--username` 自动取用户名并导入内容寻址目录（覆盖该用户名之前的对应映射）；正版会话即使传入文件参数也会忽略。
- 本工作区自带示例皮肤（`skins\steve-classic.png` 经典 Steve；`alex-slim.png` 为 Slim）。例如只传皮肤时：

```text
"-javaagent:<项目目录>\dist\skin-agent.jar=<.JCLSkinAgent绝对路径>|<皮肤PNG绝对路径>"
```

**不需要 `--user` 参数，也不需要先运行 SkinTool**。披风路径只负责导入 cape 资产；authlib 载荷已支持 CAPE。

两个实例请各传自己的 `.JCLSkinAgent`（例如分别位于各自 `.minecraft\versions\<版本id>\.JCLSkinAgent`）；不同缓存的实例互相隔离，只能靠 UDP/TCP 同步。

> **映射表会自动按原版版本号下载，并跨启动保留**：映射表固定放在 `<第一个位置参数>\mappings\<原版Minecraft版本>.txt`（即 `<cacheDir>\mappings\<原版Minecraft版本>.txt`）。例如两个 Forge 实例 `1.21.11-61.2.6`、`1.21.11-61.2.5` 都只认 `mappings\1.21.11.txt`。启动时文件缺失会从 **Mojang 官方版本清单**自动下载对应原版的 `client_mappings`，校验官方声明的大小和 SHA-1 后直接保存为 `<原版版本号>.txt`；已存在则不重复下载。`client.txt` 和其他版本号的文件仍不会被读取，避免不同游戏版本误用同一份映射。正常退出只删除临时皮肤数据，**`mappings` 目录保留到下一次启动**；除非手动删除该目录，否则相同原版版本不会再次下载。

Agent 会把启动、皮肤绑定、同步启动/失败、拉取结果同时写入每个进程独立的日志：`<versionDir>\logs\skin-agent-<pid>.log`（与游戏日志同目录，不随临时缓存删除）。使用 `javaw.exe` 启动、控制台看不到 stderr 的启动器（例如旧版 Jerry Craft Launcher）也可以直接查这个文件。

也可以继续用 `SkinTool` 手动查看/导入目录（不需要 Minecraft）：

```powershell
# 调试查看工具：--cache 为必填；位置参数启动不需要这一步
java -cp .\dist\skin-agent.jar com.jerrycraft.skinagent.tools.SkinTool import `
  --cache .\test-cache --user Steve --file .\Steve.png

java -cp .\dist\skin-agent.jar com.jerrycraft.skinagent.tools.SkinTool list `
  --cache .\test-cache
```

旧的调试形式（`key=value` 分号/逗号分隔、`-Dskinagent.<key>=...`）仍保留用于排查，不是启动器日常用法：

```text
-javaagent:...\skin-agent.jar=cacheDir=D:\skin-cache;sync=true;httpPort=0
```

旧的调试模式也可以用 `-Dskinagent.cacheDir=D:\skin-cache` 指定缓存目录（这种模式退出时不删除）；**位置参数始终优先**：如果同时又传了位置参数，缓存路径、皮肤和披风均以位置参数为准，且缓存仍按临时目录处理（退出清理临时数据、保留 `mappings`）。

本仓库本身不包含 C# 启动器源码；Jerry Craft Launcher 的离线皮肤工作副本会强制注入该 Agent，并按 `latest.json` 检查/下载 JAR。`fabric.systemLibraries` 的部署细节只记录在设计中。

## 目录结构

```text
lib\asm-9.9.jar                  唯一的第三方运行时依赖（BSD 许可），打包时并入单 JAR
dist\skin-agent.jar              已构建的原型 JAR（MANIFEST 含 Premain-Class）
skins\steve-classic.png          示例 Classic 皮肤；alex-slim.png 为示例 Slim 皮肤（64x64，调色板 PNG）
scripts\build.ps1                JDK 8 兼容构建 + 测试编译 + 单 JAR 打包
scripts\test.ps1                 调用 build.ps1 后运行零依赖测试入口
src\main\java\com\jerrycraft\skinagent\
  agent\        premain、配置、全局上下文（SkinAgent / AgentConfig / AgentContext）
  version\      启动参数、classpath、原版版本号探测、26.1+ 去混淆判断
  mapping\      按原版版本号定位映射表、ProGuard 双向解析、映射解析器（含缺失/去混淆模式）
  skin\         内容寻址目录、SHA-256、纯字节 PNG 解码、64x64/64x32 模型检测
  http\         127.0.0.1 随机端口、哈希命名 URL 的极小 HTTP 服务
  hook\         AuthlibHooks：所有注入/签名相关静态回调（纯反射，不编译期依赖 authlib）
  transform\    ASM 字节码转换器：入口注入、getPackedTextures 合成返回、SIGNED 出口钩子、白名单放行
  sync\         UDP presence / 单播摘要、TCP 资产服务端与拉取端、对端注册表
  refresh\      RefreshPlanner：只用可读名给出刷新计划（不执行游戏内刷新）
  tools\        SkinTool：导入/查看缓存目录的手动工具
  util\         MiniJson（无 Gson 依赖）、极简日志
src\test\java\
  com\jerrycraft\skinagent\tests\   零依赖测试与真实 authlib 的手动冒烟程序
  com\mojang\authlib\...           按旧/新 authlib 公共 API 写的测试替身（只存在于测试类路径）
```

## 已实现的逻辑流

### 1. premain：版本探测 → 正版门禁 → 映射自动下载/加载（跨启动持久化）→ 仅离线启动 HTTP/变换器/同步

入口：`SkinAgent.premain`。任何初始化异常只告警，不阻止游戏启动。

- **版本探测**（`VersionProbe`）：读取 `--version`、`--assetIndex`、`--gameDir`，以及运行时参数/`sun.java.command`；
  如果缺少 `--version`，按 classpath 中 `versions/<id>/...` 的路径反推版本目录。
  测试里还可以用 `-Dskinagent.version=...` 覆盖。版本目录用于识别版本与日志位置，**不再从版本目录读取 `client.txt`**。
- **原版版本号解析**（`VanillaVersion`）：版本 JSON 优先使用 `inheritsFrom`、`minecraftVersion`、`clientVersion`、`net.minecraft:client/server` 库版本和 `id`；合并后的 Forge JSON 没有 `inheritsFrom` 时，从实例 ID 提取原版版本，例如 `1.21.11-61.2.6` → `1.21.11`。Fabric/Quilt 的 `fabric-loader-0.16.14-1.21.11` 也能剥离加载器段得到 `1.21.11`；预发布/快照后缀会保留。无法可靠确定原版版本时不猜版本，直接跳过映射。
- **位置参数缓存/皮肤/披风绑定**：`-javaagent:...skin-agent.jar=<.JCLSkinAgent目录>[|<皮肤PNG>[|<披风PNG>]]`。**第 1 个缓存目录必传**（`cacheDir` 不再从版本目录自动推导；缺失第一个参数会让 Agent 启动失败并告警，游戏继续但 Agent 不生效）；第 2 个皮肤、第 3 个披风可选且可为空槽。用 `;` 或 `|` 分隔，例如只传缓存 `=<.JCLSkinAgent>`、只传披风 `=<.JCLSkinAgent>||<披风PNG>`。只有明确离线 legacy 会话才会从 `--username` 取游戏用户名并导入内容寻址目录；正版会话的文件参数会被明确忽略。
  Windows 上 HotSpot 可能把 agent options 解码错甚至截断（非 ASCII 路径、多位置参数合计较长时都实测出现）；Agent 始终优先从 `RuntimeMXBean.getInputArguments()` 中自己的 `-javaagent` 原始完整参数串恢复后再解析
  （实测 JDK 8 / 21 下含中文与空格的皮肤/缓存路径均可用）。
- **去混淆判断**（`DeobfuscationPolicy`）：唯一的阈值是 `26.1+`；去混淆版本直接使用可读名，**不加载任何映射**。
- **映射加载与注入类推断**（在任何 HTTP / 变换器 / 同步启动之前）：
  - 固定子目录为 **`<cacheDir>\mappings`**；唯一文件名是 **`<原版Minecraft版本>.txt`**（`cacheDir` 就是必传的第一个位置参数）。例如 Forge `1.21.11-61.2.6` 只匹配 `mappings\1.21.11.txt`。**不会扫描其他映射文件**：`client.txt`、其他版本的 `<版本号>.txt`、旧 `.map`/`.proguard` 等都不再作为回退。
  - **自动下载**：混淆版本缺少当前版本的映射表时，默认从 Mojang 官方 `version_manifest_v2.json` 查找该原版版本，再读取对应版本 JSON 的 `downloads.client_mappings`，下载并用官方 `size`、`sha1` 校验。下载先写入同目录的临时 `.download` 文件，校验通过后才原子重命名为 `<原版版本号>.txt`；失败、截断或摘要不符会删除临时文件，不会留下伪映射表。已有正确的版本化文件时直接加载，不发起下载请求。
  - **下载进度**：进度同时输出到 stderr 和 Agent 日志文件，格式为 `Downloading mapping: 43.0% (5,064,704 / 11,779,287 bytes)`。开始时立即输出 0%，传输期间由独立计时线程**每秒输出一行**（已下载 / 总字节数及百分比；即使暂时没有新数据也会输出当前进度），下载完成或失败时立即停止该线程，成功完成时明确输出 100%。
  - 官方来源与超时：默认清单为 `https://piston-meta.mojang.com/mc/game/version_manifest_v2.json`；连接超时 15 秒、读取超时 60 秒。可通过调试属性 `-Dskinagent.downloadMappings=false` 关闭自动下载，或用 `-Dskinagent.mappingManifestUrl=...` 更换清单地址（自定义地址必须是 http/https，映射本身仍校验版本 JSON 声明的大小与 SHA-1）。
  - 26.1+：identity 模式，直接使用可读类名，不加载映射表（即使存在 `mappings\26.2.txt` 这样的文件也跳过）。
  - 混淆版本：`ProguardMapping` 解析出可读↔混淆的类、字段、方法双向索引；随后立即用 `RefreshPlanner` 推断刷新注入目标类（`PlayerInfo`、`Player` 可读名候选 → 运行时混淆名），并把 `可读名 -> 混淆名` 写入日志 `MC refresh injection targets inferred: ...`。
  - 映射表在自动下载关闭、下载失败（网络/清单/版本不存在/校验失败）、解析失败或没有任何类条目时：`AUTH_LIB_ONLY`，只保留 authlib 皮肤注入；启动日志会打印期望路径、下载失败原因或关闭状态并告警。如果只存在未带版本号的 `client.txt`，启动日志还会明确提示它被忽略，绝不会改用它。
- **HTTP**（`LocalSkinHttpServer`）：只绑定 `127.0.0.1` 的随机端口，且仅明确离线会话启动。自写极简 HTTP/1.1（只接受 GET/HEAD），线程全部是守护线程。
  - `http://127.0.0.1:<port>/skin/<sha256>.png`
  - `http://127.0.0.1:<port>/cape/<sha256>.png`
  - `Cache-Control: ... immutable`、ETag=hash；内容变化 → 新 hash → 新 URL。
- 仅明确离线会话启动 LAN 同步（见第 4 节）；LabyMod 只做基础 authlib 注入，不启动同步。正版/在线或无法确认的会话不启动同步。
- **隐藏临时缓存（第一参数）**：`cacheDir` 由启动器作为第一个位置参数传入（通常为 `<versionDir>\.JCLSkinAgent`）。在 premain 阶段创建并设置 Windows `dos:hidden`。JVM 正常退出时，shutdown hook 删除皮肤/披风 blob、`catalog.properties` 和其他临时内容；**`mappings` 目录不删除**。若缓存中从未存在 `mappings` 目录，则整个 `.JCLSkinAgent` 仍会被递归删除。`%USERPROFILE%\.jerrycraft-skin-agent` 不再使用。版本目录识别支持 `--gameDir` 直接指向 `...\.minecraft\versions\<id>`、`--gameDir` 指向 `.minecraft` 后拼接 `versions\<id>`，以及 classpath 的 `versions/<id>/...`。
- **跨进程共享缓存刷新（仅同一版本目录）**：如果同一版本目录同时开多个实例（它们共用一个 `.JCLSkinAgent`），`SkinCatalog` 会在查询/生成摘要/写入前检查 `catalog.properties` 的修改时间和大小，若另一个实例后写了新用户名映射则按条目合并读入；不同版本目录的实验实例不复用缓存，完全走网络同步。
- **IPv4 多播网卡选择**：自动选用出站路由对应的 IPv4 网卡（失败时枚举可用 IPv4 多播网卡），显式绑定 `0.0.0.0:<discoveryPort>` 并 `joinGroup(group, networkInterface)`。修复 `-Djava.net.preferIPv6Addresses=system`（旧版 Jerry Craft Launcher 会传）在 JDK 21 下 `MulticastSocket.joinGroup(InetAddress)` 抛 `Network interface not configured for IPv4` 导致房主端同步根本没启动的问题。

**正版账号硬门禁（`LocalSkinPolicy`，fail-closed）**：

- 只有 `--userType` 缺省、为空或为 `legacy`，并且 `--accessToken` / `--session` 缺省、为空或等于 `0` 时，才判定为“明确离线 legacy 会话”。`msa`、`mojang`、任何未知 userType，或任何真实的非占位会话令牌，都会被判定为在线/无法确认。
- 在线/无法确认的会话：不绑定皮肤/披风参数、不导入任何本地文件、不启动本地 HTTP、不启动 LAN 同步；`AuthlibTransformer` 不安装任何纹理 hook（旧/新世代 lookup、getPackedTextures、unpackTextures、域名白名单、签名放宽都不安装）；`AuthlibHooks` 在运行时还会再次检查 `AgentContext.localSkinEnabled()`，所有入口保持原版行为。
- 正版资料的官方 textures 属性原样保留，Agent 不写入、不替换、不伪造 `GameProfile` 属性。启动器侧本来就对 Microsoft 角色不传文件，但 Agent 不依赖这一点：即使手动传入文件参数，或共享缓存中已有离线会话留下的本地资产，正版会话也不会渲染。

默认配置（`AgentConfig`）：

| key | 默认值 | 说明 |
|---|---|---|
| `cacheDir` | 无默认，**第一个位置参数必传** | 位置参数提供的缓存目录隐藏；退出清理临时数据、保留 `mappings`；只有 `-Dskinagent.cacheDir=...` / 旧 `cacheDir=...` 是全部保留的调试持久覆盖 |
| `sync` | `true` | 是否启动独立 LAN 同步 |
| `group` | `239.255.77.77` | UDP 多播组 |
| `discoveryPort` | `47831` | presence 多播端口；摘要走单独的临时单播端口 |
| `httpPort` / `tcpPort` | `0` | 0 = 随机端口 |
| `presenceIntervalMs` | `3000` | presence 广播周期 |
| `digestIntervalMs` | `4000` | 摘要推送周期 |
| `peerTimeoutMs` | `15000` | 对端失联时间 |
| `downloadMappings` | `true` | 当前原版版本的映射表缺失时，自动从 Mojang 官方清单下载 `client_mappings` |
| `mappingManifestUrl` | `https://piston-meta.mojang.com/mc/game/version_manifest_v2.json` | 自动下载使用的版本清单；可改为 http/https 调试地址 |
| `offlineSocialFix` | `auto` | 仅 MC 1.16.4/1.16.5：离线会话的多人/Realms/聊天权限修复；`auto` 自动识别离线令牌，`force` 对这两个版本强制启用，`off` 关闭。也可用 `-Dskinagent.offlineSocialFix=...` |
| `offlineLanAuthFix` | `true` | 仅 MC 1.12.2 的明确离线客户端会话：跳过 `joinServer` 网络请求并让 `hasJoinedServer` 立即返回未验证结果以走原版 LAN 回退；不影响在线会话和专用服务器。可用 `-Dskinagent.offlineLanAuthFix=false` 关闭 |
| `skinagent.debug=true` | 关 | 打开调试日志 |

### 2. Authlib 注入（`AuthlibTransformer` + `AuthlibHooks`）

注入点全部在**未混淆的 authlib** 中。皮肤纹理钩子按“方法名 + 描述符”匹配，从不按 MC 版本号分支；按版本白名单额外启用的离线兼容项为 1.16.4/1.16.5 的离线社交权限修复和 1.12.2 的离线 LAN 验证快速回退，见下文。

**正版门禁优先于下列所有纹理逻辑**：正版/在线或无法确认的会话既不安装这些纹理 hook，运行时上下文也会拒绝注入与本地 URL 放行；官方外部纹理始终走 authlib 原逻辑。

**旧世代**（`Map getTextures(GameProfile, boolean)`，实测于 authlib 1.5.25 / 2.1.28 / 3.11.49 / 4.0.43）：

1. 入口调用 `AuthlibHooks.onTexturesLookup(GameProfile)`；
2. 读取 `GameProfile` 的 `textures` 属性集合（反射兼容 `getProperties()` 和记录式 `properties()`）；
3. 已有**合法外部** textures（能解码、至少有一条非空 URL 且域名不是本 Agent 的 loopback 地址）→ 原样返回，绝不覆盖在线玩家；
4. 没有合法外部 textures（空或无效）→ 生成 Base64 JSON 属性并写入（旧版 `PropertyMap` 可变）。
   若已有的是本 Agent 的旧 URL → 视为可替换的本地上传属性。
5. **1.19–1.20.2 的旧世代签名校验**（authlib 3.5.41–5.0.47）：这些版本通过 `getTextures(profile, true)` 调用 `getSecurePropertyValue(Property)`，要求 `textures` 属性带 Mojang 签名，否则日志报 `Signature is missing from Property textures` 并丢弃皮肤。转换器在该 getter 入口接入检查：只有“**确认无签名** + payload 中所有纹理 URL 都是本进程 127.0.0.1 HTTP 资产 URL”的属性才直接返回值；已有签名或包含外部 URL 的属性仍走原版验签。这样不伪造签名，也不放宽在线/外部纹理的安全检查。
6. **1.16.5/authlib 2.1.28 的内联 payload 签名校验**：2.1.28 在 `getTextures(profile, true)` 方法体内直接检查 `Property.hasSignature()`，失败时日志报 `Signature is missing from textures payload`。因此旧世代 `getTextures` 入口在注入/检查本地属性后，若首个 `textures` 属性确认无签名且全部指向本进程 loopback 资产，就把该次调用的 `requireSecure` 参数设为 `false`；原方法后续仍执行域名白名单检查。外部未签名属性不会触发该放宽，仍走原有签名拒绝逻辑。
7. **1.16.5 房主本地属性转发到客机**：1.16.5 的 LAN 登录资料可能把房主已被 Agent 注入的、无签名的 `textures` 属性发给客机，里面的 URL 指向房主自己的随机的 `127.0.0.1:<port>`，在客机不可用。客机做属性分类时，会识别“**无签名 + 任何 Agent 生成的 `127.0.0.1:<port>/skin|cape/<sha256>.png` 形态**”的属性为可替换本地属性，用客机自己已同步的资产 URL 重写；已有签名的属性或任何外部 URL 仍视为外部纹理，绝不覆盖。

**新世代**（`getPackedTextures(GameProfile)` / `unpackTextures(Property)`，实测于 authlib 6.0.54 / 9.0.75 / 10.0.77）：

1. 入口不再修改 `GameProfile`，而是先调用 `AuthlibHooks.packedTexturesFallback(profile)`；
2. 有合法外部 textures → 返回 `null`，执行原方法；
3. 已有我们自己的且与本地目录一致的 textures → 也返回 `null`，让原方法返回现有属性；
4. 否则**直接返回一个合成的 `Property`**（`textures` 属性，值同上），由字节码提前 `ARETURN`；
5. `unpackTextures(Property)` 的每个 `ARETURN` 前调用 `onUnpackedTextures(result)`：如果结果的 skin URL 属于本 Agent 的 loopback 地址，
   通过真实构造器生成新的 `MinecraftProfileTextures(skin, cape, elytra, SignatureState.SIGNED)`，即**标记为 SIGNED**；
   外部 URL 的结果完全不碰。

> **重要实测发现**：authlib 9.0.75 的 `PropertyMap` 是 `ImmutableMultimap` 包装，两参数 `GameProfile(UUID, String)` 直接使用 `PropertyMap.EMPTY`，
> 不能像旧版那样 `put`。因此新世代采用“返回合成 Property”的路径，这也与纲领“返回自定义的 Property”一致。
> 6.0.54 的 PropertyMap 虽仍可变，也统一走合成返回路径。

**纹理域名白名单**：在 authlib 任意类中，只要存在 `(String)Z` 的 `isAllowedTextureDomain` 或 `isWhitelistedDomain`，就在入口插入：

```text
if (AuthlibHooks.shouldAllowTextureUrl(url)) return true;
// 否则继续执行原来的校验逻辑
```

`shouldAllowTextureUrl` 只对本进程的 `http://127.0.0.1:<httpPort>/...` 返回 true；其他地址（其他端口、其他域名）保持 authlib 原本的判断。
这样同时覆盖了实际见到的不同位置：

- 1.5.25–3.x：`YggdrasilMinecraftSessionService.isWhitelistedDomain/isAllowedTextureDomain`；
- 4.x–9.x：`TextureUrlChecker.isAllowedTextureDomain`；
- 10.0.77：`MinecraftServicesDiscoveryService.isAllowedTextureDomain`（`TextureUrlChecker` 在该版本已不存在）。

**1.16.4 / 1.16.5 离线多人/聊天修复**：

这两个正式版使用 authlib 2.1.28，其 `YggdrasilSocialInteractionsService` 在“能联网但使用离线账号”时会得到 `serversAllowed=false`、`realmsAllowed=false`、`chatAllowed=false`，导致多人按钮和聊天被锁。完全离线时原版走 `OfflineSocialInteractions`，这三项反而是允许的。

- 仅在 `offlineSocialFix` 允许时，转换器把 `YggdrasilSocialInteractionsService.serversAllowed()/realmsAllowed()/chatAllowed()` 三个 getter 改为直接返回 `true`；`isBlockedPlayer(UUID)` 和其他 authlib 方法不改。
- `auto`（默认）：`--accessToken` 或 `--session` 缺失、为空或等于 `0` 时启用；有正常在线令牌时不启用。当前启动器的离线账号使用 `0`，因此无需新增 JVM 参数。
- `force`：仅对 1.16.4/1.16.5 强制启用，用于离线启动器使用随机假 token、无法被 `auto` 识别的情况。`off` 关闭修复。可用 `-Dskinagent.offlineSocialFix=force|off` 或旧 `key=value` 调试形式设置。
- 版本白名单只有原版版本号 `1.16.4` 和 `1.16.5`（Forge 等同原版基础的实例也会识别）。1.16.1–1.16.3 没有这项社交权限查询，1.17 的 authlib 2.3.31 已按正确方式处理认证失败；这些版本及 1.21.11、26.x 都不会安装该钩子。
- 这只解决离线/局域网客户端的界面与聊天限制，**不会让离线账号通过正版在线服务器的验证**，也不会关闭在线账号自身的权限检查（使用 `force` 时由用户明确对这两个旧版本启用）。

**1.12.2 离线 LAN 登录验证快速回退**：

Minecraft 1.12.2 打开“对局域网开放”时仍会调用 Mojang 会话服务：客机调用 `YggdrasilMinecraftSessionService.joinServer`，主机调用 `hasJoinedServer`。authlib 1.5.25 每个 HTTP 请求都设了 15 秒连接超时和 15 秒读取超时；离线账号在网络不可达时会先长时间等待，之后才走原版“验证失败但允许加入局域网”的回退。

- 默认开启 `offlineLanAuthFix`，仅在**原版版本恰好为 1.12.2**、**作为客户端启动（带 `--username`）**且 `--accessToken`/`--session` 缺失、为空或为 `0` 时生效；使用正常在线令牌的会话和没有 `--username` 的专用服务器启动都不会安装。
- 生效时转换 `joinServer(GameProfile, String, String)` 为入口立即返回（客机不再向 Mojang 发 POST），转换 `hasJoinedServer(GameProfile, String, InetAddress)` 为入口立即返回 `null`（主机不伪造已验证档案，只让 1.12.2 原版按正常逻辑记录“未验证但允许加入局域网”并快速继续）。
- 这只消除离线客户端在**自己的本地 LAN 主机**上的等待；正版在线账号的验证路径完全不变，远程正版在线服务器仍由服务器自行验证，因此不会让离线账号进入正版在线服务器。专用服务器也不受此修复影响。
- 可用 `-Dskinagent.offlineLanAuthFix=false` 或旧 `key=value` 形式 `offlineLanAuthFix=false` 关闭；不需要修改位置参数。

**载荷格式**（有意保持最小、确定）：

```json
{"textures":{"SKIN":{"url":"http://127.0.0.1:<port>/skin/<sha256>.png"},"CAPE":{"url":"http://127.0.0.1:<port>/cape/<sha256>.png"}}}
```

经 Base64 编码。没有 `profileId/profileName/timestamp` 等可选字段：实测 Gson 2.14 的 UUID 适配器对无连字符 UUID 会抛
`Invalid UUID string`（若带 `profileId`）；最小载荷不会触发它，authlib 也只需要 `textures`。若本地目录没有披风则只有 `SKIN`。

**本地目录与 URL 的绑定**（`SkinCatalog`）：

- 文件：`<cacheDir>/skins/<sha256>.png`、`<cacheDir>/capes/<sha256>.png`；
- 用户名映射：`<cacheDir>/catalog.properties` 中 `skin.<name>=<hash>`、`cape.<name>=<hash>`；
- 启动器传入的皮肤/披风 PNG 仅在明确离线 legacy 会话中按 `--username` 导入；正版参数被忽略，缺省则跳过本地导入（等待 LAN 同步填充目录）；导入或远端落盘前验证 PNG，皮肤还要求 64x64 或 64x32；
- 所有写入为临时文件 + 原子移动；同步拉取会重新计算 SHA-256 并与声明值比对，不匹配绝不落盘、不改目录。

**缓存生命周期**：第一个位置参数给定的 `.JCLSkinAgent` 目录由 Agent 创建并设置 Windows 隐藏属性。正常退出（shutdown hook）时，`TemporaryCacheCleaner` 删除皮肤/披风 blob、`catalog.properties` 和其他临时文件，只保留 `<cacheDir>\mappings` 及其中的版本化映射表；映射表跨启动复用。若没有 `mappings` 目录，整个 `.JCLSkinAgent` 仍被删除。没有第一个位置参数时 `AgentConfig.fromAgentArgs` 直接抛错，premain 只记录告警且 Agent 不生效（游戏仍可启动）。只有显式 `-Dskinagent.cacheDir=...`（或旧 `cacheDir=...` 参数）是全部保留的调试用持久覆盖，退出不删除任何内容。Agent 日志单独保存在 `<versionDir>\logs\skin-agent-<pid>.log`（无法探测版本目录时为 `<cacheDir>\logs\...`）。旧的 `%USERPROFILE%\.jerrycraft-skin-agent` 不再使用，可手动删除。
**披风参数**：第三个位置参数是披风 PNG 路径（可空，如 `=<cacheDir>||<cape.png>`）；也可以继续用 `-Dskinagent.capeFile=<cape.png>`。披风会作为 `CAPE` 资产按当前 `--username` 写入 catalog 并加入 authlib 载荷；不传则跳过。

**模型检测**（`PngSkinInspector`，不依赖 ImageIO/图像库）：自行解析 PNG 签名与块、`Inflater` 解压 IDAT、做 5 种扫描线反滤波，
支持非隔行 8-bit RGB/RGBA 以及 8-bit 索引色（调色板 PLTE + 可选 tRNS，项目自带官方皮肤就是这种格式）。`64x32` 永远 CLASSIC；`64x64` 检查右臂第 4 列 `x=54, y=20..31`，
若整列 alpha 全为 0 则 SLIM，否则 CLASSIC（和游戏常用判定位置一致，属于启发式）。

### 3. 刷新路径（当前只到“计划”）

- 旧世代：`catalog` 变化监听器调用 `AuthlibHooks.reapplyTrackedProfiles()`，对经手过的弱引用 `GameProfile` 重新注入，把属性 URL 换为新 hash；
- 新世代：无需重新写入不可变哈希；下一次 `getTextures` 时 `getPackedTextures` 钩子天然返回新 hash 的合成属性；
- 启动阶段加载 `<cacheDir>\mappings\<原版Minecraft版本>.txt` 后立刻调用 `RefreshPlanner.plan(mappingResolver)`：**只写可读名**（`net.minecraft.client.multiplayer.PlayerInfo`、`net.minecraft.client.player.AbstractClientPlayer` 等候选），通过 `MappingResolver` 推断当前版本的注入目标类并写入启动日志；皮肤更新时仍会再次打日志；
- **未实现**：真正调用游戏内 `Player/PlayerInfo` 去刷新已绘制实体、以及未来 Mod 适配层的桥接。本原型不会调用未知游戏方法，
  也**不会发送任何 MC 刷新包**。这是与完整纲领相比最主要的未完成项。

### 4. 独立 LAN 同步（`sync` 包）

完全不涉及 Minecraft 网络栈：代码里不存在 `custom_payload`、`plugin message`、Minecraft 连接或数据包写入。

**不同设备联机（主用法）**：两台设备各自使用自己的缓存目录和皮肤文件；一边启动后，Agent 在游戏主菜单阶段就开始周期发送 presence。
两边确认后互相单播 username→hash 摘要，各自检查本地缺失的 hash，再通过 TCP `GET` 拉取 PNG、校验 SHA-256 写入本设备缓存。
等两边日志都出现 `pulled skin for <对方用户名>` 后再由房主开 LAN、客机加入：此时 `getPackedTextures` 已能返回本机 HTTP 的纹理 URL，原版 `SkinManager` 会下载并渲染。
**注意**：原版只在创建玩家皮肤数据时查询一次纹理；若某玩家的皮肤是在他已经显示为原皮之后才同步到，当前原型没有已渲染实体的刷新调用，需要重进世界或重启客户端。

1. 每个 Agent 启动时：TCP 资产服务端（随机端口，只读 `catalog` 已有 blob）、一个多播 discovery socket（绑定 `discoveryPort`）、
   一个临时的单播 UDP digest socket；
2. **presence**：定时向多播组发送 `{agent, v, type:"presence", id, tcp, udp}`（不含皮肤摘要）；
   收到别的实例的 presence 才把其 IP、TCP 端口、摘要端口登记进 `PeerRegistry`；
3. **digest**：只向已确认存在 presence 的对端单播 `{type:"digest", skins:{username:hash}, capes:{...}}`（“主机确认对端运行同一 Agent 后才推送摘要”）；
   从未发送 presence 的监听者/非 Agent 客户端不会收到任何摘要；
4. 收到摘要：逐条比较本地 username→hash；本地已一致且有 blob → 什么都不做；
   否则通过 TCP 发送 `GET skin <hash>\n`，服务端回 `OK <length>\n<bytes>`；客户端校验 SHA-256、解析 PNG 后 `applyRemote` 写入目录并通知监听器；
5. 摘要里 username 相同但 hash 变化即按新内容拉取；多个用户名共享同一 hash 时仅本地重新绑定，不重复拉 PNG；
6. 自己的目录发生变化（本地导入、拉取成功）时也向已确认对端重发摘要；
7. 能力判断只看 Agent 自己的 presence 层；不看 Fabric/Forge/NeoForge/Quilt/LiteLoader 的 Mod 列表，也不读取任何通道协商；
8. 版本命中 LabyMod（version id 或 classpath 含 `labymod`）时整个 `SyncService` 不启动，仅保留 authlib 注入。

未安装 Agent 的同加载器客户端：不监听多播、不进入 `PeerRegistry`，因此不会收到摘要单播或 TCP 拉取；MC 网络层字节不受影响。

#### 陶瓦（Terracotta）房间的跨机器皮肤

Terracotta 0.4.2 使用 EasyTier 的 `--no-tun` 模式，数据面只放行启动时写好的少量端口，普通多播发现与随机 UDP/TCP 端口无法穿过。Agent 1.0.2 在普通 LAN 同步之外增加只读的 `TerracottaSyncService`，不会添加/删除 EasyTier 转发，也不会修改白名单或重启陶瓦：

- **主机**：陶瓦主机的 UDP 白名单已包含 Minecraft 游戏端口；Minecraft 的 LAN 服务端只占用该端口的 TCP，所以主机 Agent 在该 UDP 端口上运行只读的 `AssetUdpServer`，提供摘要与 PNG 资产。
- **访客**：陶瓦访客的 TCP/UDP 白名单为 `0`（拒绝入站），但陶瓦已经为 Minecraft 创建了“本地 UDP 端口 → 主机游戏端口”的现有转发。访客 Agent 不监听新端口，只读取 EasyTier 的现有转发列表，把 `127.0.0.1:<本地端口>` 当作主机皮肤入口，每 2 秒查询摘要。
- **资产交换**：访客拉取自己缺失的主机皮肤/披风，同时把自己的 `--username` 对应皮肤和披风分块上传到主机。上传使用内容寻址的 UDP 协议（640 字节分片、SHA-256 校验、PNG 校验、按用户名和 hash 绑定），主机写入自己的 `SkinCatalog` 后可继续服务房间内其他玩家。访客不会用主机的旧副本覆盖自己本地的同名资产。
- 仍是受信的局域网/房间原型：没有认证或加密；所有本地纹理与同步功能依旧只在明确的离线 legacy 会话中启用，`sync=false` 可完全关闭。
- 与普通 LAN 同步相同，原版只在创建玩家皮肤数据时查询纹理；如果资产晚于首次查询才到达，可能需要重新进入世界或重启客户端。

### 5. 映射解析层

`ProguardMapping` 只做 ProGuard 格式解析：类行 `可读 -> 混淆:`，成员行 `成员 -> 混淆成员`（可带访问修饰符、参数列表、行尾注释）。
构建可读→混淆、混淆→可读的类和成员索引；`MappingResolver` 暴露 identity / ProGuard / authlib-only 三种模式。
映射表固定从 `<cacheDir>\mappings\<原版Minecraft版本>.txt` 读取；必须是当前版本确切的文件名，不读取 `client.txt` 或其他版本的文件，也不做任意文件回退。文件缺失时 `MojangMappingDownloader` 从官方版本清单自动下载当前原版版本的 `client_mappings`，校验版本 JSON 声明的 size 与 SHA-1 后原子重命名为版本化文件名；下载失败只降级，不影响皮肤注入。该 `mappings` 目录在退出时保留，因此同一版本后续启动可直接复用，不再下载。启动时即推断 `PlayerInfo` / `Player` 的注入类名并打印 `readable -> obfuscated`。
刷新相关调用只写可读名；去混淆版本跳过整个翻译流程；映射缺失时不会尝试任何 MC 本体反射。**目前“推断注入类”只完成类名推断与日志输出，真正的反射调用/刷新仍未实现。**

## 测试与验证结果

### 自动测试（`scripts\test.ps1`，JDK 8，全部通过：41/41；另用 JDK 21 的 `--release 8` 构建路径也跑通 41/41）

| 测试 | 覆盖 |
|---|---|
| MiniJson | 解析/转义/Unicode/数字与往返 |
| ProGuard 映射 | 类、字段、方法双向索引与注释/访问符 |
| MappingResolver | identity / ProGuard / authlib-only |
| 映射自动下载 | 本地模拟 Mojang 清单：缺失时按原版版本号下载并解析、选出正确版本条目、写入 `1.21.11.txt`、推断注入类；已有文件不重复请求 |
| 映射下载完整性 | 错误 SHA-1、错误大小、版本 JSON 的 id 与请求原版版本不符均拒绝安装；最终映射不存在，`.download` 临时文件被清理 |
| 下载进度输出 | 慢速传输（包括数据暂时阻塞）时输出 0% 起始行、按 1 秒计时心跳行和 100% 完成行，百分比/字节计数格式正确且下载内容不变 |
| 临时缓存清理持久化 | 退出清理只删除 catalog、皮肤/披风 blob 和临时文件；`mappings` 与已下载版本化映射保留并仍可被定位；无 `mappings` 的临时缓存仍整体删除 |
| VersionProbe | `--version`、classpath `versions/<id>`、`--assetIndex`、`--gameDir` |
| Agent 主 JAR 版本查询 | `java -jar` 对应的 `AgentMain` 在 `-version` / `--version` 下只输出内部版本和换行，退出码为 0；版本号格式与当前 `AgentVersion` 一致 |
| 正版会话策略 | 仅 `legacy`/未声明 userType 且令牌为缺失/空/`0` 时允许本地皮肤；`msa`、`mojang`、未知 userType、真实 `--accessToken` 或 `--session` 一律拒绝 |
| 正版 bootstrap 隔离 | 正版启动带皮肤/披风文件参数、且共享缓存已有本地资产时：不导入新文件、不替换缓存、不启动本地 HTTP、不暴露本地 URL |
| 正版 authlib 硬门禁 | 即使正版上下文保留了缓存资产、HTTP 和纹理 hook，旧/新 authlib 查询也不注入、不返回本地 URL、不改 `GameProfile`；官方纹理保持；正版 transformer 不挂钩任何纹理方法 |
| 去混淆边界 | 26.0 vs 26.1/26.1.1/26.2、loader 后缀、LabyMod id、快照未知 |
| 原版版本号解析 | Forge `1.21.11-61.2.6` → `1.21.11`；Fabric `inheritsFrom`/loader 段、预发布与快照后缀；未知 id 不猜版本、路径样式的文件名被拒绝 |
| PNG 模型 | 64x64 Classic/Slim、64x32 恒 Classic、单列 alpha、调色板 PNG、尺寸/垃圾输入拒绝 |
| SkinCatalog | 导入、hash 文件、持久化重载、监听器、篡改 hash 拒绝 |
| 本地 HTTP | loopback、随机端口、哈希 URL、头部、404、路径穿越拒绝 |
| Authlib 旧世代钩子 | 真字节码转换测试替身：注入、幂等、在线皮肤优先、白名单只放行本地 URL；1.19–1.20.2 安全 getter 只放行本 Agent 的未签名本地属性，外部未签名属性仍被拒绝 |
| Authlib 2.1.28 内联签名路径 | 按 1.16.5 的结构实现 `getTextures` 内联检查：本地未签名属性通过，外部未签名属性仍拒绝；通过实际 `getTextures` 行为验证仅对本地属性放宽 |
| 跨机本地属性转发 | 模拟房主 Agent 写入的未签名 loopback 属性到达客机：客机替换成自己同步到的资产 URL 并通过签名路径；已有签名的 loopback 属性不被替换 |
| Authlib packed 钩子 | 合成 Property 不改 GameProfile、SIGNED、在线保留、下一次 lookup 获得新 hash |
| 1.16 离线社交修复策略 | 仅 1.16.4/1.16.5 生效；`auto` 识别 `0`/缺失 token，在线 token 不触发；`force`/`off` 与配置解析；其他版本不触发 |
| 1.16 离线社交 authlib 钩子 | 默认不安装；启用时三个权限 getter 返回 true；`isBlockedPlayer` 等无关方法保持原样 |
| 1.12.2 离线 LAN 验证钩子 | 启用时只在入口短路 `joinServer` 与 `hasJoinedServer`：客户端不发网络请求、主机返回未验证的 `null`；关闭时原方法仍执行；正好挂钩两个方法 |
| 1.12.2 离线 LAN 验证策略 | 默认开启；只对 `1.12.2`、带 `--username` 且明显离线的客户端生效；在线令牌、其他版本、专用服务器启动都不启用；`offlineLanAuthFix=false` 可关闭 |
| TCP 传输 | 拉取、缺失拒绝、非法请求拒绝、伪造服务器 hash 不匹配客户端拒绝 |
| UDP 发现+TCP 拉取端到端 | 两个 SyncService 同机多播：presence → 摘要 → 拉取 skin/cape → 持久化；被动监听者从不收到 digest |
| Terracotta UDP 资产 | DIGEST 返回目录摘要、大 PNG 跨分片重组校验、缺失资产返回错误；主机 UDP 服务端可接收访客分块上传并写入目录，声明 hash 或数据不匹配时拒绝 |
| Terracotta 主机端口选择 | 主机只从 UDP 白名单选择端口并优先 Minecraft 端口；访客白名单 `0` 永不当作主机；显式调试端口未放行时不使用 |
| EasyTier 只读拓扑 | peers/whitelist/port-forward JSON 解析；无效 IPv4 和未知协议拒绝；服务只调用 list/show，不添加或删除转发 |
| 位置参数 Agent 配置 | 第 1 必传缓存、第 2 皮肤、第 3 披风；空槽、分号/竖线分隔、引号路径；缺首参/空首参/超 3 段报错；旧 key=value 仍兼容 |
| 位置参数启动 bootstrap | 缓存第一、皮肤第二、披风第三按 `--username` 绑定；仅传缓存时跳过本地资产导入 |
| 共享缓存跨实例刷新 | 两个 `SkinCatalog` 同目录，先启动者能读到后启动者后来写入的用户名映射，双方条目不丢 |
| 首参数隐藏临时缓存 | 第 1 参数指定的 `.JCLSkinAgent` 设为隐藏；缺首参时 Agent 启动失败并告警，游戏继续 |
| 版本化缓存映射推断 | 启动时只从 `<cacheDir>\mappings\1.21.11.txt` 加载；同目录的 `client.txt`、`1.21.10.txt` 和版本目录里的 `client.txt` 均不生效；推断 `PlayerInfo -> cbb`、`AbstractClientPlayer -> ccd` |
| 映射缺失/去混淆边界 | 自动下载关闭时，只有无版本 `client.txt` 或其他版本文件仍降级 authlib-only；26.1+ 即使缓存里有映射也跳过翻译，直接用可读类名 |

### 真实 authlib 产物冒烟（手动运行，不属于日常自动测试）

测试程序在 `src/test/java/.../RealAuthlibTransformCheck.java`、`RealAuthlibRuntimeCheck.java`、`RealLegacyTextureSignatureCheck.java`、`RealOfflineSocialFixCheck.java` 与 `RealOfflineLanAuthFixCheck.java`。

- **转换冒烟**：把本机/临时获取的正版 authlib 1.5.25、2.1.28、3.11.49、4.0.43、6.0.54、9.0.75、10.0.77 的类文件喂给
  `AuthlibTransformer`，ASM 重新解析通过，每个 JAR 都命中预期钩子（旧世代 3 个方法，6–9 为 3 个，10 为 3 个：包含移动后的白名单方法）。
- **1.16.5 离线多人修复冒烟（真实 authlib 2.1.28）**：在隔离加载器中加载真实 `YggdrasilSocialInteractionsService`；默认转换时 `serversAllowed/realmsAllowed/chatAllowed` 保持 `false`，启用修复后三者均为 `true`，且转换器记录 1 个类、3 个方法。
- **真实 `-javaagent` 离线修复联动（JDK 8）**：以 `--version 1.16.5 --accessToken 0 --userType legacy` 启动，挂载最终 `skin-agent.jar` 并加载真实 authlib 2.1.28；日志显示 `mode=auto` 激活、`YggdrasilSocialInteractionsService` 安装了 3 个方法钩子，实际调用三个 getter 均返回 `true`。
- **真实 1.12.2 离线 LAN 验证快速回退冒烟（JDK 8，authlib 1.5.25）**：对真实 `YggdrasilMinecraftSessionService` 运行 `RealOfflineLanAuthFixCheck`；启用后转换器相对默认路径正好新增 `joinServer`/`hasJoinedServer` 两个入口钩子，实际调用 `joinServer` 未发网络请求即返回，`hasJoinedServer` 立即返回 `null`（未伪造已验证档案）。默认转换时不新增这两个钩子。
- **真实旧世代签名修复冒烟（JDK 21）**：`RealLegacyTextureSignatureCheck` 分别对 authlib 3.11.49、3.18.38、4.0.43、5.0.47（对应 Minecraft 1.19.2 / 1.19.4 / 1.20.1 / 1.20.2）的真实类运行；本地未签名的 `textures` 属性均能通过安全 getter，外部未签名属性仍抛 `InsecurePublicKeyException`，确认不是全局关闭签名校验。
- **真实 1.16.5 完整 `getTextures` 冒烟（JDK 8，authlib 2.1.28）**：加载真实 authlib 2.1.28 与依赖、注册本地皮肤并调用 `getTextures(profile, true)`；入口钩子完成本地属性注入、放宽该次 `requireSecure`，安全查询返回本地皮肤 URL（1 条纹理），未签名外部纹理仍被拒绝。新代码另用真实 authlib 4.0.43 重跑同一完整路径，确认 1.20.1 修复不回退。
- **运行期反射冒烟（JDK 21）**：真实 authlib 9.0.75 与 10.0.77 的 `GameProfile` 记录、`properties()`、`Property`、`PropertyMap`
  与 `MinecraftProfileTextures` 通过反射可读；`packedTexturesFallback` 生成合法合成 `Property`；已有外部属性时返回 null；
  `onUnpackedTextures` 把真实记录重新包装为 SIGNED 且不改外部结果。
- **真实变换运行链（JDK 21）**：在隔离加载器里定义变换后的真实 authlib 9.0.75 与 10.0.77 类，设置真实 `Gson`（9.0.75 为
  `YggdrasilMinecraftSessionService`，10.0.77 为 `MinecraftServicesSessionService`），调用
  `getTextures -> getPackedTextures -> unpackTextures`，成功返回本地皮肤 URL 且 `signatureState()==SIGNED`。
  这是真实类文件 + 测试用合成 GameProfile/服务实例，不是完整 Minecraft 客户端启动。
- **premain 启动冒烟**：对构建出的 `dist\skin-agent.jar` 用 `-javaagent:...=<中文路径示例皮肤>` 在 JDK 8 / 21 运行并传入 `--username Steve`，成功绑定 `skins\steve-classic.png`（hash `06628f9c...`，调色板 PNG → CLASSIC）且进程可正常退出（HTTP/同步线程全部 daemon）。
- **真实自动下载映射 + 跨启动持久化冒烟（JDK 21，在线）**：临时 Forge 实例 `1.21.11-61.2.6` 的缓存里只放了一个故意写错的 `mappings\client.txt`，没有 `1.21.11.txt`。第一次用真实 `-javaagent` 启动时，Agent 从 Mojang 官方清单自动下载 11,779,287 字节的 `1.21.11.txt`（SHA-1 `031a68be...`），解析为 10,291 类 / 83,710 方法 / 45,679 字段，并推断 `PlayerInfo -> hiq`、`AbstractClientPlayer -> hne`；该环境当次网络下载较慢（约 59 秒）。正常退出后 `catalog.properties`、`skins` 等临时数据被删除，但 `mappings\1.21.11.txt` 与隐藏缓存根目录保留。第二次使用同一缓存真实启动，日志不再出现 missing/download，直接加载持久化映射（约 0.5 秒加载），文件修改时间保持不变；第二次退出后映射仍在，临时皮肤数据再次被清理，日志全部保留。
- **版本目录临时缓存 / 隔离实例同步冒烟**：两个独立 JVM 各用一套完全隔离的 `.minecraft\versions\26.2`（真实 `-javaagent`，分别传 Jerry / TestBot 的皮肤，JDK 21 且带 `-Djava.net.preferIPv6Addresses=system`）→ 两边都 `pulled skin for ...`，两边 `.JCLSkinAgent\catalog.properties` 都含两个用户名；运行中缓存目录带 Windows Hidden 属性，进程正常退出后两个 `.JCLSkinAgent` 都被删除，`versions\26.2\logs\skin-agent-<pid>.log` 保留。

复现真实 authlib 检查需要本机有对应库文件与依赖；由于它们不是本仓库资产，命令未固化进 `scripts\test.ps1`。

## 实测差异与已知限制（原型边界）

1. **世代边界比纲领描述更细**：实测 authlib 4.0.43 仍是旧 `getTextures(GameProfile, boolean)`；从 6.0.54 起是
   `getPackedTextures/unpackTextures`；10.0.77 的接口/实现类移到了 `SessionService` / `services.MinecraftServicesSessionService`。
   因此代码不按大版本号分支，而是按存在的 authlib 方法签名安装钩子，旧/新路径都被覆盖。
2. **新世代不能改 GameProfile 属性**：authlib 9.0.75 的 `PropertyMap` 不可变（见上）。已改用合成 Property；这也是真实运行链能通过的原因。
3. **刷新未完成**：没有触发已渲染实体的轻量刷新，也没有 Mod/适配层注册；`RefreshPlanner` 只输出计划。共享缓存刷新保证的是“之后发生的 `GameProfile` 纹理查询能拿到新映射”；如果某个玩家的原皮已经在该查询之后被缓存并渲染，仍需要重新进入世界或重启客户端才能重绘。
4. **没有启动真实 Minecraft 客户端**：未验证游戏内 `SkinManager` 缓存、Fabric 类加载隔离、各加载器实际启动参数等端到端行为。
   Fabric `fabric.systemLibraries` 仅在纲领层面考虑，未做实现。
5. **多播网卡是自动选择的**：优先走 IPv4 默认路由网卡（本机实测 `wlan2` / `192.168.10.100`），没有提供手工指定网卡的配置；多网卡/VPN/虚拟网卡环境可能需要补 `-Dskinagent.interface`。
6. **摘要不分片**：摘要序列化超过约 60 KB 时会跳过发送并告警；LAN 大皮肤库场景需要分片或改为摘要拉取协议。
7. **安全边界是“受信局域网原型”**：没有认证/加密，TCP 服务端对局域网暴露 hash 资产读取；建议只在可信任 LAN 中启用。`sync=false` 可完全关闭。
8. **PNG 解码范围**：仅非隔行 8-bit RGB/RGBA 与 8-bit 索引色（PLTE + tRNS）；不支持 1/2/4-bit 索引、16-bit、Adam7 隔行。典型 MC 皮肤满足（项目自带官方皮肤为 8-bit 调色板）。
9. **只支持 skin/cape**：没有单独的 elytra 资产。
10. **版本探测是启发式**：依赖启动器传 `--version` 或 classpath 结构；不能解析的版本会退化为未知 → authlib-only。没有数字版本形态的快照 id 默认按混淆版本处理。
11. **注入在 premain 安装，不 retransform 已加载类**；若 authlib 在 Agent 之前已被加载，钩子不会生效（原版正常启动不会）。
12. **ASM 未重定位包名**：单 JAR 自带 `org.objectweb.asm` 9.9；如果游戏/启动器在同一系统类加载器里已有不兼容 ASM，可能出现类冲突。正式版应 shade/relocate。
13. **无 UI/启动器整合**：目录导入目前用 `SkinTool`，真实启动器如何写入 `catalog.properties`、如何提供设置界面均未做。

## 开发约定

- 修改前重新读工作区根目录的 `工作区文件目录树规则.txt`；只在这个目录写代码。
- 代码中的 MC 可读名只出现在刷新计划候选里；混淆名只能来自运行时加载的当前原版版本映射表（`mappings\<原版版本号>.txt`），不得写死。
- 不在 Agent 主代码里引用 `com.mojang.authlib.*` 类型、Gson、Guava、SLF4J 或 Minecraft 类；这些只能通过反射访问。
- 测试替身放在 `src/test/java/com/mojang/authlib/...`，不会打进 `dist\skin-agent.jar`。
