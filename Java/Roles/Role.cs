using System;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    public class Role
    {
        public string Username { get; set; }
        public string Uuid { get; set; }
        public string Type { get; set; }

        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public string ClientToken { get; set; }
        public string Xuid { get; set; }

        /// <summary>
        /// 离线角色皮肤/披风的相对路径，文件位于 Launcher Setting\Roles\{uuid} 下。
        /// 默认使用角色目录根部的 skin.png / cape.png，也支持子目录中的资源。
        /// </summary>
        public string SkinPath { get; set; } = "skin.png";
        public string CapePath { get; set; } = "cape.png";

        /// <summary>同一账号关联的基岩版数据；旧版启动器会忽略这个扩展字段。</summary>
        public BedrockAccount Bedrock { get; set; }

        [ScriptIgnore]
        public string Initial
        {
            get
            {
                if (string.IsNullOrEmpty(Username)) return "?";
                return Username.Substring(0, 1).ToUpperInvariant();
            }
        }

        /// <summary>
        /// 是不是微软正版账号。UI 用它判断是否显示“刷新令牌”按钮。
        /// </summary>
        [ScriptIgnore]
        public bool IsMicrosoft
        {
            get { return string.Equals(Type, "Microsoft", StringComparison.OrdinalIgnoreCase); }
        }

        [ScriptIgnore]
        public ImageSource AvatarImage { get; set; }

        [ScriptIgnore]
        public bool HasAvatar
        {
            get { return AvatarImage != null; }
        }
    }
}
