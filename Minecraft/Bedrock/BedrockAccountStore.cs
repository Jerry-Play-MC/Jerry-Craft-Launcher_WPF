using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using JerryCraft.Bedrock.Gdk;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>基岩版登录账号（凭据保存在同一个账号文件的 Bedrock 分区中）。</summary>
    public sealed class BedrockAccount
    {
        public string Gamertag { get; set; }
        public string Xuid { get; set; }
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public long ExpiresUtcTicks { get; set; }

        /// <summary>Owned / NotOwned / Unknown。只在登录时检查一次，刷新 MSA 令牌不会改变它。</summary>
        public string BedrockEntitlement { get; set; }

        public DateTime ExpiresUtc
        {
            get { return new DateTime(ExpiresUtcTicks, DateTimeKind.Utc); }
            set { ExpiresUtcTicks = value.ToUniversalTime().Ticks; }
        }

        public bool IsExpiredSoon
        {
            get { return ExpiresUtc <= DateTime.UtcNow.AddMinutes(5); }
        }
    }

    /// <summary>
    /// 独立基岩版账号（设备码登录）的存储。
    /// 优先写入同一账号的 Microsoft 角色文件 Bedrock 分区；找不到对应账号时，
    /// 写到 Roles\Bedrock 下的独立账号文件。离线 Java 账号保存在
    /// Roles\{uuid}\config.json（明文），Microsoft 账号文件仍保持 DPAPI 加密；
    /// Java 账号继续使用根级字段，只追加一个可选的 Bedrock 对象。
    /// </summary>
    public static class BedrockAccountStore
    {
        private const string LegacyEntropyText = "JerryCraft.Launcher.Bedrock.Account.v1";

        public static string StoreDirectory
        {
            get { return Path.Combine(App.rolePath, "Bedrock"); }
        }

        public static BedrockAccount Load(ILog log = null)
        {
            MigrateLegacyAppDataFile(log);

            Role role = RoleManager.Roles.FirstOrDefault(r => r.IsMicrosoft && HasManualTokens(r.Bedrock));
            if (role != null) return role.Bedrock;

            try
            {
                if (Directory.Exists(StoreDirectory))
                {
                    foreach (string file in Directory.GetFiles(StoreDirectory, "*.json",
                                 SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            string json = SecureStorage.ReadAllTextWithMigration(file);
                            if (string.IsNullOrEmpty(json)) continue;
                            Role onlyBedrock = new JavaScriptSerializer().Deserialize<Role>(json);
                            if (onlyBedrock != null && HasManualTokens(onlyBedrock.Bedrock))
                                return onlyBedrock.Bedrock;
                        }
                        catch (Exception ex)
                        {
                            if (log != null) log.Warn("读取独立基岩版账号失败：" + file + "，" + ex.Message);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (log != null) log.Warn("扫描独立基岩版账号失败：" + ex.Message);
            }

            return null;
        }

        public static void Save(BedrockAccount account, ILog log = null)
        {
            if (account == null) throw new ArgumentNullException("account");

            Role role = null;
            if (!string.IsNullOrEmpty(account.Xuid))
            {
                role = RoleManager.Roles.FirstOrDefault(r =>
                    r.IsMicrosoft && string.Equals(r.Xuid, account.Xuid, StringComparison.OrdinalIgnoreCase));
            }

            if (role != null)
            {
                role.Xuid = account.Xuid;
                if (role.Bedrock == null) role.Bedrock = new BedrockAccount();
                CopyCredentials(role.Bedrock, account);
                RoleManager.SaveRole(role);
                return;
            }

            Directory.CreateDirectory(StoreDirectory);
            string id = SanitizeId(account.Xuid);
            string path = Path.Combine(StoreDirectory, id + ".json");
            var documentRole = new Role
            {
                Uuid = "bedrock-" + id,
                Type = "Bedrock",
                Xuid = account.Xuid,
                Bedrock = Clone(account)
            };
            SecureStorage.WriteAllTextEncrypted(path, new JavaScriptSerializer().Serialize(documentRole));
        }

        public static void Clear()
        {
            foreach (Role role in RoleManager.Roles.ToList())
            {
                if (!role.IsMicrosoft || !HasManualTokens(role.Bedrock)) continue;
                role.Bedrock.AccessToken = null;
                role.Bedrock.RefreshToken = null;
                role.Bedrock.ExpiresUtcTicks = 0;
                try { RoleManager.SaveRole(role); }
                catch (Exception) { }
            }

            try
            {
                if (Directory.Exists(StoreDirectory))
                {
                    foreach (string file in Directory.GetFiles(StoreDirectory, "*.json"))
                        File.Delete(file);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static bool HasManualTokens(BedrockAccount account)
        {
            return account != null &&
                   (!string.IsNullOrEmpty(account.RefreshToken) || !string.IsNullOrEmpty(account.AccessToken));
        }

        private static void CopyCredentials(BedrockAccount target, BedrockAccount source)
        {
            target.Gamertag = source.Gamertag;
            target.Xuid = source.Xuid;
            target.AccessToken = source.AccessToken;
            target.RefreshToken = source.RefreshToken;
            target.ExpiresUtcTicks = source.ExpiresUtcTicks;
            target.BedrockEntitlement = source.BedrockEntitlement;
        }

        private static BedrockAccount Clone(BedrockAccount source)
        {
            var copy = new BedrockAccount();
            CopyCredentials(copy, source);
            return copy;
        }

        private static string SanitizeId(string value)
        {
            if (string.IsNullOrEmpty(value)) return Guid.NewGuid().ToString("N");
            var builder = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') builder.Append(c);
            }
            return builder.Length == 0 ? Guid.NewGuid().ToString("N") : builder.ToString();
        }

        /// <summary>把上一版写在 AppData 的独立基岩版凭据迁入 Roles 后删除旧文件。</summary>
        private static void MigrateLegacyAppDataFile(ILog log)
        {
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string legacyPath = Path.Combine(appData, "JerryCraft", "Launcher", "Accounts",
                    "bedrock-account.dat");
                if (!File.Exists(legacyPath)) return;

                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(legacyPath),
                    Encoding.UTF8.GetBytes(LegacyEntropyText), DataProtectionScope.CurrentUser);
                BedrockAccount account;
                try
                {
                    account = new JavaScriptSerializer().Deserialize<BedrockAccount>(
                        Encoding.UTF8.GetString(plain));
                }
                finally
                {
                    Array.Clear(plain, 0, plain.Length);
                }
                if (account == null || string.IsNullOrEmpty(account.RefreshToken)) return;

                Save(account, log);
                File.Delete(legacyPath);
                if (log != null) log.Info("已将 AppData 中的基岩版账号迁移到账号目录。");
            }
            catch (Exception ex)
            {
                if (log != null) log.Warn("迁移旧版 AppData 基岩版账号失败：" + ex.Message);
            }
        }
    }
}
