using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Jerry_Craft_Launcher.NET_Framework_4._5_WPF
{
    /// <summary>
    /// 存档 NBT 编辑器：移植旧项目的全部 level.dat 编辑能力
    /// （名称、游戏模式、难度、命令、极限模式、时间、出生点、全部游戏规则、极限救急）。
    /// </summary>
    public partial class SaveNbtEditorView : UserControl
    {
        public event EventHandler BackRequested;
        public event EventHandler Saved;

        private static readonly string[] CommonRuleNames =
        {
            "keepInventory", "doDaylightCycle", "doMobSpawning", "doFireTick", "doWeatherCycle"
        };

        private static readonly string[] GameTypeLabels =
        {
            "生存模式 (0)", "创造模式 (1)", "冒险模式 (2)", "旁观模式 (3)"
        };

        private static readonly string[] DifficultyValues =
        {
            "peaceful", "easy", "normal", "hard"
        };

        private static readonly string[] DifficultyLabels =
        {
            "和平 (peaceful)", "简单 (easy)", "普通 (normal)", "困难 (hard)"
        };

        private static readonly string[] DefaultDimensions =
        {
            "minecraft:overworld", "minecraft:the_nether", "minecraft:the_end"
        };

        public class GameRuleEntry : INotifyPropertyChanged
        {
            private string _value;
            public string Name { get; set; }
            public string Value
            {
                get { return _value; }
                set
                {
                    if (_value == value) return;
                    _value = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Value"));
                }
            }
            public event PropertyChangedEventHandler PropertyChanged;
        }

        private readonly ObservableCollection<GameRuleEntry> _otherRules =
            new ObservableCollection<GameRuleEntry>();
        private readonly HashSet<string> _originalOtherRuleNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _saveName;
        private string _saveFolder;
        private bool _loading;
        private int _dataVersion;
        private string _originalLevelName;

        public SaveNbtEditorView()
        {
            InitializeComponent();
            OtherRulesList.ItemsSource = _otherRules;
            GameTypeBox.ItemsSource = GameTypeLabels;
            DifficultyBox.ItemsSource = DifficultyLabels;
            var dims = DefaultDimensions.ToList();
            SpawnDimensionBox.ItemsSource = dims;
            SpawnDimensionBox.Text = "minecraft:overworld";
        }

        public void ShowSave(string saveName, string saveFolder)
        {
            _saveName = saveName ?? "";
            _saveFolder = saveFolder ?? "";
            LoadFromDisk();
        }

        private static void ShowMessage(string title, string message)
        {
            EmbeddedDialogHost.ShowMessage(title, message);
        }

        private void LoadFromDisk()
        {
            _loading = true;
            try
            {
                string levelDat = Path.Combine(_saveFolder ?? "", "level.dat");
                if (!File.Exists(levelDat))
                    throw new FileNotFoundException("找不到存档的 level.dat：", levelDat);

                HeaderSubtitle.Text = _saveName;
                FooterHint.Text = "存档路径：" + _saveFolder;
                FooterHint.ToolTip = _saveFolder;
                ApplyHeaderIcon();

                var items = LevelDatManager.GetModifications(_saveFolder);
                var map = new Dictionary<string, ModificationItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in items)
                    map[item.Name] = item;

                Func<string, string> text = key =>
                {
                    ModificationItem mi;
                    return map.TryGetValue(key, out mi) && mi.CurrentValue != null
                        ? Convert.ToString(mi.CurrentValue) : "";
                };
                Func<string, bool> flag = key =>
                {
                    ModificationItem mi;
                    if (!map.TryGetValue(key, out mi) || mi.CurrentValue == null) return false;
                    try { return Convert.ToBoolean(mi.CurrentValue); } catch { return false; }
                };

                LevelNameBox.Text = text("LevelName");
                _originalLevelName = LevelNameBox.Text;
                int gameType;
                if (!int.TryParse(text("GameType"), out gameType) || gameType < 0 || gameType > 3) gameType = 0;
                GameTypeBox.SelectedIndex = gameType;
                string difficulty = (text("Difficulty") ?? "normal").ToLowerInvariant();
                int diffIndex = Array.IndexOf(DifficultyValues, difficulty);
                DifficultyBox.SelectedIndex = diffIndex >= 0 ? diffIndex : 2;
                AllowCommandsCheck.IsChecked = flag("AllowCommands");
                HardcoreCheck.IsChecked = flag("Hardcore");
                DifficultyLockedCheck.IsChecked = flag("DifficultyLocked");
                InitializedCheck.IsChecked = flag("Initialized");
                TimeBox.Text = text("Time");

                string spawn = text("Spawn");
                string[] spawnParts = string.IsNullOrEmpty(spawn) ? new string[0] : spawn.Split(',');
                SpawnXBox.Text = spawnParts.Length > 0 ? spawnParts[0].Trim() : "0";
                SpawnYBox.Text = spawnParts.Length > 1 ? spawnParts[1].Trim() : "64";
                SpawnZBox.Text = spawnParts.Length > 2 ? spawnParts[2].Trim() : "0";
                string dimension = spawnParts.Length > 3 && !string.IsNullOrEmpty(spawnParts[3].Trim())
                    ? spawnParts[3].Trim() : "minecraft:overworld";
                EnsureDimension(dimension);
                SpawnDimensionBox.Text = dimension;

                KeepInventoryCheck.IsChecked = RuleIsTrue(map, "keepInventory");
                DaylightCycleCheck.IsChecked = RuleIsTrue(map, "doDaylightCycle");
                MobSpawningCheck.IsChecked = RuleIsTrue(map, "doMobSpawning");
                FireTickCheck.IsChecked = RuleIsTrue(map, "doFireTick");
                WeatherCycleCheck.IsChecked = RuleIsTrue(map, "doWeatherCycle");

                _otherRules.Clear();
                _originalOtherRuleNames.Clear();
                foreach (var item in items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
                {
                    if (item.Name == null || !item.Name.StartsWith("GameRule.", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string ruleName = item.Name.Substring("GameRule.".Length);
                    if (IsCommonRule(ruleName) || item.CurrentValue == null) continue;
                    _originalOtherRuleNames.Add(ruleName);
                    _otherRules.Add(new GameRuleEntry
                    {
                        Name = ruleName,
                        Value = Convert.ToString(item.CurrentValue) ?? "",
                    });
                }
                OtherRulesTitle.Text = "其他游戏规则（" + _otherRules.Count + "）";

                try { _dataVersion = LevelDatManager.GetDataVersion(_saveFolder); }
                catch (Exception ex)
                {
                    App.AppLog.RecordCaught(ex, "SaveNbtEditorView 读取 DataVersion 失败");
                    _dataVersion = -1;
                }
                DataVersionText.Text = _dataVersion > 0
                    ? "数据版本 DataVersion：" + _dataVersion +
                      (_dataVersion >= LevelDatManager.MIN_DATA_VERSION_26_1 ? "（26.1+ 新格式）" : "（经典格式）")
                    : "数据版本：未知";
                StatusText.Text = "已读取存档 NBT。修改不会立即写入，请点击右上角「保存修改」。";
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SaveNbtEditorView 读取存档 NBT 失败: " + _saveFolder);
                ShowMessage("读取存档失败", "无法读取 level.dat：\n" + ex.Message);
            }
            finally
            {
                _loading = false;
            }
        }

        private void EnsureDimension(string dimension)
        {
            var items = SpawnDimensionBox.ItemsSource as List<string>;
            if (items == null)
            {
                items = DefaultDimensions.ToList();
                SpawnDimensionBox.ItemsSource = items;
            }
            if (!string.IsNullOrEmpty(dimension) &&
                !items.Any(i => string.Equals(i, dimension, StringComparison.OrdinalIgnoreCase)))
                items.Add(dimension);
        }

        private static bool IsCommonRule(string name)
        {
            return CommonRuleNames.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        }

        private static bool RuleIsTrue(Dictionary<string, ModificationItem> map, string ruleName)
        {
            ModificationItem item;
            if (!map.TryGetValue("GameRule." + ruleName, out item) || item.CurrentValue == null) return false;
            string value = Convert.ToString(item.CurrentValue);
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyHeaderIcon()
        {
            try
            {
                foreach (var candidate in new[] { "icon.png", "icon.jpg", "icon.jpeg", "icon.webp" })
                {
                    string path = Path.Combine(_saveFolder ?? "", candidate);
                    if (!File.Exists(path) || new FileInfo(path).Length == 0) continue;
                    var image = VersionIconResolver.LoadFromFile(path);
                    if (image == null) continue;
                    var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                    brush.Freeze();
                    HeaderIconImage.Background = brush;
                    HeaderIconImage.Visibility = Visibility.Visible;
                    HeaderIconInitial.Visibility = Visibility.Collapsed;
                    return;
                }
                HeaderIconImage.Visibility = Visibility.Collapsed;
                HeaderIconInitial.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "SaveNbtEditorView.ApplyHeaderIcon"); }
        }

        private void AddRuleButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string name = (NewRuleNameBox.Text ?? "").Trim();
                string value = (NewRuleValueBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(name))
                {
                    ShowMessage("添加游戏规则", "请填写规则名称。");
                    return;
                }
                if (IsCommonRule(name))
                {
                    ShowMessage("添加游戏规则", "「" + name + "」是上方常用规则，请直接用复选框修改。");
                    return;
                }
                if (_otherRules.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    ShowMessage("添加游戏规则", "游戏规则「" + name + "」已存在。");
                    return;
                }
                _otherRules.Add(new GameRuleEntry { Name = name, Value = value });
                NewRuleNameBox.Text = "";
                NewRuleValueBox.Text = "";
                OtherRulesTitle.Text = "其他游戏规则（" + _otherRules.Count + "）";
                StatusText.Text = "已添加游戏规则「" + name + "」，点击保存修改后写入。";
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SaveNbtEditorView.AddRuleButton_Click");
            }
        }

        private void RemoveRuleButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var button = sender as Button;
                var rule = button != null ? button.Tag as GameRuleEntry : null;
                if (rule != null)
                {
                    _otherRules.Remove(rule);
                    OtherRulesTitle.Text = "其他游戏规则（" + _otherRules.Count + "）";
                    StatusText.Text = "已移除游戏规则「" + rule.Name + "」，点击保存修改后生效。";
                }
            }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "SaveNbtEditorView.RemoveRuleButton_Click"); }
        }

        private static bool ParseRuleBool(CheckBox box)
        {
            return box != null && box.IsChecked == true;
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            try
            {
                string levelName = (LevelNameBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(levelName))
                {
                    ShowMessage("保存修改", "存档显示名称不能为空。");
                    return;
                }
                int gameType = GameTypeBox.SelectedIndex;
                if (gameType < 0 || gameType > 3)
                {
                    ShowMessage("保存修改", "请选择游戏模式。");
                    return;
                }
                int difficultyIndex = DifficultyBox.SelectedIndex;
                if (difficultyIndex < 0 || difficultyIndex >= DifficultyValues.Length) difficultyIndex = 2;

                long time;
                if (!long.TryParse((TimeBox.Text ?? "").Trim(), out time))
                {
                    ShowMessage("保存修改", "世界时间必须是整数（单位：刻）。");
                    return;
                }
                int sx, sy, sz;
                if (!int.TryParse((SpawnXBox.Text ?? "").Trim(), out sx) ||
                    !int.TryParse((SpawnYBox.Text ?? "").Trim(), out sy) ||
                    !int.TryParse((SpawnZBox.Text ?? "").Trim(), out sz))
                {
                    ShowMessage("保存修改", "出生点 X、Y、Z 必须是整数。");
                    return;
                }
                string dimension = (SpawnDimensionBox.Text ?? "").Trim();
                if (string.IsNullOrEmpty(dimension)) dimension = "minecraft:overworld";

                bool levelNameChanged = !string.Equals(levelName, _originalLevelName, StringComparison.Ordinal);
                if (levelNameChanged)
                {
                    // 提前验证文件夹目标，避免 NBT 已经写入但文件夹重命名失败。
                    try { SaveWorldRename.PlanFolderRename(_saveFolder, levelName); }
                    catch (Exception folderEx)
                    {
                        ShowMessage("保存修改", folderEx.Message);
                        return;
                    }
                }

                var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                rules["keepInventory"] = ParseRuleBool(KeepInventoryCheck) ? "true" : "false";
                rules["doDaylightCycle"] = ParseRuleBool(DaylightCycleCheck) ? "true" : "false";
                rules["doMobSpawning"] = ParseRuleBool(MobSpawningCheck) ? "true" : "false";
                rules["doFireTick"] = ParseRuleBool(FireTickCheck) ? "true" : "false";
                rules["doWeatherCycle"] = ParseRuleBool(WeatherCycleCheck) ? "true" : "false";
                foreach (var rule in _otherRules)
                {
                    string name = (rule.Name ?? "").Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    if (IsCommonRule(name)) continue;
                    rules[name] = rule.Value ?? "";
                }
                foreach (var name in _originalOtherRuleNames)
                {
                    if (!rules.ContainsKey(name)) rules[name] = null; // 删除已移除的规则
                }

                LevelDatManager.ApplyModification(_saveFolder, "LevelName", levelName);
                LevelDatManager.ApplyModification(_saveFolder, "GameType", gameType);
                LevelDatManager.ApplyModification(_saveFolder, "Difficulty", DifficultyValues[difficultyIndex]);
                LevelDatManager.ApplyModification(_saveFolder, "DifficultyLocked", DifficultyLockedCheck.IsChecked == true);
                LevelDatManager.ApplyModification(_saveFolder, "Hardcore", HardcoreCheck.IsChecked == true);
                LevelDatManager.ApplyModification(_saveFolder, "AllowCommands", AllowCommandsCheck.IsChecked == true);
                LevelDatManager.ApplyModification(_saveFolder, "Initialized", InitializedCheck.IsChecked == true);
                LevelDatManager.ApplyModification(_saveFolder, "Time", time);
                LevelDatManager.ApplyModification(_saveFolder, "Spawn",
                    sx + "," + sy + "," + sz + "," + dimension);
                foreach (var kv in rules)
                    LevelDatManager.ApplyModification(_saveFolder, "GameRule." + kv.Key, kv.Value);
                LevelDatManager.UpdateLevelNameInBackupFiles(_saveFolder, levelName);

                bool folderRenamed = false;
                if (levelNameChanged)
                {
                    string desiredFolder = SaveWorldRename.SanitizeFolderName(levelName);
                    if (!string.Equals(Path.GetFileName(_saveFolder.TrimEnd('\\', '/')), desiredFolder,
                            StringComparison.Ordinal))
                    {
                        try
                        {
                            string moved = SaveWorldRename.MoveSaveFolder(_saveFolder, levelName);
                            _saveFolder = moved;
                            _saveName = Path.GetFileName(moved);
                            folderRenamed = true;
                        }
                        catch (Exception folderEx)
                        {
                            App.AppLog.RecordCaught(folderEx, "SaveNbtEditorView 同步重命名存档文件夹失败");
                            StatusText.Text = "NBT 已保存，但存档文件夹重命名失败：" + folderEx.Message;
                            ShowMessage("文件夹重命名失败",
                                "level.dat 和备份文件里的世界名称已保存，但存档文件夹重命名失败：\n" +
                                folderEx.Message);
                        }
                    }
                }

                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[SaveNbtEditor] 已保存存档 NBT: " + _saveFolder + " | 规则数=" + rules.Count);
                LoadFromDisk();
                StatusText.Text = folderRenamed
                    ? "已保存全部修改；存档文件夹、level.dat 和备份文件名称已同步更新。"
                    : "已保存全部修改到 level.dat 和备份文件。";
                if (Saved != null) Saved(this, EventArgs.Empty);
                ShowMessage("保存成功", folderRenamed
                    ? "存档 NBT 已保存。\n存档文件夹、level.dat、level.dat_old / level.dat.old 的世界名称已同步更新。\n重新进入游戏后生效。"
                    : "存档 NBT 已保存。\n重新进入游戏后生效。");
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SaveNbtEditorView.SaveButton_Click");
                ShowMessage("保存失败", "应用修改失败：\n" + ex.Message);
            }
        }

        private void ResurrectButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                bool ok = EmbeddedDialogHost.Confirm("极限模式救急",
                    "将执行以下操作：\n\n" +
                    "• 极限模式保持开启（不关闭 Hardcore）\n" +
                    "• 玩家游戏模式重置为生存\n" +
                    "• 清除死亡位置、死亡计时，补满生命值\n\n" +
                    "建议先关闭游戏并确认存档没有被占用。\n\n确定执行吗？");
                if (!ok) return;
                LevelDatManager.ResurrectHardcorePlayer(_saveFolder);
                App.AppLog.recordLog(App.AppLog.LogLevel.Info,
                    "[SaveNbtEditor] 极限模式救急已执行: " + _saveFolder);
                LoadFromDisk();
                StatusText.Text = "极限模式救急成功：玩家已恢复为生存模式并清除死亡标记，极限模式保持开启。";
                if (Saved != null) Saved(this, EventArgs.Empty);
                ShowMessage("急救成功",
                    "玩家已重置为生存模式，死亡标记已清除，极限模式保持开启。\n重新进入游戏即可继续冒险。");
            }
            catch (Exception ex)
            {
                App.AppLog.RecordCaught(ex, "SaveNbtEditorView.ResurrectButton_Click");
                ShowMessage("急救失败", ex.Message);
            }
        }

        private void ReloadButton_Click(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            LoadFromDisk();
            StatusText.Text = "已重新读取存档 NBT。";
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            try { if (BackRequested != null) BackRequested(this, EventArgs.Empty); }
            catch (Exception ex) { App.AppLog.RecordCaught(ex, "SaveNbtEditorView.BackButton_Click"); }
        }
    }
}
