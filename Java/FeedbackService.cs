using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>在启动器内通过 GitHub REST Issues API 提交反馈；Token 使用 DPAPI 加密保存。</summary>
    internal static class FeedbackService
    {
        private const string IssuesApi = "https://api.github.com/repos/Jerry-Play-MC/Jerry-Craft-Launcher_WPF/issues";
        private static string TokenFile { get { return Path.Combine(App.settingPath, "feedback-token.bin"); } }

        public static string GetBugBodyTemplate()
        {
            return "### 问题描述\r\n" +
                   "<!-- 请描述发生了什么 -->\r\n\r\n" +
                   "### 复现步骤\r\n1. \r\n2. \r\n3. \r\n\r\n" +
                   "### 期望结果\r\n<!-- 请写出你期望发生什么 -->\r\n\r\n" +
                   "### 环境信息\r\n- 启动器版本：" + App.Version + "\r\n- 系统：" + Environment.OSVersion + "\r\n- 日志或截图：请尽量附上\r\n";
        }

        public static string GetFeatureBodyTemplate()
        {
            return "### 希望增加的功能\r\n<!-- 请描述你希望启动器增加什么功能 -->\r\n\r\n" +
                   "### 使用场景\r\n<!-- 这个功能会在什么情况下使用？ -->\r\n\r\n" +
                   "### 实现建议（可选）\r\n<!-- 如果你有参考产品或实现想法可以写在这里 -->\r\n";
        }

        public static async Task<string> SubmitIssueAsync(string kind, string title, string body, string token)
        {
            if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("需要 GitHub Token 才能调用 Issues API");
            string label = kind == "feature" ? "enhancement" : "bug";
            string json = new JavaScriptSerializer().Serialize(new Dictionary<string, object>
            {
                { "title", title }, { "body", body }, { "labels", new[] { label } }
            });
            var req = (HttpWebRequest)WebRequest.Create(IssuesApi);
            req.Method = "POST";
            req.UserAgent = "JerryCraftLauncher-Feedback";
            req.Accept = "application/vnd.github+json";
            req.ContentType = "application/json";
            req.Headers[HttpRequestHeader.Authorization] = "Bearer " + token.Trim();
            req.Timeout = 20000; req.ReadWriteTimeout = 20000;
            byte[] data = Encoding.UTF8.GetBytes(json);
            using (var stream = await req.GetRequestStreamAsync().ConfigureAwait(false))
                await stream.WriteAsync(data, 0, data.Length).ConfigureAwait(false);
            try
            {
                using (var resp = (HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false))
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string text = await reader.ReadToEndAsync().ConfigureAwait(false);
                    var result = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(text);
                    object url;
                    return result != null && result.TryGetValue("html_url", out url) ? Convert.ToString(url) : "Issue 已提交";
                }
            }
            catch (WebException ex)
            {
                string message = ex.Message;
                var resp = ex.Response as HttpWebResponse;
                if (resp != null)
                {
                    try
                    {
                        using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            var result = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                            object m;
                            if (result != null && result.TryGetValue("message", out m)) message = (int)resp.StatusCode + " " + Convert.ToString(m);
                        }
                    }
                    catch { }
                }
                throw new Exception("GitHub API 返回错误：" + message, ex);
            }
        }

        public static string LoadToken()
        {
            try
            {
                if (!File.Exists(TokenFile)) return "";
                byte[] encrypted = File.ReadAllBytes(TokenFile);
                byte[] plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch { return ""; }
        }

        public static void SaveToken(string token)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(token)) { ClearToken(); return; }
                byte[] plain = Encoding.UTF8.GetBytes(token.Trim());
                byte[] encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(TokenFile, encrypted);
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "FeedbackService.SaveToken"); }
        }

        public static void ClearToken()
        {
            try { if (File.Exists(TokenFile)) File.Delete(TokenFile); } catch { }
        }
    }
}
