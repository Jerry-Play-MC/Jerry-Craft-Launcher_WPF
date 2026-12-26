using Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Languages;
using System;
using System.Collections;               // ★ IList / IDictionary 相关
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using static Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>缓存的 Microsoft 登录凭据已经失效（密码更改、令牌过期或被撤销），必须重新登录。</summary>
    public class MinecraftAuthReLoginException : Exception
    {
        public MinecraftAuthReLoginException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>Microsoft 登录成功，但该账户没有可用的 Minecraft Java 版档案/游戏许可。</summary>
    public class MinecraftNotOwnedException : Exception
    {
        public MinecraftNotOwnedException(string message, Exception inner = null) : base(message, inner) { }
    }

    public class MinecraftAuthenticator
    {
        static MinecraftAuthenticator()
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
        }

        // ========== 硬编码配置 ==========
        private const string DEFAULT_CLIENT_ID = "04bc9a34-3d65-4526-9201-28bca0c4bef7";
        private static readonly string[] DEFAULT_SCOPES = new[] { "XboxLive.signin", "offline_access" };

        // 网络请求超时（毫秒）
        private const int HTTP_TIMEOUT_MS = 15000;

        private readonly string _clientId;
        private readonly string[] _scopes;
        private readonly string _clientToken;

        public Action<string, string> OnUserCodeReceived { get; set; }

        public MinecraftAuthenticator() : this(DEFAULT_CLIENT_ID, DEFAULT_SCOPES) { }

        public MinecraftAuthenticator(string clientId, string[] scopes = null)
        {
            if (string.IsNullOrEmpty(clientId))
                throw new ArgumentNullException(nameof(clientId));

            _clientId = clientId;
            _scopes = scopes ?? DEFAULT_SCOPES;
            _clientToken = Guid.NewGuid().ToString("N");
        }

        // ========== 公开方法 ==========

        public string AuthenticateAndSave()
        {
            return AuthenticateAndSave(null);
        }

        public string AuthenticateAndSave(string filePath = null)
        {
            recordLog(LogLevel.Info, "========== 开始认证流程 ==========");
            DeviceAuthResult azureResult = GetAzureTokenByDeviceCode();

            try
            {
                recordLog(LogLevel.Info, "[认证] 正在将 Azure Token 交换为 Minecraft Token...");
                MinecraftAuthResult mcResult = ExchangeToMinecraft(azureResult.access_token);

                string targetPath = filePath;
                if (string.IsNullOrEmpty(targetPath))
                    targetPath = GetDefaultAccountPath(mcResult.Uuid, mcResult.Username);

                SaveAccount(targetPath, mcResult, azureResult.refresh_token);
                recordLog(LogLevel.Info, "[认证] 成功！账号已保存至: " + targetPath);
                return targetPath;
            }
            catch (MinecraftNotOwnedException ex)
            {
                // 账户未购买 Minecraft / 尚未生成 Java 档案：只在这种情况下暂存刷新令牌，
                // 并明确抛出错误让用户看到；绝不能把其他登录失败伪装成“等待 Mojang 审核”。
                recordLog(LogLevel.Error, "[认证错误] 该账户没有可用的 Minecraft Java 版档案: " + ex.Message);
                try { CacheAzureRefreshTokenOnly(azureResult.refresh_token); }
                catch (Exception cacheEx) { recordLog(LogLevel.Warn, "[认证] 暂存刷新令牌失败: " + cacheEx.Message); }
                throw new MinecraftNotOwnedException(
                    LanguageManager.Get("Auth.NotOwned") + "\n" + LanguageManager.Get("Auth.NotOwnedCacheSaved"), ex);
            }
        }

        public string CompleteLoginFromCache(string cacheFilePath)
        {
            recordLog(LogLevel.Info, "[缓存登录] 开始，缓存文件: " + cacheFilePath);
            if (!File.Exists(cacheFilePath))
                throw new FileNotFoundException(LanguageManager.Get("Auth.CacheMissing"), cacheFilePath);

            string json = SecureStorage.ReadAllTextWithMigration(cacheFilePath);
            if (string.IsNullOrEmpty(json))
                throw new Exception(LanguageManager.Get("Auth.CacheCorrupted"));
            var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            string refreshToken = data["refreshToken"].ToString();

            try
            {
                RefreshAzureToken(refreshToken, out string newAccessToken, out string newRefreshToken);
                MinecraftAuthResult mcResult = ExchangeToMinecraft(newAccessToken);
                string userPath = GetDefaultAccountPath(mcResult.Uuid, mcResult.Username);
                SaveAccount(userPath, mcResult, newRefreshToken);
                try { File.Delete(cacheFilePath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Roles/MinecraftAuthenticator.cs:112");
 }
                recordLog(LogLevel.Info, "[缓存登录] 完成，账号路径: " + userPath);
                return userPath;
            }
            catch (MinecraftAuthReLoginException)
            {
                // 缓存的刷新令牌已失效（例如账户改密码），删除过期缓存避免每次启动都被提示重试。
                try { File.Delete(cacheFilePath); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Roles/MinecraftAuthenticator.cs:119");
 }
                throw;
            }
        }

        public string CacheAzureCredentialsOnly()
        {
            DeviceAuthResult azureResult = GetAzureTokenByDeviceCode();
            return SaveCache(azureResult.refresh_token);
        }

        // ========== 私有辅助 ==========

        /// <summary>
        /// ★ 从 JavaScriptSerializer 反序列化出来的 result 中，
        ///   提取 DisplayClaims.xui[0] 里指定字段（如 uhs、xid）的值。
        ///   关键点：JavaScriptSerializer 把 JSON 数组反序列化成 ArrayList，
        ///   它只实现 IList，不实现 object[]。所以必须用 IList / IDictionary 接口接收。
        /// </summary>
        private static string ExtractFromDisplayClaims(
            Dictionary<string, object> result, string key)
        {
            if (result == null || !result.ContainsKey("DisplayClaims"))
                return null;

            // 1. DisplayClaims → 用 IDictionary 接口接收
            var displayClaims = result["DisplayClaims"] as IDictionary<string, object>;
            if (displayClaims == null || !displayClaims.ContainsKey("xui"))
                return null;

            // 2. xui → JavaScriptSerializer 返回的是 ArrayList，用 IList 接口接收
            //    这行是修复的关键：as object[] 会返回 null，as IList 才能拿到
            var xuiList = displayClaims["xui"] as IList;
            if (xuiList == null || xuiList.Count == 0)
                return null;

            // 3. xui[0] → 用 IDictionary 接口接收
            var xui = xuiList[0] as IDictionary<string, object>;
            if (xui == null || !xui.ContainsKey(key))
                return null;

            var value = xui[key];
            return value == null ? null : value.ToString();
        }

        private string CacheAzureRefreshTokenOnly(string refreshToken)
        {
            return SaveCache(refreshToken);
        }

        /// <summary>
        /// 用现有的 Azure access_token 走一遍 Xbox Live -> XSTS -> Minecraft 交换，
        /// 返回新的 Minecraft 令牌和档案信息。供 App 层刷新过期令牌时调用。
        /// </summary>
        public MinecraftAuthResult RefreshToMinecraft(string azureAccessToken)
        {
            return ExchangeToMinecraft(azureAccessToken);
        }

        private string SaveCache(string refreshToken)
        {
            string cacheDir = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "Launcher Setting", "AzureCache");
            Directory.CreateDirectory(cacheDir);
            string filePath = Path.Combine(cacheDir, "pending_refresh_token.cache");

            var cacheObj = new
            {
                refreshToken = refreshToken,
                createdUtc = DateTime.UtcNow.ToString("o"),
                status = "pending_mojang_approval"
            };

            string json = new JavaScriptSerializer().Serialize(cacheObj);
            SecureStorage.WriteAllTextEncrypted(filePath, json);
            recordLog(LogLevel.Info, "[缓存] 已保存待审核刷新令牌到: " + filePath);
            return filePath;
        }

        private string GetDefaultAccountPath(string uuid, string username)
        {
            string folder = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "Launcher Setting", "Roles", "Microsoft");
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, uuid + ".json");
        }

        public void RefreshAzureToken(string refreshToken, out string accessToken, out string newRefreshToken)
        {
            const string tokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
            string postData = "client_id=" + Uri.EscapeDataString(_clientId) +
                              "&refresh_token=" + Uri.EscapeDataString(refreshToken) +
                              "&grant_type=refresh_token" +
                              "&scope=" + Uri.EscapeDataString(string.Join(" ", _scopes));

            recordLog(LogLevel.Info, "[刷新 Azure Token] 请求中...");
            string json;
            try
            {
                json = PostForm(tokenUrl, postData);
            }
            catch (Exception ex)
            {
                if (IsReLoginRequiredError(ex.Message))
                    throw new MinecraftAuthReLoginException(LanguageManager.Get("Auth.PasswordChanged"), ex);
                throw;
            }
            var result = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            if (result.ContainsKey("error"))
            {
                string errorCode = Convert.ToString(result["error"]) ?? "";
                string errorDesc = result.ContainsKey("error_description")
                    ? Convert.ToString(result["error_description"]) : "";
                if (IsReLoginRequiredError(errorCode + " " + errorDesc))
                    throw new MinecraftAuthReLoginException(LanguageManager.Get("Auth.PasswordChanged"));
                throw new Exception(string.Format(LanguageManager.Get("Auth.RefreshFailed"), errorCode, errorDesc));
            }

            accessToken = result["access_token"].ToString();
            newRefreshToken = result.ContainsKey("refresh_token")
                ? result["refresh_token"].ToString()
                : refreshToken;
            recordLog(LogLevel.Info, "[刷新 Azure Token] 成功");
        }

        private static bool IsReLoginRequiredError(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string lower = text.ToLowerInvariant();
            return lower.Contains("invalid_grant") ||
                   lower.Contains("interaction_required") ||
                   lower.Contains("login_required") ||
                   lower.Contains("consent_required") ||
                   lower.Contains("aadsts70000") ||
                   lower.Contains("aadsts50173") ||
                   lower.Contains("aadsts70008") ||
                   lower.Contains("aadsts700082") ||
                   lower.Contains("token has expired or was revoked") ||
                   lower.Contains("refresh token has expired");
        }

        private DeviceAuthResult GetAzureTokenByDeviceCode()
        {
            const string deviceCodeUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
            const string tokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";

            string deviceData = "client_id=" + Uri.EscapeDataString(_clientId) +
                                "&scope=" + Uri.EscapeDataString(string.Join(" ", _scopes));

            recordLog(LogLevel.Info, "[设备代码] 请求设备代码...");
            string deviceJson;
            try { deviceJson = PostForm(deviceCodeUrl, deviceData); }
            catch (Exception ex) { throw new Exception(string.Format(LanguageManager.Get("Auth.DeviceCodeFailed"), ex.Message), ex); }

            var deviceInfo = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(deviceJson);

            string deviceCode = deviceInfo["device_code"].ToString();
            string userCode = deviceInfo["user_code"].ToString();
            string verificationUri = deviceInfo["verification_uri"].ToString();
            int interval = Convert.ToInt32(deviceInfo["interval"]);
            int expiresIn = Convert.ToInt32(deviceInfo["expires_in"]);

            recordLog(LogLevel.Info, "[设备代码] 获取成功，UserCode: " + userCode);

            try { System.Diagnostics.Process.Start(verificationUri); } catch (Exception __jclEx) {
    global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Roles/MinecraftAuthenticator.cs:285");
 }

            if (OnUserCodeReceived != null)
                OnUserCodeReceived(userCode, verificationUri);

            var startTime = DateTime.UtcNow;
            while ((DateTime.UtcNow - startTime).TotalSeconds < expiresIn)
            {
                string tokenData = "client_id=" + Uri.EscapeDataString(_clientId) +
                                   "&device_code=" + Uri.EscapeDataString(deviceCode) +
                                   "&grant_type=urn:ietf:params:oauth:grant-type:device_code";

                try
                {
                    string tokenJson = PostForm(tokenUrl, tokenData);
                    var result = new JavaScriptSerializer().Deserialize<DeviceAuthResult>(tokenJson);
                    if (!string.IsNullOrEmpty(result.access_token))
                    {
                        recordLog(LogLevel.Info, "[设备代码] 用户已在浏览器完成授权，成功获取 Azure Token");
                        return result;
                    }
                }
                catch (Exception ex)
                {
                    int statusCode = 0;
                    var webEx = ex.InnerException as WebException;
                    if (webEx?.Response is HttpWebResponse response)
                        statusCode = (int)response.StatusCode;
                    else
                    {
                        var match = System.Text.RegularExpressions.Regex.Match(
                            ex.Message, @"HTTP\s+(\d+)");
                        if (match.Success) statusCode = int.Parse(match.Groups[1].Value);
                    }

                    if (statusCode == 400 && ex.Message.Contains("authorization_pending"))
                    {
                        System.Threading.Thread.Sleep(interval * 1000);
                        continue;
                    }
                    else if (statusCode == 429)
                    {
                        interval += 5;
                        System.Threading.Thread.Sleep(interval * 1000);
                        continue;
                    }
                    else if (statusCode == 400 && ex.Message.IndexOf("authorization_declined", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new Exception(LanguageManager.Get("Auth.LoginDeclined"), ex);
                    }
                    else if (statusCode == 400 && ex.Message.IndexOf("expired_token", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        throw new Exception(LanguageManager.Get("Auth.CodeExpired"), ex);
                    }
                    else throw;
                }
            }
            throw new TimeoutException(LanguageManager.Get("Auth.Timeout"));
        }

        private MinecraftAuthResult ExchangeToMinecraft(string azureAccessToken)
        {
            recordLog(LogLevel.Info, "[交换] 开始 Xbox Live -> XSTS -> Minecraft 令牌交换");
            recordLog(LogLevel.Info, "[交换] Azure Token 已获取（已隐藏）");

            string xblToken = GetXboxLiveToken(azureAccessToken, out string xuid);
            recordLog(LogLevel.Info, "[交换] XBL Token 获取成功, XUID: " + (xuid ?? "(无)"));

            string xstsToken = GetXSTSToken(xblToken, out string userHash);
            recordLog(LogLevel.Info, "[交换] XSTS Token 获取成功, UserHash: " + (userHash ?? "(无)"));

            string mcToken = GetMinecraftToken(xstsToken, userHash);
            recordLog(LogLevel.Info, "[交换] Minecraft Token 获取成功");

            var profile = GetMinecraftProfile(mcToken);
            profile.Xuid = xuid;
            recordLog(LogLevel.Info, "[交换] Minecraft 档案获取成功: " + profile.Username + " (xxx)");
            return profile;
        }

        private string GetXboxLiveToken(string azureToken, out string xuid)
        {
            xuid = null;
            var payload = new Dictionary<string, object>();
            var properties = new Dictionary<string, object>();
            properties.Add("AuthMethod", "RPS");
            properties.Add("SiteName", "user.auth.xboxlive.com");
            properties.Add("RpsTicket", "d=" + azureToken);
            payload.Add("Properties", properties);
            payload.Add("RelyingParty", "http://auth.xboxlive.com");
            payload.Add("TokenType", "JWT");

            recordLog(LogLevel.Info, "[XBL] 请求 Xbox Live Token...");
            string json = PostJson("https://user.auth.xboxlive.com/user/authenticate", payload);
            var result = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);

            // ★ 用接口版辅助方法提取 XUID（XBL 响应里通常没有 xid，返回 null 也无妨）
            xuid = ExtractFromDisplayClaims(result, "xid");

            recordLog(LogLevel.Info, "[XBL] 响应成功, XUID: xxx");
            return result["Token"].ToString();
        }

        private string GetXSTSToken(string xblToken, out string userHash)
        {
            userHash = null;
            var payload = new Dictionary<string, object>();
            var properties = new Dictionary<string, object>();
            properties.Add("SandboxId", "RETAIL");
            properties.Add("UserTokens", new string[] { xblToken });
            payload.Add("Properties", properties);
            payload.Add("RelyingParty", "rp://api.minecraftservices.com/");
            payload.Add("TokenType", "JWT");

            recordLog(LogLevel.Info, "[XSTS] 请求 XSTS Token，RelyingParty: rp://api.minecraftservices.com/");
            string json = PostJson("https://xsts.auth.xboxlive.com/xsts/authorize", payload);
            var result = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);

            if (result.ContainsKey("XErr"))
            {
                string err = result["XErr"].ToString();
                recordLog(LogLevel.Error, "[XSTS] 发生错误，XErr: " + err);
                switch (err)
                {
                    case "2148916222":
                        throw new Exception(LanguageManager.Get("Auth.AgeVerification"));
                    case "2148916233":
                        throw new MinecraftNotOwnedException(LanguageManager.Get("Auth.XboxNoProfileOrNotOwned"));
                    case "2148916234":
                        throw new Exception(LanguageManager.Get("Auth.TermsNotAccepted"));
                    case "2148916235":
                        throw new Exception(LanguageManager.Get("Auth.RegionUnsupported"));
                    case "2148916236":
                    case "2148916237":
                        throw new Exception(LanguageManager.Get("Auth.AdultVerify"));
                    case "2148916238":
                        throw new Exception(LanguageManager.Get("Auth.ChildAccount"));
                    case "2148916227":
                        throw new Exception(LanguageManager.Get("Auth.AccountSuspended"));
                    case "2148916229":
                        throw new Exception(LanguageManager.Get("Auth.OnlineRestricted"));
                    default:
                        throw new Exception(string.Format(LanguageManager.Get("Auth.XstsError"), err));
                }
            }

            // ★ 用接口版辅助方法提取 UserHash（uhs）
            userHash = ExtractFromDisplayClaims(result, "uhs");

            if (string.IsNullOrEmpty(userHash))
                recordLog(LogLevel.Warn, "[XSTS] 警告：未能解析到 UserHash！原始响应: " + json);

            recordLog(LogLevel.Info, "[XSTS] 响应成功，Token 已获取，UserHash: xxx");
            return result["Token"].ToString();
        }

        private string GetMinecraftToken(string xstsToken, string userHash)
        {
            var payload = new Dictionary<string, object>();
            // ★ 正确格式：XBL3.0 x=<UserHash>;<XSTS_Token>
            payload.Add("identityToken", "XBL3.0 x=" + userHash + ";" + xstsToken);

            recordLog(LogLevel.Info, "[MC登录] 请求 Minecraft Token，UserHash: xxx");
            string json = PostJson("https://api.minecraftservices.com/authentication/login_with_xbox", payload);
            var result = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);

            if (result.ContainsKey("access_token"))
            {
                recordLog(LogLevel.Info, "[MC登录] 响应成功，拿到 Minecraft AccessToken");
                return result["access_token"].ToString();
            }
            else
            {
                recordLog(LogLevel.Error, "[MC登录] 响应异常: " + json);
                throw new Exception("Minecraft 登录失败，未返回 access_token。响应: " + json);
            }
        }

        private MinecraftAuthResult GetMinecraftProfile(string mcToken)
        {
            recordLog(LogLevel.Info, "[档案] 请求 Minecraft 档案...");
            var request = (HttpWebRequest)WebRequest.Create("https://api.minecraftservices.com/minecraft/profile");
            request.Method = "GET";
            request.Headers["Authorization"] = "Bearer " + mcToken;
            request.Timeout = HTTP_TIMEOUT_MS;
            request.ReadWriteTimeout = HTTP_TIMEOUT_MS;

            recordLog(LogLevel.Info, "[HTTP GET] GET https://api.minecraftservices.com/minecraft/profile");
            recordLog(LogLevel.Info, "[HTTP GET] 请求头 Authorization: Bearer xxx");

            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var stream = response.GetResponseStream())
                using (var reader = new StreamReader(stream))
                {
                    string json = reader.ReadToEnd();
                    recordLog(LogLevel.Info, "[HTTP GET] 响应成功，状态码: " + (int)response.StatusCode);
                    recordLog(LogLevel.Info, "[HTTP GET] 响应体: " + MaskSecretsForLog(json));
                    var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                    return new MinecraftAuthResult
                    {
                        AccessToken = mcToken,
                        Uuid = data["id"].ToString(),
                        Username = data["name"].ToString()
                    };
                }
            }
            catch (WebException ex)
            {
                int statusCode = 0;
                string responseBody = null;
                if (ex.Response != null)
                {
                    try
                    {
                        statusCode = (int)((HttpWebResponse)ex.Response).StatusCode;
                        using (var stream = ex.Response.GetResponseStream())
                        using (var reader = new StreamReader(stream))
                            responseBody = reader.ReadToEnd();
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Roles/MinecraftAuthenticator.cs:506");
 }
                }
                recordLog(LogLevel.Error, "[档案] 获取失败，HTTP " + statusCode + ": " + (responseBody ?? ex.Message));

                if (statusCode == 404)
                    throw new MinecraftNotOwnedException(LanguageManager.Get("Auth.NotOwned"), ex);
                if (statusCode == 429)
                    throw new Exception(LanguageManager.Get("Auth.RateLimited"), ex);
                if (statusCode >= 500)
                    throw new Exception(LanguageManager.Get("Auth.ServiceUnavailable"), ex);
                if (statusCode == 401 || statusCode == 403)
                    throw new Exception(LanguageManager.Get("Auth.ProfileForbidden"), ex);
                if (statusCode == 0)
                    throw new Exception(LanguageManager.Get("Auth.NetworkFailed"), ex);
                throw new Exception("获取 Minecraft 档案失败（HTTP " + statusCode + "）", ex);
            }
        }

        private void SaveAccount(string filePath, MinecraftAuthResult mcResult, string refreshToken)
        {
            var accountObj = new
            {
                accessToken = mcResult.AccessToken,
                refreshToken = refreshToken,
                clientToken = _clientToken,
                uuid = mcResult.Uuid,
                username = mcResult.Username,
                xuid = mcResult.Xuid,
                type = "Microsoft",
                userProperties = new { }
            };
            string json = new JavaScriptSerializer().Serialize(accountObj);
            SecureStorage.WriteAllTextEncrypted(filePath, json);
        }

        // ----- HTTP 辅助 -----

        // 完整打印请求体与响应体
        private string PostForm(string url, string formData)
        {
            recordLog(LogLevel.Info, "[HTTP Form] POST " + url);
            recordLog(LogLevel.Info, "[HTTP Form] 请求体: " + MaskSecretsForLog(formData));

            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "POST";
            request.ContentType = "application/x-www-form-urlencoded";
            request.UserAgent = "MinecraftLauncher/1.0";
            request.Timeout = HTTP_TIMEOUT_MS;
            request.ReadWriteTimeout = HTTP_TIMEOUT_MS;
            byte[] data = Encoding.UTF8.GetBytes(formData);
            request.ContentLength = data.Length;
            try
            {
                using (var stream = request.GetRequestStream())
                    stream.Write(data, 0, data.Length);
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var stream = response.GetResponseStream())
                using (var reader = new StreamReader(stream))
                {
                    string resp = reader.ReadToEnd();
                    recordLog(LogLevel.Info, "[HTTP Form] 响应成功，状态码: " + (int)response.StatusCode);
                    recordLog(LogLevel.Info, "[HTTP Form] 响应体: " + MaskSecretsForLog(resp));
                    return resp;
                }
            }
            catch (WebException ex)
            {
                int statusCode = 0;
                string responseBody = null;
                if (ex.Response != null)
                {
                    statusCode = (int)((HttpWebResponse)ex.Response).StatusCode;
                    try
                    {
                        using (var stream = ex.Response.GetResponseStream())
                            if (stream != null && stream.CanRead)
                                using (var reader = new StreamReader(stream))
                                    responseBody = reader.ReadToEnd();
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Roles/MinecraftAuthenticator.cs:585");
 }
                }
                recordLog(LogLevel.Info, "[HTTP Form] 请求失败! HTTP " + statusCode);
                recordLog(LogLevel.Info, "[HTTP Form] 失败响应体: " + MaskSecretsForLog(responseBody ?? "(无)"));
                if (statusCode == 0) throw new Exception(LanguageManager.Get("Auth.NetworkFailed"), ex);
                if (statusCode == 429) throw new Exception(LanguageManager.Get("Auth.RateLimited"), ex);
                if (statusCode >= 500) throw new Exception(LanguageManager.Get("Auth.ServiceUnavailable"), ex);
                throw new Exception(
                    string.Format(LanguageManager.Get("Auth.PostFailed"), url, statusCode) +
                    (responseBody != null ? ": " + responseBody : ""), ex);
            }
        }

        // 完整打印请求体与响应体
        private string PostJson(string url, object payload)
        {
            string jsonData = new JavaScriptSerializer().Serialize(payload);
            recordLog(LogLevel.Info, "[HTTP JSON] POST " + url);
            recordLog(LogLevel.Info, "[HTTP JSON] 请求体: " + MaskSecretsForLog(jsonData));

            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "POST";
            request.ContentType = "application/json";
            request.UserAgent = "MinecraftLauncher/1.0";
            request.Timeout = HTTP_TIMEOUT_MS;
            request.ReadWriteTimeout = HTTP_TIMEOUT_MS;
            byte[] data = Encoding.UTF8.GetBytes(jsonData);
            request.ContentLength = data.Length;
            try
            {
                using (var stream = request.GetRequestStream())
                    stream.Write(data, 0, data.Length);
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var stream = response.GetResponseStream())
                using (var reader = new StreamReader(stream))
                {
                    string resp = reader.ReadToEnd();
                    recordLog(LogLevel.Info, "[HTTP JSON] 响应成功，状态码: " + (int)response.StatusCode);
                    recordLog(LogLevel.Info, "[HTTP JSON] 响应体: " + MaskSecretsForLog(resp));
                    return resp;
                }
            }
            catch (WebException ex)
            {
                int statusCode = 0;
                string responseBody = null;
                if (ex.Response != null)
                {
                    statusCode = (int)((HttpWebResponse)ex.Response).StatusCode;
                    try
                    {
                        using (var stream = ex.Response.GetResponseStream())
                            if (stream != null && stream.CanRead)
                                using (var reader = new StreamReader(stream))
                                    responseBody = reader.ReadToEnd();
                    }
                    catch (Exception __jclEx) {
                        global::Jerry_Craft_Launcher.NET_Framework_4._5_WPF.App.AppLog.RecordCaught(__jclEx, "Java/Roles/MinecraftAuthenticator.cs:641");
 }
                }
                recordLog(LogLevel.Error, "[HTTP JSON] 请求失败! HTTP " + statusCode);
                recordLog(LogLevel.Error, "[HTTP JSON] 失败响应体: " + MaskSecretsForLog(responseBody ?? "(无)"));
                // XSTS 的账号限制信息通过 HTTP 401 响应体的 XErr 返回，不能直接当成普通网络错误。
                if (url.IndexOf("xsts.auth.xboxlive.com", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    responseBody != null &&
                    responseBody.IndexOf("\"XErr\"", StringComparison.OrdinalIgnoreCase) >= 0)
                    return responseBody;
                if (statusCode == 0) throw new Exception(LanguageManager.Get("Auth.NetworkFailed"), ex);
                if (statusCode == 429) throw new Exception(LanguageManager.Get("Auth.RateLimited"), ex);
                if (statusCode >= 500) throw new Exception(LanguageManager.Get("Auth.ServiceUnavailable"), ex);
                throw new Exception(
                    string.Format(LanguageManager.Get("Auth.PostFailed"), url, statusCode) +
                    (responseBody != null ? ": " + responseBody : ""), ex);
            }
        }

        /// <summary>日志脱敏：替换 JSON/form 中的 access_token、refresh_token、identityToken 等。</summary>
        private static string MaskSecretsForLog(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            try
            {
                string[] keys = { "access_token", "refresh_token", "id_token", "identityToken",
                                  "RpsTicket", "UserTokens", "Token", "client_secret" };
                foreach (string key in keys)
                {
                    string arrayPattern = "\"?" + Regex.Escape(key) + "\"?\\s*:\\s*\\[[^\\]]*\\]";
                    text = Regex.Replace(text, arrayPattern, "\"" + key + "\":[xxx]", RegexOptions.IgnoreCase);
                    string stringPattern = "\"?" + Regex.Escape(key) + "\"?\\s*:\\s*\"[^\"]*\"";
                    text = Regex.Replace(text, stringPattern, "\"" + key + "\":\"xxx\"", RegexOptions.IgnoreCase);
                }
                text = Regex.Replace(text, @"(?i)\b(refresh_token|access_token|id_token|device_code|client_secret)=([^&\s]+)",
                    "$1=xxx");
                text = Regex.Replace(text, @"(?i)Bearer\s+[A-Za-z0-9._\-]+", "Bearer xxx");
                return text;
            }
            catch (Exception ex) { return "[日志脱敏失败: " + ex.Message + "]"; }
        }

        // ----- 内部类 -----
        private class DeviceAuthResult
        {
            public string access_token { get; set; }
            public string refresh_token { get; set; }
            public string id_token { get; set; }
            public int expires_in { get; set; }
            public string scope { get; set; }
            public string token_type { get; set; }
        }
    }

    // ★ 从嵌套 private 提升为顶层 public，便于 App 层调用
    public class MinecraftAuthResult
    {
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public string Uuid { get; set; }
        public string Username { get; set; }
        public string Xuid { get; set; }
    }
}
