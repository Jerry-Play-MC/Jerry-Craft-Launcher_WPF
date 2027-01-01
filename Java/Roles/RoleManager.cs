using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public static class RoleManager
    {
        private const string OfflineConfigFileName = "config.json";
        private const string LegacyIndexFileName = "index.json";

        private static string _roleDir;
        private static readonly List<Role> _roles = new List<Role>();
        private static Role _current;

        private enum AccountFileKind
        {
            OfflineConfig = 0,
            MicrosoftFile = 1,
            LegacyOfflineIndex = 2,
            LegacyFlat = 3
        }

        private sealed class AccountFileCandidate
        {
            public string Path { get; set; }
            public AccountFileKind Kind { get; set; }
        }

        public static event Action CurrentRoleChanged;

        public static IList<Role> Roles { get { return _roles; } }
        public static Role Current { get { return _current; } }

        public static int LastRemovedInvalidCount { get; private set; }

        public static void Initialize()
        {
            recordLog(LogLevel.Info, "========== 初始化角色管理器 ==========");
            recordLog(LogLevel.Info, "角色目录: " + App.rolePath);
            _roleDir = App.rolePath;

            if (!Directory.Exists(_roleDir))
            {
                Directory.CreateDirectory(_roleDir);
                recordLog(LogLevel.Info, "角色目录不存在，已创建: " + _roleDir);
            }

            Reload();
        }

        public static void Reload()
        {
            recordLog(LogLevel.Info, "开始重新加载角色列表...");
            LastRemovedInvalidCount = 0;
            _roles.Clear();

            int parseFailed = 0;
            int migrated = 0;

            try
            {
                if (Directory.Exists(_roleDir))
                {
                    var loaded = new Dictionary<string, Role>(StringComparer.OrdinalIgnoreCase);

                    foreach (AccountFileCandidate candidate in BuildAccountCandidates())
                    {
                        try
                        {
                            bool wasEncrypted;
                            string json = ReadAccountText(candidate.Path, out wasEncrypted);
                            if (string.IsNullOrEmpty(json))
                            {
                                parseFailed++;
                                recordLog(LogLevel.Warn, "读取角色文件失败，已跳过（不删除）: " + candidate.Path);
                                continue;
                            }

                            bool partitioned;
                            Role role = DeserializeRole(json, out partitioned);
                            if (role == null || string.IsNullOrEmpty(role.Uuid))
                            {
                                parseFailed++;
                                recordLog(LogLevel.Warn, "角色文件缺少 Uuid，已跳过: " + candidate.Path);
                                continue;
                            }

                            if (string.Equals(role.Type, "Bedrock", StringComparison.OrdinalIgnoreCase))
                                continue;

                            if (role.IsMicrosoft)
                            {
                                if (loaded.ContainsKey(role.Uuid))
                                    continue;

                                if (!wasEncrypted)
                                {
                                    try
                                    {
                                        SecureStorage.WriteAllTextEncrypted(candidate.Path, SerializeRole(role));
                                        recordLog(LogLevel.Info, "已将 Microsoft 账号文件重新加密: " + candidate.Path);
                                    }
                                    catch (Exception ex)
                                    {
                                        recordLog(LogLevel.Warn,
                                            "Microsoft 账号文件加密失败，仍从内存使用: " + candidate.Path + "，原因: " + ex.Message);
                                    }
                                }

                                RegisterLoadedRole(loaded, role);
                                continue;
                            }

                            // 离线账号必须使用 Roles\{uuid}\config.json 明文保存。
                            if (loaded.ContainsKey(role.Uuid))
                            {
                                Role existing = loaded[role.Uuid];
                                if (candidate.Kind != AccountFileKind.OfflineConfig &&
                                    IsSameOfflineRole(existing, role))
                                {
                                    TryDeleteLegacyFile(candidate.Path, "已清理与 config.json 相同的旧离线账号文件");
                                }
                                continue;
                            }

                            if (candidate.Kind == AccountFileKind.OfflineConfig)
                            {
                                if (wasEncrypted)
                                {
                                    try
                                    {
                                        WritePlaintextRoleFile(candidate.Path, role);
                                        recordLog(LogLevel.Info, "已将离线账号配置改为明文 config.json: " + candidate.Path);
                                    }
                                    catch (Exception ex)
                                    {
                                        recordLog(LogLevel.Warn,
                                            "离线账号配置转为明文失败，仍从内存使用: " + candidate.Path + "，原因: " + ex.Message);
                                    }
                                }

                                RegisterLoadedRole(loaded, role);
                                continue;
                            }

                            if (candidate.Kind == AccountFileKind.LegacyOfflineIndex ||
                                candidate.Kind == AccountFileKind.LegacyFlat)
                            {
                                string target = GetOfflineConfigPath(role.Uuid);
                                if (string.IsNullOrEmpty(target))
                                {
                                    parseFailed++;
                                    recordLog(LogLevel.Warn, "离线账号 Uuid 无法作为目录名，已跳过迁移: " + candidate.Path);
                                    continue;
                                }

                                if (File.Exists(target))
                                {
                                    // 目标配置已存在时不覆盖，避免两份旧数据互相覆盖。
                                    recordLog(LogLevel.Warn,
                                        "离线账号目标配置已存在，保留旧文件且不覆盖: " + candidate.Path);
                                    RegisterLoadedRole(loaded, role);
                                    continue;
                                }

                                if (TryMigrateOfflineRole(role, candidate.Path, target))
                                    migrated++;

                                // 迁移失败时旧文件仍在，内存里继续使用该账号。
                                RegisterLoadedRole(loaded, role);
                                continue;
                            }
                        }
                        catch (Exception ex)
                        {
                            parseFailed++;
                            recordLog(LogLevel.Warn,
                                "解析角色文件失败，已跳过: " + candidate.Path + "，原因: " + ex.Message);
                        }
                    }
                }
                else
                {
                    recordLog(LogLevel.Warn, "角色目录不存在，跳过扫描: " + _roleDir);
                }
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "扫描角色目录异常: " + ex.Message);
            }

            _roles.Sort((a, b) =>
                string.Compare(a.Username, b.Username, StringComparison.OrdinalIgnoreCase));

            if (_current == null || !_roles.Any(r => r.Uuid == _current.Uuid))
            {
                _current = _roles.FirstOrDefault();
                RaiseChanged();
            }

            recordLog(LogLevel.Info,
                "========== 角色加载完成 ==========\r\n" +
                "角色加载完成：共 " + _roles.Count + " 个，\r\n" +
                "当前角色: " + (_current != null ? _current.Username : "(无)") + "，\r\n" +
                "迁移为明文 config.json " + migrated + " 个，\r\n" +
                "解析失败 " + parseFailed + " 个\r\n" +
                "=================================");
        }

        private static List<AccountFileCandidate> BuildAccountCandidates()
        {
            var candidates = new List<AccountFileCandidate>();
            if (string.IsNullOrEmpty(_roleDir) || !Directory.Exists(_roleDir)) return candidates;

            foreach (string directory in Directory.GetDirectories(_roleDir))
            {
                string folderName = Path.GetFileName(directory);
                if (string.Equals(folderName, "Microsoft", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(folderName, "Bedrock", StringComparison.OrdinalIgnoreCase))
                    continue;

                string configPath = Path.Combine(directory, OfflineConfigFileName);
                if (File.Exists(configPath))
                {
                    candidates.Add(new AccountFileCandidate
                    {
                        Path = configPath,
                        Kind = AccountFileKind.OfflineConfig
                    });
                }

                string legacyIndexPath = Path.Combine(directory, LegacyIndexFileName);
                if (File.Exists(legacyIndexPath))
                {
                    candidates.Add(new AccountFileCandidate
                    {
                        Path = legacyIndexPath,
                        Kind = AccountFileKind.LegacyOfflineIndex
                    });
                }
            }

            string microsoftDirectory = Path.Combine(_roleDir, "Microsoft");
            if (Directory.Exists(microsoftDirectory))
            {
                foreach (string file in Directory.GetFiles(microsoftDirectory, "*.json",
                             SearchOption.TopDirectoryOnly))
                {
                    candidates.Add(new AccountFileCandidate
                    {
                        Path = file,
                        Kind = AccountFileKind.MicrosoftFile
                    });
                }
            }

            foreach (string file in Directory.GetFiles(_roleDir, "*.json",
                         SearchOption.TopDirectoryOnly))
            {
                candidates.Add(new AccountFileCandidate
                {
                    Path = file,
                    Kind = AccountFileKind.LegacyFlat
                });
            }

            candidates.Sort((a, b) =>
            {
                int kind = ((int)a.Kind).CompareTo((int)b.Kind);
                return kind != 0 ? kind : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
            });
            return candidates;
        }

        private static void RegisterLoadedRole(Dictionary<string, Role> loaded, Role role)
        {
            loaded.Add(role.Uuid, role);
            _roles.Add(role);
            recordLog(LogLevel.Info, "已加载角色: " + role.Username + " [" + role.Type + "]");
        }

        /// <summary>
        /// 读取账号文件：优先按明文读取；不是 JSON 时才尝试 DPAPI 解密。
        /// 不会把明文文件自动改写为密文。
        /// </summary>
        private static string ReadAccountText(string path, out bool wasEncrypted)
        {
            wasEncrypted = false;
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                string trimmed = (text ?? string.Empty).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                if (trimmed.StartsWith("{", StringComparison.Ordinal))
                    return text;
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "读取账号文件文本失败: " + path + "，原因: " + ex.Message);
            }

            string decrypted = SecureStorage.ReadAllTextDecrypted(path);
            if (!string.IsNullOrEmpty(decrypted))
            {
                wasEncrypted = true;
                return decrypted;
            }

            return null;
        }

        private static Role DeserializeRole(string json, out bool partitioned)
        {
            partitioned = false;
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

            Dictionary<string, object> root = null;
            try
            {
                root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            }
            catch (Exception)
            {
            }

            object schemaValue;
            bool hasSchema = TryGetValueIgnoreCase(root, "SchemaVersion", out schemaValue);
            object javaValue;
            Dictionary<string, object> java = TryGetValueIgnoreCase(root, "Java", out javaValue)
                ? javaValue as Dictionary<string, object>
                : null;

            if (root != null && (hasSchema || java != null))
            {
                // 兼容离线皮肤工作副本的 Java / Bedrock 分区格式。
                partitioned = true;
                var role = new Role
                {
                    Uuid = GetString(root, "Uuid"),
                    Type = GetString(root, "Type"),
                    RefreshToken = GetString(root, "RefreshToken"),
                    Xuid = GetString(root, "Xuid")
                };

                if (java != null)
                {
                    role.Username = GetString(java, "Username");
                    role.AccessToken = GetString(java, "AccessToken");
                    role.ClientToken = GetString(java, "ClientToken");
                    role.SkinPath = GetString(java, "SkinPath");
                    role.CapePath = GetString(java, "CapePath");
                }

                object bedrockValue;
                if (TryGetValueIgnoreCase(root, "Bedrock", out bedrockValue) &&
                    bedrockValue is Dictionary<string, object>)
                {
                    try
                    {
                        role.Bedrock = serializer.ConvertToType<BedrockAccount>(bedrockValue);
                    }
                    catch (Exception)
                    {
                        role.Bedrock = null;
                    }
                }

                NormalizeRole(role, json);
                return role;
            }

            Role legacy = serializer.Deserialize<Role>(json);
            NormalizeRole(legacy, json);
            return legacy;
        }

        private static void NormalizeRole(Role role, string json)
        {
            if (role == null) return;

            if (string.IsNullOrEmpty(role.Type))
            {
                if (json.IndexOf("\"accessToken\"", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    json.IndexOf("\"refreshToken\"", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    role.Type = "Microsoft";
                }
                else
                {
                    role.Type = "Offline";
                }
            }

            if (!role.IsMicrosoft &&
                !string.Equals(role.Type, "Bedrock", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(role.SkinPath)) role.SkinPath = "skin.png";
                if (string.IsNullOrEmpty(role.CapePath)) role.CapePath = "cape.png";
            }

            if (role.Bedrock != null && string.IsNullOrEmpty(role.Bedrock.Xuid))
                role.Bedrock.Xuid = role.Xuid;
        }

        private static bool TryGetValueIgnoreCase(Dictionary<string, object> map,
            string key, out object value)
        {
            value = null;
            if (map == null) return false;
            foreach (KeyValuePair<string, object> pair in map)
            {
                if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value;
                    return true;
                }
            }
            return false;
        }

        private static string GetString(Dictionary<string, object> map, string key)
        {
            object value;
            if (!TryGetValueIgnoreCase(map, key, out value) || value == null) return null;
            return value as string ?? value.ToString();
        }

        private static string SerializeRole(Role role)
        {
            if (role == null) throw new ArgumentNullException("role");
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(role);
        }

        private static bool IsSameOfflineRole(Role left, Role right)
        {
            if (left == null || right == null || left.IsMicrosoft || right.IsMicrosoft) return false;
            return string.Equals(SerializeRole(left), SerializeRole(right), StringComparison.Ordinal);
        }

        /// <summary>离线账号配置路径：Roles\{uuid}\config.json。</summary>
        private static string GetOfflineConfigPath(string uuid)
        {
            string directory = GetOfflineRoleDirectory(uuid);
            return string.IsNullOrEmpty(directory)
                ? null
                : Path.Combine(directory, OfflineConfigFileName);
        }

        /// <summary>以 UTF-8（无 BOM）明文原子写入离线账号 config.json，并先校验临时文件。</summary>
        private static void WritePlaintextRoleFile(string path, Role role)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("离线账号配置路径为空", "path");
            if (role == null) throw new ArgumentNullException("role");

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            string tempPath = Path.Combine(directory ?? string.Empty,
                "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                string json = SerializeRole(role);
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));

                bool wasEncrypted;
                string verifyJson = ReadAccountText(tempPath, out wasEncrypted);
                bool partitioned;
                Role verified = DeserializeRole(verifyJson, out partitioned);
                if (wasEncrypted || verified == null ||
                    !string.Equals(verified.Uuid, role.Uuid, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("离线账号配置写入校验失败");

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tempPath, path, null);
                    }
                    catch (Exception)
                    {
                        File.Copy(tempPath, path, true);
                    }
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (Exception) { }
            }
        }

        private static bool TryMigrateOfflineRole(Role role, string sourcePath, string targetPath)
        {
            if (File.Exists(targetPath))
                return false;

            try
            {
                WritePlaintextRoleFile(targetPath, role);

                bool wasEncrypted;
                string savedJson = ReadAccountText(targetPath, out wasEncrypted);
                bool partitioned;
                Role saved = DeserializeRole(savedJson, out partitioned);
                if (wasEncrypted || saved == null)
                    throw new InvalidDataException("迁移后的 config.json 无法读取");

                TryDeleteLegacyFile(sourcePath, "已清理迁移完成的旧离线账号文件");
                recordLog(LogLevel.Info, "已将离线账号迁移为明文 config.json: " + sourcePath + " -> " + targetPath);
                return true;
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error,
                    "迁移离线账号失败，保留旧文件: " + sourcePath + "，原因: " + ex.Message);
                return false;
            }
        }

        private static bool TryDeleteLegacyFile(string path, string reason)
        {
            try
            {
                if (!File.Exists(path)) return true;
                File.Delete(path);
                recordLog(LogLevel.Info, reason + ": " + path);
                return true;
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "删除旧账号文件失败: " + path + "，原因: " + ex.Message);
                return false;
            }
        }

        private static void TryDeleteEquivalentLegacyOfflineFiles(Role savedRole)
        {
            if (savedRole == null || string.IsNullOrEmpty(_roleDir)) return;

            var legacyPaths = new List<string>
            {
                Path.Combine(_roleDir, savedRole.Uuid + ".json")
            };
            string roleDirectory = GetOfflineRoleDirectory(savedRole.Uuid);
            if (!string.IsNullOrEmpty(roleDirectory))
                legacyPaths.Add(Path.Combine(roleDirectory, LegacyIndexFileName));

            foreach (string path in legacyPaths)
            {
                if (!File.Exists(path)) continue;
                try
                {
                    bool wasEncrypted;
                    string json = ReadAccountText(path, out wasEncrypted);
                    if (string.IsNullOrEmpty(json)) continue;

                    bool partitioned;
                    Role legacyRole = DeserializeRole(json, out partitioned);
                    if (legacyRole != null && !legacyRole.IsMicrosoft &&
                        IsSameOfflineRole(legacyRole, savedRole))
                    {
                        TryDeleteLegacyFile(path, "已清理与 config.json 相同的旧离线账号文件");
                    }
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Warn,
                        "检查旧离线账号文件失败: " + path + "，原因: " + ex.Message);
                }
            }
        }

        public static bool HasAnyRole()
        {
            return _roles.Count > 0;
        }

        public static Role CreateOffline(string username)
        {
            recordLog(LogLevel.Info, "创建离线角色: " + username);

            string uuid = GenerateOfflineUuid(username);

            var existing = _roles.FirstOrDefault(r =>
                string.Equals(r.Uuid, uuid, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                recordLog(LogLevel.Info, "离线角色已存在，切换为当前: " + username);
                SetCurrent(existing);
                return existing;
            }

            var role = new Role { Username = username, Uuid = uuid, Type = "Offline" };
            string path = GetOfflineConfigPath(uuid);
            if (string.IsNullOrEmpty(path))
                throw new InvalidOperationException("无法创建离线账号目录");

            try
            {
                WritePlaintextRoleFile(path, role);
                TryDeleteEquivalentLegacyOfflineFiles(role);
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "保存离线角色失败: " + username + "，原因: " + ex.Message);
                throw;
            }

            _roles.Add(role);
            SetCurrent(role);

            recordLog(LogLevel.Info, "离线角色创建成功: " + username + " (" + uuid + ")，配置: " + path);
            return role;
        }

        public static void SetCurrent(Role role)
        {
            if (role == null) return;
            if (_current != null && _current.Uuid == role.Uuid) return;

            recordLog(LogLevel.Info, "切换当前角色: " + (_current != null ? _current.Username : "(无)") + " -> " + role.Username);

            _current = role;
            RaiseChanged();
        }

        public static void SaveRole(Role role)
        {
            if (role == null || string.IsNullOrEmpty(role.Uuid))
            {
                recordLog(LogLevel.Warn, "SaveRole 收到空角色或缺少 Uuid，忽略");
                return;
            }

            if (string.IsNullOrEmpty(_roleDir)) Initialize();

            if (role.IsMicrosoft)
            {
                string path = Path.Combine(_roleDir, "Microsoft", role.Uuid + ".json");
                if (!File.Exists(path))
                {
                    string legacyPath = Path.Combine(_roleDir, role.Uuid + ".json");
                    if (File.Exists(legacyPath)) path = legacyPath;
                }

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    SecureStorage.WriteAllTextEncrypted(path, SerializeRole(role));
                    recordLog(LogLevel.Info, "保存角色: " + role.Username + " -> " + path);
                }
                catch (Exception ex)
                {
                    recordLog(LogLevel.Error, "保存角色失败: " + role.Username + "，原因: " + ex.Message);
                    throw;
                }
                return;
            }

            string configPath = GetOfflineConfigPath(role.Uuid);
            if (string.IsNullOrEmpty(configPath))
                throw new InvalidOperationException("无法解析离线账号配置目录");

            if (string.IsNullOrEmpty(role.SkinPath)) role.SkinPath = "skin.png";
            if (string.IsNullOrEmpty(role.CapePath)) role.CapePath = "cape.png";

            try
            {
                WritePlaintextRoleFile(configPath, role);
                TryDeleteEquivalentLegacyOfflineFiles(role);
                recordLog(LogLevel.Info, "保存离线角色: " + role.Username + " -> " + configPath);
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Error, "保存离线角色失败: " + role.Username + "，原因: " + ex.Message);
                throw;
            }
        }

        public static void NotifyCurrentChanged()
        {
            recordLog(LogLevel.Info, "主动通知当前角色刷新");
            RaiseChanged();
        }

        /// <summary>离线角色资源根目录：Launcher Setting\Roles\{uuid}。</summary>
        public static string GetOfflineRoleDirectory(string uuid)
        {
            if (string.IsNullOrWhiteSpace(uuid)) return null;
            if (string.IsNullOrEmpty(_roleDir)) _roleDir = App.rolePath;
            if (string.IsNullOrEmpty(_roleDir)) return null;

            // 账号文件内容不可信，UUID 只允许作为账号目录下的单层目录名。
            if (uuid == "." || uuid == ".." ||
                uuid.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return null;

            try
            {
                string root = Path.GetFullPath(_roleDir)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string directory = Path.GetFullPath(Path.Combine(root, uuid));
                return directory.StartsWith(root + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase) ? directory : null;
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "解析角色资源目录失败: " + uuid + "，原因: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// 把 Role.SkinPath / Role.CapePath 这样的相对路径解析成角色目录内的绝对路径。
        /// 越出角色目录的路径一律拒绝。
        /// </summary>
        public static string ResolveOfflineResourcePath(string uuid, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(uuid) || string.IsNullOrWhiteSpace(relativePath)) return null;
            string directory = GetOfflineRoleDirectory(uuid);
            if (string.IsNullOrEmpty(directory)) return null;

            try
            {
                string root = directory.TrimEnd(Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(Path.Combine(root, relativePath));
                return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
            }
            catch (Exception ex)
            {
                recordLog(LogLevel.Warn, "解析角色资源路径失败: " + relativePath + "，原因: " + ex.Message);
                return null;
            }
        }

        public static bool IsValidUsername(string username)
        {
            if (string.IsNullOrEmpty(username)) return false;
            if (username.Length < 4 || username.Length > 16) return false;

            foreach (char c in username)
            {
                if (c == ' ') return false;
                if (c >= 0x4E00 && c <= 0x9FFF) return false;
            }
            return true;
        }

        public static string GenerateOfflineUuid(string username)
        {
            if (username == null) throw new ArgumentNullException("username");
            if (username.Length == 0) throw new ArgumentException(LanguageManager.Get("Role.EmptyUsername"));

            string input = "OfflinePlayer:" + username;
            byte[] inputBytes = Encoding.UTF8.GetBytes(input);

            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(inputBytes);
                hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
                hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
                string hex = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                return string.Format("{0}-{1}-{2}-{3}-{4}",
                    hex.Substring(0, 8),
                    hex.Substring(8, 4),
                    hex.Substring(12, 4),
                    hex.Substring(16, 4),
                    hex.Substring(20, 12));
            }
        }

        private static void RaiseChanged()
        {
            var h = CurrentRoleChanged;
            if (h == null) return;

            try
            {
                h();
            }
            catch (Exception ex)
            {
                // UI 订阅者抛异常不能影响业务，但要留下痕迹
                recordLog(LogLevel.Error, "CurrentRoleChanged 订阅者异常: " + ex.Message);
                throw;
            }
        }

        public static void ClearLastRemovedInvalidCount()
        {
            LastRemovedInvalidCount = 0;
        }
    }
}
