using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.OfficialApiTools
{
    internal enum PlayerIdentifierType { Uuid, Name }
    internal enum PlayerAssetType { Skin, Cape }

    internal sealed class PlayerSkinResult
    {
        public string PlayerName;
        public string Uuid;
        public string Model;
        public PlayerAssetType AssetType;
        public string TempPath;
        public string SuggestedFileName;
    }

    internal sealed class PlayerNotFoundByUuidException : Exception
    {
        public PlayerNotFoundByUuidException(string id)
            : base("找不到UUID为“" + id + "”的玩家，请检查拼写，或切换为玩家名再试") { }
    }

    internal sealed class PlayerNotFoundByNameException : Exception
    {
        public PlayerNotFoundByNameException(string name)
            : base("找不到名为“" + name + "”的玩家，请检查拼写，或切换为UUID再试") { }
    }

    internal sealed class NetworkUnavailableException : Exception
    {
        public NetworkUnavailableException(Exception inner) : base("网络不畅，请检查链接", inner) { }
    }

    internal sealed class PlayerAssetMissingException : Exception
    {
        public PlayerAssetMissingException(string playerName, string uuid, bool cape)
            : base("玩家“" + playerName + "(" + uuid + ")”存在，但是TA没有" + (cape ? "披风" : "皮肤") + "。") { }
    }

    internal static class SkinDownloadService
    {
        private const string UserAgent = "JerryCraftLauncher-OfficialApiTools/1.0";
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        public static PlayerSkinResult Fetch(string input, PlayerIdentifierType idType, PlayerAssetType assetType)
        {
            input = (input ?? "").Trim();
            if (string.IsNullOrEmpty(input)) throw new InvalidDataException(idType == PlayerIdentifierType.Uuid ? "请输入 UUID" : "请输入玩家名");
            string uuid;
            string requestedName = null;
            if (idType == PlayerIdentifierType.Uuid)
            {
                if (!TryNormalizeUuid(input, out uuid)) throw new InvalidDataException("请输入有效的 UUID");
            }
            else
            {
                if (input.Length < 3 || input.Length > 16 || !IsPlayerName(input))
                    throw new InvalidDataException("请输入有效的玩家名（3-16 位）");
                requestedName = input;
                string userJson = HttpGet("https://api.mojang.com/users/profiles/minecraft/" + Uri.EscapeDataString(input));
                if (string.IsNullOrWhiteSpace(userJson)) throw new PlayerNotFoundByNameException(input);
                var userRoot = Json.Deserialize<Dictionary<string, object>>(userJson);
                uuid = GetString(userRoot, "id");
                if (string.IsNullOrEmpty(uuid)) throw new PlayerNotFoundByNameException(input);
                uuid = uuid.ToLowerInvariant();
            }

            string profileJson = HttpGet("https://sessionserver.mojang.com/session/minecraft/profile/" + uuid + "?unsigned=false");
            if (string.IsNullOrWhiteSpace(profileJson))
            {
                if (idType == PlayerIdentifierType.Uuid) throw new PlayerNotFoundByUuidException(input);
                throw new PlayerNotFoundByNameException(input);
            }
            var profile = Json.Deserialize<Dictionary<string, object>>(profileJson);
            string playerName = GetString(profile, "name");
            if (string.IsNullOrEmpty(playerName)) playerName = requestedName ?? uuid;
            string profileId = GetString(profile, "id");
            if (!string.IsNullOrEmpty(profileId)) uuid = profileId.ToLowerInvariant();

            string texturesValue = null;
            string texturesSignature = null;
            var properties = profile != null && profile.ContainsKey("properties") ? profile["properties"] as ArrayList : null;
            if (properties != null) foreach (var item in properties)
            {
                var property = item as Dictionary<string, object>;
                if (property != null && GetString(property, "name") == "textures")
                {
                    texturesValue = GetString(property, "value");
                    texturesSignature = GetString(property, "signature");
                    break;
                }
            }
            if (string.IsNullOrEmpty(texturesValue)) throw new PlayerAssetMissingException(playerName, uuid, assetType == PlayerAssetType.Cape);
            if (string.IsNullOrEmpty(texturesSignature)) throw new InvalidDataException("官方皮肤档案缺少签名，无法验证纹理来源");
            if (!VerifyProfileProperty(texturesValue, texturesSignature))
                throw new InvalidDataException("官方皮肤档案签名校验失败");

            Dictionary<string, object> textures;
            try
            {
                string decodedJson = Encoding.UTF8.GetString(Convert.FromBase64String(texturesValue));
                var decoded = Json.Deserialize<Dictionary<string, object>>(decodedJson);
                textures = decoded != null && decoded.ContainsKey("textures") ? decoded["textures"] as Dictionary<string, object> : null;
            }
            catch (Exception ex) { throw new InvalidDataException("官方皮肤档案解析失败", ex); }

            string assetKey = assetType == PlayerAssetType.Cape ? "CAPE" : "SKIN";
            var asset = textures != null && textures.ContainsKey(assetKey) ? textures[assetKey] as Dictionary<string, object> : null;
            string assetUrl = GetString(asset, "url");
            if (string.IsNullOrEmpty(assetUrl))
                throw new PlayerAssetMissingException(playerName, uuid, assetType == PlayerAssetType.Cape);

            string model = "";
            if (assetType == PlayerAssetType.Skin && asset.ContainsKey("metadata"))
            {
                var metadata = asset["metadata"] as Dictionary<string, object>;
                if (metadata != null) model = GetString(metadata, "model");
            }

            string tempDir = Path.Combine(Path.GetTempPath(), "JerryCraftLauncher", "SkinDownloads");
            Directory.CreateDirectory(tempDir);
            string tempPath = Path.Combine(tempDir, (assetType == PlayerAssetType.Cape ? "cape_" : "skin_") + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                DownloadToFile(assetUrl, tempPath, playerName, uuid, assetType == PlayerAssetType.Cape);
                var decoder = new PngBitmapDecoder(new Uri(tempPath, UriKind.Absolute),
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                int w = decoder.Frames[0].PixelWidth, h = decoder.Frames[0].PixelHeight;
                if (w != 64 || (h != 64 && h != 32))
                    throw new InvalidDataException("官方返回的 PNG 尺寸异常：" + w + "×" + h);
                return new PlayerSkinResult
                {
                    PlayerName = playerName, Uuid = uuid, Model = model, AssetType = assetType,
                    TempPath = tempPath,
                    SuggestedFileName = SafeFileName(playerName) + (assetType == PlayerAssetType.Cape ? "-cape.png" : ".png")
                };
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }

        private static readonly object KeyLock = new object();
        private static List<RSAParameters> _profilePropertyKeys;
        private static DateTime _profileKeysFetchedAt = DateTime.MinValue;

        /// <summary>动态从官方 publickeys API 获取 profilePropertyKeys，不在客户端硬编码公钥。</summary>
        private static List<RSAParameters> GetProfilePropertyKeys(bool forceRefresh = false)
        {
            lock (KeyLock)
            {
                if (!forceRefresh && _profilePropertyKeys != null &&
                    DateTime.UtcNow - _profileKeysFetchedAt < TimeSpan.FromHours(1))
                    return _profilePropertyKeys;
                string json = HttpGet("https://api.minecraftservices.com/publickeys");
                var root = Json.Deserialize<Dictionary<string, object>>(json);
                var list = root != null && root.ContainsKey("profilePropertyKeys")
                    ? root["profilePropertyKeys"] as ArrayList : null;
                if (list == null) throw new InvalidDataException("官方 publickeys 接口缺少 profilePropertyKeys");
                var keys = new List<RSAParameters>();
                foreach (var item in list)
                {
                    var d = item as Dictionary<string, object>;
                    string encoded = GetString(d, "publicKey");
                    if (string.IsNullOrEmpty(encoded)) continue;
                    try { keys.Add(ParseRsaPublicKey(Convert.FromBase64String(encoded))); }
                    catch { }
                }
                if (keys.Count == 0) throw new InvalidDataException("官方 publickeys 接口没有可用的 RSA 公钥");
                _profilePropertyKeys = keys;
                _profileKeysFetchedAt = DateTime.UtcNow;
                return keys;
            }
        }

        private static bool VerifyProfileProperty(string value, string signatureBase64)
        {
            byte[] signature;
            try { signature = Convert.FromBase64String(signatureBase64); }
            catch { return false; }
            byte[] data = Encoding.UTF8.GetBytes(value);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                List<RSAParameters> keys;
                try { keys = GetProfilePropertyKeys(attempt > 0); }
                catch (NetworkUnavailableException) { throw; }
                catch { return false; }
                foreach (var key in keys)
                {
                    try
                    {
                        using (var rsa = new RSACryptoServiceProvider())
                        {
                            rsa.PersistKeyInCsp = false;
                            rsa.ImportParameters(key);
                            using (var sha1 = new SHA1CryptoServiceProvider())
                                if (rsa.VerifyData(data, sha1, signature)) return true;
                        }
                    }
                    catch { }
                }
            }
            return false;
        }

        /// <summary>解析官方 publicKey 的 X.509 SubjectPublicKeyInfo DER（RSA 公钥），不依赖 .NET 新 API。</summary>
        private static RSAParameters ParseRsaPublicKey(byte[] der)
        {
            int p = 0;
            ReadDerTag(der, ref p, 0x30);
            ReadDerLength(der, ref p);
            ReadDerTag(der, ref p, 0x30);
            int algLen = ReadDerLength(der, ref p);
            p += algLen;
            ReadDerTag(der, ref p, 0x03);
            ReadDerLength(der, ref p);
            if (der[p++] != 0) throw new InvalidDataException("RSA 公钥 BIT STRING 格式错误");
            ReadDerTag(der, ref p, 0x30);
            ReadDerLength(der, ref p);
            byte[] modulus = ReadDerInteger(der, ref p);
            byte[] exponent = ReadDerInteger(der, ref p);
            return new RSAParameters { Modulus = modulus, Exponent = exponent };
        }

        private static void ReadDerTag(byte[] data, ref int pos, byte expected)
        {
            if (pos >= data.Length || data[pos++] != expected) throw new InvalidDataException("RSA 公钥 DER 标签错误");
        }

        private static int ReadDerLength(byte[] data, ref int pos)
        {
            if (pos >= data.Length) throw new InvalidDataException("RSA 公钥 DER 长度缺失");
            int first = data[pos++];
            if ((first & 0x80) == 0) return first;
            int count = first & 0x7f;
            if (count <= 0 || count > 4 || pos + count > data.Length) throw new InvalidDataException("RSA 公钥 DER 长度无效");
            int length = 0;
            for (int i = 0; i < count; i++) length = (length << 8) | data[pos++];
            return length;
        }

        private static byte[] ReadDerInteger(byte[] data, ref int pos)
        {
            ReadDerTag(data, ref pos, 0x02);
            int len = ReadDerLength(data, ref pos);
            if (len <= 0 || pos + len > data.Length) throw new InvalidDataException("RSA 公钥 DER 整数无效");
            int start = pos; pos += len;
            while (start < pos - 1 && data[start] == 0) start++;
            byte[] result = new byte[pos - start];
            Buffer.BlockCopy(data, start, result, 0, result.Length);
            return result;
        }

        private static void DownloadToFile(string url, string tempPath, string playerName, string uuid, bool cape)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = UserAgent; req.Timeout = 20000; req.ReadWriteTimeout = 20000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var inputStream = resp.GetResponseStream())
                using (var output = File.Create(tempPath)) inputStream.CopyTo(output);
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp != null && (int)resp.StatusCode == 404)
                    throw new PlayerAssetMissingException(playerName, uuid, cape);
                throw new NetworkUnavailableException(ex);
            }
        }

        private static string HttpGet(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UserAgent; req.Timeout = 15000; req.ReadWriteTimeout = 15000;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp != null)
                {
                    int code = (int)resp.StatusCode;
                    if (code == 404 || code == 204) return "";
                    if (code == 429) throw new InvalidOperationException("请求过于频繁，请稍后再试", ex);
                }
                throw new NetworkUnavailableException(ex);
            }
        }

        private static bool TryNormalizeUuid(string text, out string uuid)
        {
            string s = text.Replace("-", "").Trim();
            uuid = null;
            if (s.Length != 32) return false;
            foreach (char c in s) if (!Uri.IsHexDigit(c)) return false;
            uuid = s.ToLowerInvariant(); return true;
        }

        private static bool IsPlayerName(string name)
        {
            foreach (char c in name)
                if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
            return true;
        }

        private static string SafeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return string.IsNullOrEmpty(name) ? "player" : name;
        }

        private static string GetString(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
        }
    }
}
