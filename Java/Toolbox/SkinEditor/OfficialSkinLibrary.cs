using System;
using System.Collections.Generic;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF.Toolbox.SkinEditor
{
    public sealed class OfficialSkinOption
    {
        public string DisplayName { get; set; }
        public string RelativeResource { get; set; }
        public SkinModelKind ModelKind { get; set; }
    }

    internal static class OfficialSkinLibrary
    {
        public static readonly List<OfficialSkinOption> Items = Build();
        private static List<OfficialSkinOption> Build()
        {
            string[] names = { "alex", "ari", "efe", "kai", "makena", "noor", "steve", "sunny", "zuri" };
            var list = new List<OfficialSkinOption>();
            foreach (string kind in new[] { "wide", "slim" })
            {
                string prefix = kind == "wide" ? "粗模型 · " : "细模型 · ";
                string label = kind == "wide" ? "经典" : "苗条";
                foreach (string name in names)
                    list.Add(new OfficialSkinOption
                    {
                        DisplayName = prefix + label + " · " + char.ToUpperInvariant(name[0]) + name.Substring(1),
                        RelativeResource = kind + "/" + name + ".png",
                        ModelKind = kind == "wide" ? SkinModelKind.Classic : SkinModelKind.Slim
                    });
            }
            return list;
        }
        public static byte[] Load(OfficialSkinOption option)
        {
            return DefaultSteveSkin.LoadPixels(DefaultSteveSkin.ResourceRoot + option.RelativeResource);
        }
    }
}
