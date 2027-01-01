using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using JerryCraft.Bedrock.Gdk;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public sealed class BedrockAuthException : Exception
    {
        public BedrockAuthException(string message) : base(message) { }
        public BedrockAuthException(string message, Exception inner) : base(message, inner) { }
    }

    public sealed class BedrockDeviceCodeInfo
    {
        public string DeviceCode { get; set; }
        public string UserCode { get; set; }
        public string VerificationUri { get; set; }
        public int IntervalSeconds { get; set; }
        public int ExpiresInSeconds { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// 从当前 Java 版 Microsoft 账号自动派生出的基岩版登录会话。
    /// 复用该 Microsoft 账号的 Azure 刷新令牌，通过标准 Xbox/XSTS 链取得各服务票据。
    /// </summary>
    public sealed class BedrockLinkedSession
    {
        public string Gamertag { get; set; }
        public string Xuid { get; set; }
        public string BedrockEntitlement { get; set; }
        public byte[] SessionPayload { get; set; }
        public DateTime ExpiresUtc { get; set; }
    }

    /// <summary>
    /// 基岩版 Xbox 登录与账号会话生成。
    ///
    /// 登录链：MSA 设备码授权 → 设备证明密钥（ECDSA P-256）→ device/user/SISU 令牌。
    /// 启动链：把 Hook 需要的令牌整理成 Portal.XUserHook 的 session JSON，经一次性命名管道注入。
    /// 令牌只在本机 DPAPI 保护存储中保存 MSA access/refresh token；Xbox/SISU 令牌每次启动重新获取。
    /// </summary>
    public static class BedrockAuthService
    {
        private const string ClientId = "0000000048183522";
        private const string AzureClientId = "04bc9a34-3d65-4526-9201-28bca0c4bef7";
        private const string OAuthScope = "service::user.auth.xboxlive.com::MBI_SSL";
        private const string AzureTokenEndpoint = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
        private const string AzureOAuthScope = "XboxLive.signin offline_access";
        private const string ConnectEndpoint = "https://login.live.com/oauth20_connect.srf";
        private const string TokenEndpoint = "https://login.live.com/oauth20_token.srf";
        private const string DeviceAuthEndpoint = "https://device.auth.xboxlive.com/device/authenticate";
        private const string UserAuthEndpoint = "https://user.auth.xboxlive.com/user/authenticate";
        private const string XstsEndpoint = "https://xsts.auth.xboxlive.com/xsts/authorize";
        private const string SisEndpoint = "https://sisu.xboxlive.com/authorize";
        private const string MinecraftLoginEndpoint = "https://api.minecraftservices.com/authentication/login_with_xbox";
        private const string MinecraftEntitlementsEndpoint = "https://api.minecraftservices.com/entitlements/mcstore";
        private const string MinecraftServicesRelyingParty = "rp://api.minecraftservices.com/";
        private const string ProfileRelyingParty = "http://xboxlive.com";
        private const string PlayFabRelyingParty = "https://b980a380.minecraft.playfabapi.com/";
        private const string MultiplayerRelyingParty = "https://multiplayer.minecraft.net/";
        private const string RealmsRelyingParty = "https://pocket.realms.minecraft.net/";
        private const string LicensingRelyingParty = "http://licensing.xboxlive.com";
        private const string XboxUserAgent = "XAL Xbox Live Game (Windows; SDK; 1.0.0.0)";

        private static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            try { Net.EnsureTls12(); } catch { }
            var handler = new HttpClientHandler { AllowAutoRedirect = true };
            var client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(30);
            return client;
        }

        // ===================== 设备码登录 =====================

        public static async Task<BedrockDeviceCodeInfo> RequestDeviceCodeAsync(CancellationToken cancellationToken)
        {
            var form = new Dictionary<string, string>
            {
                { "client_id", ClientId },
                { "scope", OAuthScope },
                { "response_type", "device_code" }
            };
            Dictionary<string, object> response = await PostFormAsync(ConnectEndpoint, form, cancellationToken)
                .ConfigureAwait(false);
            EnsureOAuthSuccess(response, "申请设备码");

            var info = new BedrockDeviceCodeInfo
            {
                DeviceCode = RequiredString(response, "device_code"),
                UserCode = RequiredString(response, "user_code"),
                VerificationUri = OptionalString(response, "verification_uri"),
                IntervalSeconds = Math.Max(5, OptionalInt(response, "interval", 5)),
                ExpiresInSeconds = Math.Max(60, OptionalInt(response, "expires_in", 900)),
                Message = OptionalString(response, "message")
            };
            if (string.IsNullOrEmpty(info.VerificationUri))
                info.VerificationUri = "https://www.microsoft.com/link";
            return info;
        }

        public static async Task<BedrockAccount> PollForAccountAsync(BedrockDeviceCodeInfo code,
            CancellationToken cancellationToken)
        {
            if (code == null) throw new ArgumentNullException("code");
            int interval = Math.Max(5, code.IntervalSeconds);
            DateTime deadline = DateTime.UtcNow.AddSeconds(Math.Max(60, code.ExpiresInSeconds));

            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), cancellationToken).ConfigureAwait(false);
                Dictionary<string, object> token = await PostFormAsync(TokenEndpoint, new Dictionary<string, string>
                {
                    { "client_id", ClientId },
                    { "grant_type", "device_code" },
                    { "device_code", code.DeviceCode }
                }, cancellationToken, false).ConfigureAwait(false);

                string error = OptionalString(token, "error");
                if (!string.IsNullOrEmpty(error))
                {
                    if (error == "authorization_pending") continue;
                    if (error == "slow_down")
                    {
                        interval += 5;
                        continue;
                    }
                    if (error == "expired_token")
                        throw new BedrockAuthException("登录代码已经过期，请重新获取。");
                    string description = OptionalString(token, "error_description");
                    throw new BedrockAuthException("Microsoft 登录失败：" +
                                                   (string.IsNullOrEmpty(description) ? error : description));
                }

                BedrockAccount account = await CreateAccountAsync(token, cancellationToken).ConfigureAwait(false);
                return account;
            }

            throw new BedrockAuthException("等待 Microsoft 登录超时，请重试。");
        }

        public static async Task<BedrockAccount> RefreshAccountAsync(BedrockAccount account,
            CancellationToken cancellationToken)
        {
            if (account == null) throw new ArgumentNullException("account");
            if (string.IsNullOrWhiteSpace(account.RefreshToken))
                throw new BedrockAuthException("账号没有刷新令牌，请重新登录。");

            Dictionary<string, object> token = await PostFormAsync(TokenEndpoint, new Dictionary<string, string>
            {
                { "client_id", ClientId },
                { "scope", OAuthScope },
                { "grant_type", "refresh_token" },
                { "refresh_token", account.RefreshToken }
            }, cancellationToken, false).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(OptionalString(token, "error")))
            {
                throw new BedrockAuthException("登录已过期，请重新登录 Microsoft 账号。" +
                                               BuildOAuthErrorDetail(token));
            }

            BedrockAccount refreshed = await UpdateAccountFromTokenAsync(account, token, cancellationToken)
                .ConfigureAwait(false);
            return refreshed;
        }

        public static async Task<BedrockAccount> EnsureFreshAccountAsync(BedrockAccount account,
            CancellationToken cancellationToken)
        {
            if (account == null) throw new ArgumentNullException("account");
            if (!account.IsExpiredSoon) return account;
            BedrockAccount refreshed = await RefreshAccountAsync(account, cancellationToken).ConfigureAwait(false);
            BedrockAccountStore.Save(refreshed);
            return refreshed;
        }

        private static async Task<BedrockAccount> CreateAccountAsync(Dictionary<string, object> token,
            CancellationToken cancellationToken)
        {
            if (!string.IsNullOrEmpty(OptionalString(token, "error")))
                throw new BedrockAuthException("Microsoft 登录失败：" + BuildOAuthErrorDetail(token));

            var account = new BedrockAccount
            {
                AccessToken = RequiredString(token, "access_token"),
                RefreshToken = RequiredString(token, "refresh_token")
            };
            SetExpiry(account, token);
            account = await UpdateAccountFromTokenAsync(account, token, cancellationToken).ConfigureAwait(false);
            try
            {
                account.BedrockEntitlement = await CheckBedrockEntitlementAsync(account, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 授权查询只用于“没买就跳过会话注入”的优化，查询失败不能反过来阻止 Microsoft 登录。
                account.BedrockEntitlement = "Unknown";
            }
            return account;
        }

        private static async Task<BedrockAccount> UpdateAccountFromTokenAsync(BedrockAccount account,
            Dictionary<string, object> token, CancellationToken cancellationToken)
        {
            account.AccessToken = RequiredString(token, "access_token");
            string refresh = OptionalString(token, "refresh_token");
            if (!string.IsNullOrEmpty(refresh)) account.RefreshToken = refresh;
            SetExpiry(account, token);

            XboxSession session = await BuildXboxSessionAsync(account.AccessToken, cancellationToken).ConfigureAwait(false);
            account.Gamertag = session.Profile.Gamertag;
            account.Xuid = session.Profile.Xuid;
            return account;
        }

        private static void SetExpiry(BedrockAccount account, Dictionary<string, object> token)
        {
            int expiresIn = OptionalInt(token, "expires_in", 3600);
            account.ExpiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn));
        }

        // ===================== Xbox / SISU 会话 =====================

        private sealed class XboxTokenInfo
        {
            public string Token;
            public string NotAfter;
            public long ExpiresEpoch;
            public string Xuid;
            public string Gamertag;
            public string UserHash;
            public string AgeGroup;
            public string Privileges;
        }

        private sealed class XboxSession
        {
            public string DeviceId;
            public string EccPrivateBlobBase64;
            public XboxTokenInfo Profile;
            public XboxTokenInfo PlayFab;
            public XboxTokenInfo Multiplayer;
            public XboxTokenInfo Realms;
            public XboxTokenInfo Licensing;
        }

        private static async Task<XboxSession> BuildXboxSessionAsync(string msaAccessToken,
            CancellationToken cancellationToken)
        {
            using (DeviceIdentity identity = DeviceIdentity.Create())
            {
                var deviceRequest = new Dictionary<string, object>
                {
                    { "RelyingParty", "http://auth.xboxlive.com" },
                    { "TokenType", "JWT" },
                    { "Properties", new Dictionary<string, object>
                        {
                            { "AuthMethod", "ProofOfPossession" },
                            { "Id", identity.Id },
                            { "DeviceType", "Win32" },
                            { "Version", "10.0.22631" },
                            { "ProofKey", identity.ProofKey() }
                        }
                    }
                };
                Dictionary<string, object> deviceResponse = await PostXboxSignedAsync(identity,
                    DeviceAuthEndpoint, string.Empty, deviceRequest, "device-auth", cancellationToken)
                    .ConfigureAwait(false);
                XboxTokenInfo device = ParseToken(deviceResponse);

                Func<string, string, string, Task<XboxTokenInfo>> sisu = (relyingParty, stage, expectedRp) =>
                    AuthorizeSisuAsync(identity, "t=" + msaAccessToken, device.Token, relyingParty, expectedRp, stage,
                        cancellationToken);

                XboxTokenInfo profile = await sisu(ProfileRelyingParty, "sisu-profile", ProfileRelyingParty)
                    .ConfigureAwait(false);
                if (string.IsNullOrEmpty(profile.Gamertag) || string.IsNullOrEmpty(profile.Xuid))
                    throw new BedrockAuthException("Xbox 资料没有返回玩家名称或 XUID，无法建立登录会话。");

                XboxTokenInfo playFab = await sisu(PlayFabRelyingParty, "sisu-playfab", PlayFabRelyingParty)
                    .ConfigureAwait(false);
                XboxTokenInfo multiplayer = await sisu(MultiplayerRelyingParty, "sisu-multiplayer",
                    MultiplayerRelyingParty).ConfigureAwait(false);
                XboxTokenInfo realms = await sisu(RealmsRelyingParty, "sisu-realms", RealmsRelyingParty)
                    .ConfigureAwait(false);

                XboxTokenInfo licensing = null;
                try
                {
                    licensing = await sisu(LicensingRelyingParty, "sisu-licensing", LicensingRelyingParty)
                        .ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // 许可令牌是可选的；没有它仍可尝试本地游玩，只是在部分授权场景会被拒绝。
                }

                return new XboxSession
                {
                    DeviceId = identity.Id,
                    EccPrivateBlobBase64 = Convert.ToBase64String(identity.ExportPrivateBlob()),
                    Profile = profile,
                    PlayFab = playFab,
                    Multiplayer = multiplayer,
                    Realms = realms,
                    Licensing = licensing
                };
            }
        }

        private static async Task<XboxTokenInfo> AuthorizeSisuAsync(DeviceIdentity identity, string msaAccessToken,
            string deviceToken, string relyingParty, string expectedRp, string stage,
            CancellationToken cancellationToken)
        {
            var request = new Dictionary<string, object>
            {
                { "AccessToken", msaAccessToken },
                { "AppId", ClientId },
                { "deviceToken", deviceToken },
                { "Sandbox", "RETAIL" },
                { "UseModernGamertag", true },
                { "SiteName", "user.auth.xboxlive.com" },
                { "RelyingParty", relyingParty },
                { "OfferTermsAcceptance", true },
                { "AcceptOffers", true },
                { "ProofKey", identity.ProofKey() }
            };
            Dictionary<string, object> root = await PostXboxSignedAsync(identity, SisEndpoint, string.Empty,
                request, stage, cancellationToken).ConfigureAwait(false);
            Dictionary<string, object> authorization = AsDictionary(GetValue(root, "AuthorizationToken"));
            if (authorization == null)
                throw new BedrockAuthException("Xbox " + stage + " 响应缺少 AuthorizationToken。");
            XboxTokenInfo token = ParseToken(authorization);
            token.UserHash = token.UserHash ?? identity.UserHashFromClaims;
            return token;
        }

        private static async Task<Dictionary<string, object>> PostXboxJsonAsync(string endpoint,
            Dictionary<string, object> body, string authorization, string stage,
            CancellationToken cancellationToken)
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body));
            using (var content = new ByteArrayContent(bodyBytes))
            {
                content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
                {
                    request.Headers.TryAddWithoutValidation("User-Agent", XboxUserAgent);
                    request.Headers.TryAddWithoutValidation("x-xbl-contract-version", "1");
                    if (!string.IsNullOrEmpty(authorization))
                        request.Headers.TryAddWithoutValidation("Authorization", authorization);
                    request.Content = content;
                    using (HttpResponseMessage response = await Http.SendAsync(request, cancellationToken)
                               .ConfigureAwait(false))
                    {
                        string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        Dictionary<string, object> parsed = TryParseObject(text);
                        if (!response.IsSuccessStatusCode)
                            throw new BedrockAuthException(DescribeXboxError(stage, response, parsed));
                        if (parsed == null)
                            throw new BedrockAuthException("Xbox " + stage + " 返回了无法解析的响应。");
                        return parsed;
                    }
                }
            }
        }

        private static async Task<XboxTokenInfo> AuthorizeXstsAsync(string userToken, string relyingParty,
            string stage, CancellationToken cancellationToken)
        {
            var body = new Dictionary<string, object>
            {
                { "RelyingParty", relyingParty },
                { "TokenType", "JWT" },
                { "Properties", new Dictionary<string, object>
                    {
                        { "SandboxId", "RETAIL" },
                        { "UserTokens", new[] { userToken } }
                    }
                }
            };
            Dictionary<string, object> root = await PostXboxJsonAsync("https://xsts.auth.xboxlive.com/xsts/authorize",
                body, string.Empty, stage, cancellationToken).ConfigureAwait(false);
            return ParseToken(root);
        }

        /// <summary>
        /// 使用 Launcher Setting\Roles\Microsoft 下当前 Microsoft 账号的刷新令牌自动建立基岩版会话。
        /// 微软刷新令牌按客户端隔离，不能拿去冒充基岩版 Android 客户端；这里走同一 Microsoft 账号
        /// 的标准 Xbox 用户认证，并为每个服务单独申请 XSTS 票据，因此不需要用户再做一次设备码登录。
        /// </summary>
        public static async Task<BedrockLinkedSession> CreateLinkedSessionFromMicrosoftRoleAsync(Role role,
            CancellationToken cancellationToken)
        {
            if (role == null || !role.IsMicrosoft || string.IsNullOrEmpty(role.RefreshToken))
                throw new BedrockAuthException("当前不是可关联的 Microsoft 账号。");

            string oldRefreshToken = role.RefreshToken;
            Dictionary<string, object> tokenResponse = await PostFormAsync(AzureTokenEndpoint,
                new Dictionary<string, string>
                {
                    { "client_id", AzureClientId },
                    { "grant_type", "refresh_token" },
                    { "scope", AzureOAuthScope },
                    { "refresh_token", oldRefreshToken }
                }, cancellationToken, false).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(OptionalString(tokenResponse, "error")))
                throw new BedrockAuthException("当前 Microsoft 账号的登录已失效，请先在 Java 版账号页重新登录该账号。" +
                                               BuildOAuthErrorDetail(tokenResponse));

            string azureAccessToken = RequiredString(tokenResponse, "access_token");
            string newRefreshToken = OptionalString(tokenResponse, "refresh_token");
            if (!string.IsNullOrEmpty(newRefreshToken) && !string.Equals(newRefreshToken, oldRefreshToken,
                    StringComparison.Ordinal))
            {
                // 刷新令牌会轮换，及时落盘，避免 Java 端的 Microsoft 登录被这次自动关联影响。
                role.RefreshToken = newRefreshToken;
                RoleManager.SaveRole(role);
            }

            var userRequest = new Dictionary<string, object>
            {
                { "RelyingParty", "http://auth.xboxlive.com" },
                { "TokenType", "JWT" },
                { "Properties", new Dictionary<string, object>
                    {
                        { "AuthMethod", "RPS" },
                        { "SiteName", "user.auth.xboxlive.com" },
                        { "RpsTicket", "d=" + azureAccessToken }
                    }
                }
            };
            XboxTokenInfo user = ParseToken(await PostXboxJsonAsync(UserAuthEndpoint, userRequest,
                string.Empty, "user-auth", cancellationToken).ConfigureAwait(false));

            XboxTokenInfo profile = await AuthorizeXstsAsync(user.Token, ProfileRelyingParty,
                "xsts-profile", cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(profile.Gamertag) || string.IsNullOrEmpty(profile.Xuid))
                throw new BedrockAuthException("该 Microsoft 账号没有返回关联的 Xbox 玩家名或 XUID。");

            XboxTokenInfo playFab = await AuthorizeXstsAsync(user.Token, PlayFabRelyingParty,
                "xsts-playfab", cancellationToken).ConfigureAwait(false);
            XboxTokenInfo multiplayer = await AuthorizeXstsAsync(user.Token, MultiplayerRelyingParty,
                "xsts-multiplayer", cancellationToken).ConfigureAwait(false);
            XboxTokenInfo realms = await AuthorizeXstsAsync(user.Token, RealmsRelyingParty,
                "xsts-realms", cancellationToken).ConfigureAwait(false);
            XboxTokenInfo licensing = null;
            try
            {
                licensing = await AuthorizeXstsAsync(user.Token, LicensingRelyingParty,
                    "xsts-licensing", cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 许可票据是可选的，拿不到时不影响基础登录会话。
            }

            string entitlement = "Unknown";
            try
            {
                XboxTokenInfo minecraft = await AuthorizeXstsAsync(user.Token, MinecraftServicesRelyingParty,
                    "xsts-minecraft", cancellationToken).ConfigureAwait(false);
                string mcAccessToken = await SignInMinecraftAsync(minecraft.UserHash ?? user.UserHash,
                    minecraft.Token, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(mcAccessToken))
                {
                    HashSet<string> products = await ReadEntitlementsAsync(mcAccessToken, cancellationToken)
                        .ConfigureAwait(false);
                    if (products != null)
                    {
                        entitlement = products.Contains("product_minecraft_bedrock") ||
                                      products.Contains("game_minecraft_bedrock") ||
                                      products.Contains("product_game_pass_pc") ||
                                      products.Contains("product_game_pass_ultimate")
                            ? "Owned"
                            : "NotOwned";
                    }
                }
            }
            catch (Exception)
            {
                entitlement = "Unknown";
            }

            role.Xuid = profile.Xuid;
            if (role.Bedrock == null) role.Bedrock = new BedrockAccount();
            role.Bedrock.Gamertag = profile.Gamertag;
            role.Bedrock.Xuid = profile.Xuid;
            role.Bedrock.BedrockEntitlement = entitlement;
            try { RoleManager.SaveRole(role); }
            catch (Exception) { }

            using (DeviceIdentity identity = DeviceIdentity.Create())
            {
                var session = new XboxSession
                {
                    DeviceId = identity.Id,
                    EccPrivateBlobBase64 = Convert.ToBase64String(identity.ExportPrivateBlob()),
                    Profile = profile,
                    PlayFab = playFab,
                    Multiplayer = multiplayer,
                    Realms = realms,
                    Licensing = licensing
                };
                byte[] payload = entitlement == "NotOwned" ? null : BuildSessionPayload(session);
                long expiresEpoch = profile.ExpiresEpoch;
                expiresEpoch = Math.Min(expiresEpoch, playFab.ExpiresEpoch);
                expiresEpoch = Math.Min(expiresEpoch, multiplayer.ExpiresEpoch);
                expiresEpoch = Math.Min(expiresEpoch, realms.ExpiresEpoch);
                if (licensing != null) expiresEpoch = Math.Min(expiresEpoch, licensing.ExpiresEpoch);
                DateTime expiresUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(expiresEpoch);
                return new BedrockLinkedSession
                {
                    Gamertag = profile.Gamertag,
                    Xuid = profile.Xuid,
                    BedrockEntitlement = entitlement,
                    SessionPayload = payload,
                    ExpiresUtc = expiresUtc
                };
            }
        }

        private static async Task<Dictionary<string, object>> PostXboxSignedAsync(DeviceIdentity identity,
            string endpoint, string authorization, Dictionary<string, object> body, string stage,
            CancellationToken cancellationToken)
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body));
            Uri uri = new Uri(endpoint);
            string target = string.IsNullOrEmpty(uri.Query) ? uri.AbsolutePath : uri.AbsolutePath + uri.Query;
            string signature = identity.SignRequest("POST", target, authorization ?? string.Empty, bodyBytes);

            using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", XboxUserAgent);
                request.Headers.TryAddWithoutValidation("x-xbl-contract-version",
                    stage == "xbox-profile" ? "2" : "1");
                request.Headers.TryAddWithoutValidation("Signature", signature);
                if (!string.IsNullOrEmpty(authorization))
                    request.Headers.TryAddWithoutValidation("Authorization", authorization);
                request.Content = new ByteArrayContent(bodyBytes);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

                using (HttpResponseMessage response = await Http.SendAsync(request, cancellationToken)
                           .ConfigureAwait(false))
                {
                    string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Dictionary<string, object> parsed = TryParseObject(text);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new BedrockAuthException(DescribeXboxError(stage, response, parsed));
                    }
                    if (parsed == null)
                        throw new BedrockAuthException("Xbox " + stage + " 返回了无法解析的响应。");
                    return parsed;
                }
            }
        }

        private static XboxTokenInfo ParseToken(Dictionary<string, object> root)
        {
            if (root == null) throw new BedrockAuthException("Xbox 令牌响应为空。");
            string token = OptionalString(root, "Token");
            string notAfter = OptionalString(root, "NotAfter");
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(notAfter))
                throw new BedrockAuthException("Xbox 令牌响应缺少 Token 或 NotAfter。");

            Dictionary<string, object> claims = null;
            Dictionary<string, object> display = AsDictionary(GetValue(root, "DisplayClaims"));
            if (display != null)
            {
                // JavaScriptSerializer 把 JSON 数组反序列化为 ArrayList，不是 object[]。
                IList xui = GetValue(display, "xui") as IList;
                if (xui != null && xui.Count > 0) claims = AsDictionary(xui[0]);
            }
            claims = claims ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            long expiresEpoch;
            try
            {
                DateTimeOffset expires = DateTimeOffset.Parse(notAfter, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind);
                expiresEpoch = ToUnixSeconds(expires);
            }
            catch (Exception ex)
            {
                throw new BedrockAuthException("Xbox 令牌过期时间格式无效。", ex);
            }

            return new XboxTokenInfo
            {
                Token = token,
                NotAfter = notAfter,
                ExpiresEpoch = expiresEpoch,
                Xuid = OptionalString(claims, "xid"),
                Gamertag = OptionalString(claims, "gtg"),
                UserHash = OptionalString(claims, "uhs"),
                AgeGroup = OptionalString(claims, "agg"),
                Privileges = NormalizePrivileges(OptionalString(claims, "prv"))
            };
        }

        private static string NormalizePrivileges(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var parsed = new HashSet<uint>();
            foreach (string part in value.Split(new[] { ' ', ',', '\t', '\r', '\n' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                uint number;
                if (uint.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out number))
                    parsed.Add(number);
            }
            if (parsed.Count == 0) return null;
            return string.Join(" ", parsed.OrderBy(v => v).Select(v => v.ToString(CultureInfo.InvariantCulture)));
        }

        private static string DescribeXboxError(string stage, HttpResponseMessage response,
            Dictionary<string, object> parsed)
        {
            string detail = null;
            if (parsed != null)
            {
                object xerr = GetValue(parsed, "XErr");
                if (xerr == null) xerr = GetValue(parsed, "xerr");
                if (xerr != null)
                {
                    long code;
                    try { code = Convert.ToInt64(xerr, CultureInfo.InvariantCulture); }
                    catch { code = 0; }
                    if (code != 0) detail = "XErr " + code + "：" + DescribeXErr(code);
                }
                if (detail == null)
                    detail = OptionalString(parsed, "error_description") ?? OptionalString(parsed, "error");
            }
            if (string.IsNullOrEmpty(detail)) detail = "请检查网络后重试";
            return "Xbox " + stage + " 请求失败（HTTP " + (int)response.StatusCode + "）：" + detail;
        }

        private static string DescribeXErr(long code)
        {
            switch (code)
            {
                case 2148916233: return "这个 Microsoft 账号还没有 Xbox 档案，请先在 Xbox 官方渠道创建。";
                case 2148916238: return "这是未成年账号，需要由成年人账号加入家庭组后才能登录。";
                case 2148916227: return "这个 Xbox 账号已被封禁。";
                case 2148916235: return "当前地区/账号所在地区不支持 Xbox Live。";
                case 2148916236:
                case 2148916237: return "账号需要完成成人验证。";
                default: return "Xbox 服务拒绝了登录请求。";
            }
        }

        // ===================== Bedrock 游戏授权检查 =====================

        /// <summary>
        /// 通过 Minecraft Services 的账号授权接口判断该 Microsoft 账号是否持有 Bedrock
        /// （或对应 PC Game Pass 权益）。返回 Owned / NotOwned / Unknown。
        /// 仅在登录时调用一次，查询失败不会阻止账号登录，只会让“跳过未购买账号”的判断趋于保守。
        /// </summary>
        private static async Task<string> CheckBedrockEntitlementAsync(BedrockAccount account,
            CancellationToken cancellationToken)
        {
            try
            {
                using (DeviceIdentity identity = DeviceIdentity.Create())
                {
                    var deviceRequest = new Dictionary<string, object>
                    {
                        { "RelyingParty", "http://auth.xboxlive.com" },
                        { "TokenType", "JWT" },
                        { "Properties", new Dictionary<string, object>
                            {
                                { "AuthMethod", "ProofOfPossession" },
                                { "Id", identity.Id },
                                { "DeviceType", "Win32" },
                                { "Version", "10.0.22631" },
                                { "ProofKey", identity.ProofKey() }
                            }
                        }
                    };
                    ParseToken(await PostXboxSignedAsync(identity, DeviceAuthEndpoint, string.Empty,
                        deviceRequest, "device-auth", cancellationToken).ConfigureAwait(false));

                    var userRequest = new Dictionary<string, object>
                    {
                        { "RelyingParty", "http://auth.xboxlive.com" },
                        { "TokenType", "JWT" },
                        { "Properties", new Dictionary<string, object>
                            {
                                { "AuthMethod", "RPS" },
                                { "SiteName", "user.auth.xboxlive.com" },
                                { "RpsTicket", "t=" + account.AccessToken }
                            }
                        }
                    };
                    XboxTokenInfo user = ParseToken(await PostXboxSignedAsync(identity, UserAuthEndpoint,
                        string.Empty, userRequest, "user-auth", cancellationToken).ConfigureAwait(false));

                    var xstsRequest = new Dictionary<string, object>
                    {
                        { "RelyingParty", MinecraftServicesRelyingParty },
                        { "TokenType", "JWT" },
                        { "Properties", new Dictionary<string, object>
                            {
                                { "SandboxId", "RETAIL" },
                                { "UserTokens", new[] { user.Token } }
                            }
                        }
                    };
                    XboxTokenInfo xsts = ParseToken(await PostXboxSignedAsync(identity, XstsEndpoint,
                        string.Empty, xstsRequest, "xsts-minecraft", cancellationToken).ConfigureAwait(false));
                    string userHash = xsts.UserHash ?? user.UserHash;
                    if (string.IsNullOrEmpty(userHash)) return "Unknown";

                    string minecraftAccessToken = await SignInMinecraftAsync(userHash, xsts.Token,
                        cancellationToken).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(minecraftAccessToken)) return "Unknown";

                    HashSet<string> products = await ReadEntitlementsAsync(minecraftAccessToken,
                        cancellationToken).ConfigureAwait(false);
                    if (products == null) return "Unknown";
                    if (products.Contains("product_minecraft_bedrock") ||
                        products.Contains("game_minecraft_bedrock") ||
                        products.Contains("product_game_pass_pc") ||
                        products.Contains("product_game_pass_ultimate"))
                        return "Owned";
                    return "NotOwned";
                }
            }
            catch (Exception)
            {
                return "Unknown";
            }
        }

        private static async Task<string> SignInMinecraftAsync(string userHash, string xstsToken,
            CancellationToken cancellationToken)
        {
            var body = new Dictionary<string, object>
            {
                { "identityToken", "XBL3.0 x=" + userHash + ";" + xstsToken }
            };
            using (var content = new StringContent(new JavaScriptSerializer().Serialize(body),
                       Encoding.UTF8, "application/json"))
            using (HttpResponseMessage response = await Http.PostAsync(MinecraftLoginEndpoint, content,
                       cancellationToken).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode) return null;
                Dictionary<string, object> parsed = TryParseObject(
                    await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                return parsed == null ? null : OptionalString(parsed, "access_token");
            }
        }

        private static async Task<HashSet<string>> ReadEntitlementsAsync(string minecraftAccessToken,
            CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, MinecraftEntitlementsEndpoint))
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + minecraftAccessToken);
                request.Headers.TryAddWithoutValidation("User-Agent", "JerryCraftLauncher/1.9");
                using (HttpResponseMessage response = await Http.SendAsync(request, cancellationToken)
                           .ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    Dictionary<string, object> parsed = TryParseObject(
                        await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    if (parsed == null) return null;

                    IList items = GetValue(parsed, "items") as IList;
                    if (items == null) return null;
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (object rawItem in items)
                    {
                        string name = OptionalString(AsDictionary(rawItem), "name");
                        if (!string.IsNullOrEmpty(name)) names.Add(name);
                    }
                    return names;
                }
            }
        }

        // ===================== 会话载荷 =====================

        public static async Task<byte[]> CreateSessionPayloadAsync(BedrockAccount account,
            CancellationToken cancellationToken)
        {
            BedrockAccount fresh = await EnsureFreshAccountAsync(account, cancellationToken).ConfigureAwait(false);
            XboxSession session = await BuildXboxSessionAsync(fresh.AccessToken, cancellationToken)
                .ConfigureAwait(false);
            return BuildSessionPayload(session);
        }

        private static byte[] BuildSessionPayload(XboxSession session)
        {
            XboxTokenInfo profile = session.Profile;
            if (profile == null || string.IsNullOrEmpty(profile.Token) || string.IsNullOrEmpty(profile.UserHash) ||
                string.IsNullOrEmpty(profile.Xuid) || string.IsNullOrEmpty(profile.Gamertag))
                throw new BedrockAuthException("Xbox 资料不完整，无法生成登录会话。");
            RequireUsable(profile, "Xbox 资料");
            RequireUsable(session.PlayFab, "PlayFab");
            RequireUsable(session.Multiplayer, "多人游戏");
            RequireUsable(session.Realms, "Realms");

            var document = new Dictionary<string, object>
            {
                { "device_id", session.DeviceId },
                { "ecc_private_blob_b64", session.EccPrivateBlobBase64 },
                { "xbl_xuid", profile.Xuid },
                { "xbl_gamertag", profile.Gamertag },
                { "xbl_age_group", profile.AgeGroup },
                { "xbl_uhs", profile.UserHash },
                { "xbl_token", profile.Token },
                { "xbl_token_expiry_epoch", profile.ExpiresEpoch.ToString(CultureInfo.InvariantCulture) },
                { "xbl_privileges", profile.Privileges },
                { "sisu_rp", PlayFabRelyingParty },
                { "sisu_token", session.PlayFab.Token },
                { "sisu_uhs", session.PlayFab.UserHash ?? profile.UserHash },
                { "sisu_expiry_epoch", session.PlayFab.ExpiresEpoch.ToString(CultureInfo.InvariantCulture) },
                { "mp_rp", MultiplayerRelyingParty },
                { "mp_token", session.Multiplayer.Token },
                { "mp_uhs", session.Multiplayer.UserHash ?? profile.UserHash },
                { "mp_expiry_epoch", session.Multiplayer.ExpiresEpoch.ToString(CultureInfo.InvariantCulture) },
                { "realms_rp", RealmsRelyingParty },
                { "realms_token", session.Realms.Token },
                { "realms_uhs", session.Realms.UserHash ?? profile.UserHash },
                { "realms_expiry_epoch", session.Realms.ExpiresEpoch.ToString(CultureInfo.InvariantCulture) }
            };
            if (session.Licensing != null && !string.IsNullOrEmpty(session.Licensing.Token) &&
                !string.IsNullOrEmpty(session.Licensing.UserHash))
            {
                RequireUsable(session.Licensing, "许可");
                document["lic_rp"] = LicensingRelyingParty;
                document["lic_token"] = session.Licensing.Token;
                document["lic_uhs"] = session.Licensing.UserHash;
                document["lic_expiry_epoch"] = session.Licensing.ExpiresEpoch.ToString(CultureInfo.InvariantCulture);
            }

            return Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(document));
        }

        private static void RequireUsable(XboxTokenInfo token, string name)
        {
            if (token == null || string.IsNullOrEmpty(token.Token) || string.IsNullOrEmpty(token.UserHash))
                throw new BedrockAuthException(name + "令牌不完整，无法建立登录会话。");
            long now = ToUnixSeconds(DateTimeOffset.UtcNow);
            if (token.ExpiresEpoch <= now + 30)
                throw new BedrockAuthException(name + "令牌已过期，请重新登录。");
        }

        // ===================== 设备身份 / PoP 签名 =====================

        private sealed class DeviceIdentity : IDisposable
        {
            private const string BcryptEcdsaPrivateP256Magic = "ECS2";
            private const ulong WindowsToUnixEpochSeconds = 11644473600UL;
            private readonly CngKey _key;
            private readonly ECDsaCng _ecdsa;

            private DeviceIdentity(CngKey key)
            {
                _key = key;
                _ecdsa = new ECDsaCng(key);
                _ecdsa.HashAlgorithm = CngAlgorithm.Sha256;
                Id = "{" + Guid.NewGuid().ToString() + "}";
            }

            public string Id { get; private set; }
            public string UserHashFromClaims { get; set; }

            public static DeviceIdentity Create()
            {
                var parameters = new CngKeyCreationParameters
                {
                    ExportPolicy = CngExportPolicies.AllowPlaintextExport,
                    KeyUsage = CngKeyUsages.Signing
                };
                CngKey key = CngKey.Create(CngAlgorithm.ECDsaP256, null, parameters);
                return new DeviceIdentity(key);
            }

            public Dictionary<string, string> ProofKey()
            {
                byte[] publicBlob = _key.Export(CngKeyBlobFormat.EccPublicBlob);
                if (publicBlob == null || publicBlob.Length < 72)
                    throw new BedrockAuthException("无法导出 Xbox 设备证明公钥。");
                byte[] x = new byte[32];
                byte[] y = new byte[32];
                Buffer.BlockCopy(publicBlob, 8, x, 0, 32);
                Buffer.BlockCopy(publicBlob, 40, y, 0, 32);
                return new Dictionary<string, string>
                {
                    { "alg", "ES256" },
                    { "crv", "P-256" },
                    { "kty", "EC" },
                    { "use", "sig" },
                    { "x", Convert.ToBase64String(x) },
                    { "y", Convert.ToBase64String(y) }
                };
            }

            public byte[] ExportPrivateBlob()
            {
                byte[] blob = _key.Export(CngKeyBlobFormat.EccPrivateBlob);
                if (blob == null || blob.Length != 104)
                    throw new BedrockAuthException("无法导出 Xbox 设备证明私钥。");
                uint magic = (uint)(blob[0] | (blob[1] << 8) | (blob[2] << 16) | (blob[3] << 24));
                if (magic != 0x32534345u)
                    throw new BedrockAuthException("Xbox 设备证明私钥格式不受支持。");
                return blob;
            }

            public string SignRequest(string method, string target, string authorization, byte[] body)
            {
                ulong fileTime = (ulong)(Math.Max(0L,
                                     (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc))
                                     .TotalSeconds) + (long)WindowsToUnixEpochSeconds) * 10000000UL;
                byte[] methodBytes = Encoding.ASCII.GetBytes(method.ToUpperInvariant());
                byte[] targetBytes = Encoding.ASCII.GetBytes(target);
                byte[] authBytes = Encoding.ASCII.GetBytes(authorization ?? string.Empty);

                using (var stream = new MemoryStream())
                {
                    WriteUInt32BigEndian(stream, 1u);
                    stream.WriteByte(0);
                    WriteUInt64BigEndian(stream, fileTime);
                    stream.WriteByte(0);
                    stream.Write(methodBytes, 0, methodBytes.Length);
                    stream.WriteByte(0);
                    stream.Write(targetBytes, 0, targetBytes.Length);
                    stream.WriteByte(0);
                    stream.Write(authBytes, 0, authBytes.Length);
                    stream.WriteByte(0);
                    stream.Write(body, 0, body.Length);
                    stream.WriteByte(0);

                    byte[] signature = _ecdsa.SignData(stream.ToArray());
                    if (signature.Length != 64)
                        throw new BedrockAuthException("Xbox 请求签名长度异常。");
                    var header = new byte[76];
                    WriteUInt32BigEndian(header, 0, 1u);
                    WriteUInt64BigEndian(header, 4, fileTime);
                    Buffer.BlockCopy(signature, 0, header, 12, 64);
                    return Convert.ToBase64String(header);
                }
            }

            private static void WriteUInt32BigEndian(byte[] buffer, int offset, uint value)
            {
                buffer[offset] = (byte)(value >> 24);
                buffer[offset + 1] = (byte)(value >> 16);
                buffer[offset + 2] = (byte)(value >> 8);
                buffer[offset + 3] = (byte)value;
            }

            private static void WriteUInt64BigEndian(byte[] buffer, int offset, ulong value)
            {
                for (int i = 0; i < 8; i++) buffer[offset + i] = (byte)(value >> (8 * (7 - i)));
            }

            private static void WriteUInt32BigEndian(Stream stream, uint value)
            {
                stream.WriteByte((byte)(value >> 24));
                stream.WriteByte((byte)(value >> 16));
                stream.WriteByte((byte)(value >> 8));
                stream.WriteByte((byte)value);
            }

            private static void WriteUInt64BigEndian(Stream stream, ulong value)
            {
                for (int i = 0; i < 8; i++) stream.WriteByte((byte)(value >> (8 * (7 - i))));
            }

            public void Dispose()
            {
                try { _ecdsa.Dispose(); } catch { }
                try { _key.Dispose(); } catch { }
            }
        }

        // ===================== HTTP / JSON 辅助 =====================

        private static long ToUnixSeconds(DateTimeOffset value)
        {
            return (long)(value.UtcDateTime - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        private static async Task<Dictionary<string, object>> PostFormAsync(string endpoint,
            Dictionary<string, string> values, CancellationToken cancellationToken, bool throwOnError = true)
        {
            using (var content = new FormUrlEncodedContent(values))
            using (HttpResponseMessage response = await Http.PostAsync(endpoint, content, cancellationToken)
                       .ConfigureAwait(false))
            {
                string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                Dictionary<string, object> parsed = TryParseObject(text);
                if (!response.IsSuccessStatusCode && throwOnError)
                {
                    throw new BedrockAuthException("Microsoft 登录请求失败（HTTP " + (int)response.StatusCode +
                                                   "）：" + (parsed == null
                                                       ? "请检查网络后重试"
                                                       : BuildOAuthErrorDetail(parsed)));
                }
                return parsed ?? new Dictionary<string, object>();
            }
        }

        private static void EnsureOAuthSuccess(Dictionary<string, object> response, string operation)
        {
            if (!string.IsNullOrEmpty(OptionalString(response, "error")))
                throw new BedrockAuthException(operation + "失败：" + BuildOAuthErrorDetail(response));
        }

        private static string BuildOAuthErrorDetail(Dictionary<string, object> token)
        {
            string description = OptionalString(token, "error_description");
            if (!string.IsNullOrEmpty(description)) return description;
            string error = OptionalString(token, "error");
            return string.IsNullOrEmpty(error) ? "未知错误" : error;
        }

        private static Dictionary<string, object> TryParseObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json)
                       as Dictionary<string, object>;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static object GetValue(Dictionary<string, object> map, string key)
        {
            if (map == null || string.IsNullOrEmpty(key)) return null;
            object value;
            if (map.TryGetValue(key, out value)) return value;
            foreach (KeyValuePair<string, object> entry in map)
            {
                if (string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase)) return entry.Value;
            }
            return null;
        }

        private static Dictionary<string, object> AsDictionary(object value)
        {
            return value as Dictionary<string, object>;
        }

        private static string OptionalString(Dictionary<string, object> map, string key)
        {
            object value = GetValue(map, key);
            if (value == null) return null;
            string text = value as string;
            if (text != null) return text;
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static string RequiredString(Dictionary<string, object> map, string key)
        {
            string value = OptionalString(map, key);
            if (string.IsNullOrEmpty(value))
                throw new BedrockAuthException("服务器响应缺少必要字段：" + key);
            return value;
        }

        private static int OptionalInt(Dictionary<string, object> map, string key, int defaultValue)
        {
            object value = GetValue(map, key);
            if (value == null) return defaultValue;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); }
            catch { return defaultValue; }
        }
    }
}
