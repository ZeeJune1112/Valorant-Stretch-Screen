using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ValorantStretch
{
    internal sealed class GameLaunchInfo
    {
        internal string FileName;
        internal string Arguments;
        internal string WorkingDirectory;
        internal string DisplayName;
    }

    internal sealed class GameDisplayState
    {
        internal string ConfigPath;
        internal DateTime LastWriteUtc;
        internal int FullscreenMode = -1;
        internal int PreferredFullscreenMode = -1;
        internal int Width;
        internal int Height;
        internal bool Letterbox;
        internal bool HasLetterbox;
        internal bool UseDesktopResolutionForFullscreen;
        internal bool HasUseDesktopResolutionForFullscreen;

        public override string ToString()
        {
            string account = string.Empty;
            try
            {
                DirectoryInfo windowsClient = new FileInfo(ConfigPath).Directory;
                account = windowsClient != null && windowsClient.Parent != null
                    ? windowsClient.Parent.Name
                    : Path.GetFileName(ConfigPath);
            }
            catch
            {
                account = Path.GetFileName(ConfigPath);
            }
            string modeName = FullscreenMode == 0
                ? "全屏"
                : FullscreenMode == 1
                    ? "全屏窗口"
                    : FullscreenMode == 2 ? "窗口" : "未知";
            return account + "：" + modeName + "（模式 " + FullscreenMode + "）" +
                   "，" + Width + "×" + Height +
                   (HasLetterbox ? (Letterbox ? "，宽屏" : "，填充") : string.Empty) +
                   (HasUseDesktopResolutionForFullscreen && UseDesktopResolutionForFullscreen ? "，跟随桌面" : string.Empty);
        }
    }

    internal static class ValorantConfig
    {
        private const string BackupSuffix = ".valorantstretch.bak";

        internal static List<string> FindConfigFiles()
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string riotRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VALORANT",
                "Saved",
                "Config");
            AddConfigFilesUnder(riotRoot, result, seen);

            string selectedRoot;
            string selectedMessage;
            if (TryResolveProductRoot(UserSettings.CustomGameRoot, out selectedRoot, out selectedMessage))
                AddConfigFilesUnder(Path.Combine(selectedRoot, "live", "ShooterGame", "Saved", "Config"), result, seen);

            string runningLiveRoot;
            if (TryFindRunningGameLiveRoot(out runningLiveRoot))
                AddConfigFilesUnder(Path.Combine(runningLiveRoot, "ShooterGame", "Saved", "Config"), result, seen);

            // The Tencent/WeGame build stores its active configuration beside the
            // game installation instead of under %LOCALAPPDATA%\VALORANT.
            // Probe the common install layouts on every ready fixed drive rather
            // than hard-coding a drive letter or the localized product folder.
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { drives = new DriveInfo[0]; }
            for (int i = 0; i < drives.Length; i++)
            {
                try
                {
                    if (!drives[i].IsReady || drives[i].DriveType != DriveType.Fixed) continue;
                    string driveRoot = drives[i].RootDirectory.FullName;
                    AddKnownRiotConfig(driveRoot, result, seen);
                    string[] railRoots = GetWeGameRailRoots(driveRoot);
                    for (int root = 0; root < railRoots.Length; root++)
                        AddWeGameConfigs(railRoots[root], result, seen);
                }
                catch
                {
                }
            }
            result.Sort(CompareConfigActivity);
            return result;
        }

        private static int CompareConfigActivity(string left, string right)
        {
            try
            {
                int byWrite = File.GetLastWriteTimeUtc(right).CompareTo(File.GetLastWriteTimeUtc(left));
                if (byWrite != 0) return byWrite;
            }
            catch
            {
            }
            // The generic Config\WindowsClient file is a shorter path than an
            // account-specific file and is the CN build's runtime mirror. Prefer
            // it when timestamps are identical (a common same-save occurrence).
            int byLength = (left ?? string.Empty).Length.CompareTo((right ?? string.Empty).Length);
            if (byLength != 0) return byLength;
            return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private static void AddKnownRiotConfig(string driveRoot, List<string> result, HashSet<string> seen)
        {
            AddConfigFilesUnder(
                Path.Combine(driveRoot, "Riot Games", "VALORANT", "live", "ShooterGame", "Saved", "Config"),
                result,
                seen);
        }

        private static void AddWeGameConfigs(string railAppsRoot, List<string> result, HashSet<string> seen)
        {
            if (!Directory.Exists(railAppsRoot)) return;
            string[] appDirectories;
            try { appDirectories = Directory.GetDirectories(railAppsRoot); }
            catch { return; }
            for (int i = 0; i < appDirectories.Length; i++)
            {
                string liveRoot = Path.Combine(appDirectories[i], "live");
                if (!File.Exists(Path.Combine(liveRoot, "VALORANT.exe"))) continue;
                AddConfigFilesUnder(Path.Combine(liveRoot, "ShooterGame", "Saved", "Config"), result, seen);
            }
        }

        private static string[] GetWeGameRailRoots(string driveRoot)
        {
            return new string[]
            {
                Path.Combine(driveRoot, "WeGameApps", "rail_apps"),
                Path.Combine(driveRoot, "Program Files", "WeGame", "WeGameApps", "rail_apps"),
                Path.Combine(driveRoot, "Program Files", "WeGame", "WeGameApps", "WeGameApps", "rail_apps"),
                Path.Combine(driveRoot, "Program Files (x86)", "WeGame", "WeGameApps", "rail_apps"),
                Path.Combine(driveRoot, "Program Files (x86)", "WeGame", "WeGameApps", "WeGameApps", "rail_apps")
            };
        }

        internal static bool TryResolveProductRoot(string selectedPath, out string productRoot, out string message)
        {
            productRoot = string.Empty;
            message = string.Empty;
            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                message = "没有提供游戏目录。";
                return false;
            }

            string candidate;
            try
            {
                candidate = Environment.ExpandEnvironmentVariables(selectedPath.Trim().Trim('"'));
                if (File.Exists(candidate)) candidate = Path.GetDirectoryName(candidate);
                candidate = Path.GetFullPath(candidate);
            }
            catch (Exception ex)
            {
                message = "路径格式无效：" + ex.Message;
                return false;
            }

            if (!Directory.Exists(candidate))
            {
                message = "目录不存在：" + candidate;
                return false;
            }

            DirectoryInfo current = new DirectoryInfo(candidate);
            for (int depth = 0; current != null && depth < 10; depth++, current = current.Parent)
            {
                if (IsProductRoot(current.FullName))
                {
                    productRoot = current.FullName;
                    message = DescribeProductRoot(productRoot);
                    return true;
                }
                if (IsLiveRoot(current.FullName) && current.Parent != null)
                {
                    productRoot = current.Parent.FullName;
                    message = DescribeProductRoot(productRoot);
                    return true;
                }
            }

            // A user may select the WeGame rail_apps library rather than the
            // individual product folder. Accept it only when exactly one
            // VALORANT installation exists below it, avoiding a silent guess.
            string[] children;
            try { children = Directory.GetDirectories(candidate); }
            catch { children = new string[0]; }
            string found = string.Empty;
            for (int i = 0; i < children.Length; i++)
            {
                if (!IsProductRoot(children[i])) continue;
                if (!string.IsNullOrEmpty(found))
                {
                    message = "该目录下检测到多个游戏，请选择具体的《无畏契约》产品目录或 live 文件夹。";
                    return false;
                }
                found = children[i];
            }
            if (!string.IsNullOrEmpty(found))
            {
                productRoot = Path.GetFullPath(found);
                message = DescribeProductRoot(productRoot);
                return true;
            }

            message = "没有找到 live\\VALORANT.exe。请选择包含 live 文件夹的《无畏契约》产品目录，或直接选择 live 文件夹。";
            return false;
        }

        internal static bool TryFindGameInstallation(out string productRoot, out string source)
        {
            productRoot = string.Empty;
            source = string.Empty;

            string runningLiveRoot;
            if (TryFindRunningGameLiveRoot(out runningLiveRoot))
            {
                DirectoryInfo live = new DirectoryInfo(runningLiveRoot);
                if (live.Parent != null)
                {
                    productRoot = live.Parent.FullName;
                    source = "运行中的游戏";
                    return true;
                }
            }

            string selectedMessage;
            if (TryResolveProductRoot(UserSettings.CustomGameRoot, out productRoot, out selectedMessage))
            {
                source = "用户保存的目录";
                return true;
            }

            List<string> configs = FindConfigFiles();
            for (int i = 0; i < configs.Count; i++)
            {
                DirectoryInfo directory;
                try { directory = new FileInfo(configs[i]).Directory; }
                catch { continue; }
                for (int depth = 0; directory != null && depth < 12; depth++, directory = directory.Parent)
                {
                    if (!IsLiveRoot(directory.FullName) || directory.Parent == null) continue;
                    productRoot = directory.Parent.FullName;
                    source = "游戏配置位置";
                    return true;
                }
            }

            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { drives = new DriveInfo[0]; }
            for (int i = 0; i < drives.Length; i++)
            {
                try
                {
                    if (!drives[i].IsReady || drives[i].DriveType != DriveType.Fixed) continue;
                    string driveRoot = drives[i].RootDirectory.FullName;
                    string riotProduct = Path.Combine(driveRoot, "Riot Games", "VALORANT");
                    if (IsProductRoot(riotProduct))
                    {
                        productRoot = riotProduct;
                        source = "Riot 常见目录";
                        return true;
                    }

                    string[] railRoots = GetWeGameRailRoots(driveRoot);
                    for (int root = 0; root < railRoots.Length; root++)
                    {
                        if (!Directory.Exists(railRoots[root])) continue;
                        string[] products;
                        try { products = Directory.GetDirectories(railRoots[root]); }
                        catch { continue; }
                        for (int product = 0; product < products.Length; product++)
                        {
                            if (!IsProductRoot(products[product])) continue;
                            productRoot = products[product];
                            source = "WeGame 游戏库";
                            return true;
                        }
                    }
                }
                catch
                {
                }
            }

            source = "未自动找到；请手动选择游戏目录";
            return false;
        }

        private static bool TryFindRunningGameLiveRoot(out string liveRoot)
        {
            liveRoot = string.Empty;
            string[] processNames = { "VALORANT-Win64-Shipping", "VALORANT" };
            for (int name = 0; name < processNames.Length; name++)
            {
                Process[] processes = Process.GetProcessesByName(processNames[name]);
                for (int i = 0; i < processes.Length; i++)
                {
                    try
                    {
                        string executable = processes[i].MainModule.FileName;
                        DirectoryInfo directory = new FileInfo(executable).Directory;
                        for (int depth = 0; directory != null && depth < 12; depth++, directory = directory.Parent)
                        {
                            if (!IsLiveRoot(directory.FullName)) continue;
                            liveRoot = directory.FullName;
                            return true;
                        }
                    }
                    catch
                    {
                    }
                    finally
                    {
                        processes[i].Dispose();
                    }
                }
            }
            return false;
        }

        private static bool IsProductRoot(string path)
        {
            return !string.IsNullOrEmpty(path) && IsLiveRoot(Path.Combine(path, "live"));
        }

        private static bool IsLiveRoot(string path)
        {
            return !string.IsNullOrEmpty(path) &&
                   Directory.Exists(path) &&
                   File.Exists(Path.Combine(path, "VALORANT.exe"));
        }

        private static string DescribeProductRoot(string productRoot)
        {
            string aclos = Path.Combine(productRoot, "ACLOS", "aclos-launcher.exe");
            string launcher = Path.Combine(productRoot, "WeGameLauncher", "launcher.exe");
            if (File.Exists(aclos)) return "已验证国服目录和 ACLOS 直达启动器：" + productRoot;
            if (File.Exists(launcher)) return "已验证国服目录和 WeGame 启动器：" + productRoot;
            return "已验证 VALORANT 安装目录：" + productRoot;
        }

        private static void AddConfigFilesUnder(string root, List<string> result, HashSet<string> seen)
        {
            if (!Directory.Exists(root)) return;
            try
            {
                string[] files = Directory.GetFiles(root, "GameUserSettings.ini", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    string fullPath = Path.GetFullPath(files[i]);
                    if (seen.Add(fullPath)) result.Add(fullPath);
                }
            }
            catch
            {
            }
        }

        internal static int PrepareConfigs(int width, int height, out string message)
        {
            return PrepareConfigs(width, height, 0, out message);
        }

        internal static int PrepareConfigs(int width, int height, int fullscreenMode, out string message)
        {
            List<string> files = FindConfigFiles();
            if (files.Count == 0)
            {
                message = "未找到 GameUserSettings.ini；请先启动一次游戏。显示切换仍可继续。";
                return 0;
            }

            int updated = 0;
            List<string> errors = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                try
                {
                    string path = files[i];
                    string backup = path + BackupSuffix;
                    if (!File.Exists(backup)) File.Copy(path, backup, false);

                    Encoding encoding;
                    string text;
                    using (StreamReader reader = new StreamReader(path, Encoding.UTF8, true))
                    {
                        text = reader.ReadToEnd();
                        encoding = reader.CurrentEncoding;
                    }
                    string rewritten = UpdateSettingsText(text, width, height, fullscreenMode);
                    if (!string.Equals(text, rewritten, StringComparison.Ordinal))
                    {
                        File.WriteAllText(path, rewritten, encoding);
                        updated++;
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(Path.GetFileName(Path.GetDirectoryName(files[i])) + ": " + ex.Message);
                }
            }

            if (errors.Count > 0)
                message = "更新 " + updated + " 个配置；部分失败：" + string.Join("；", errors.ToArray());
            else
                message = "已备份并更新 " + updated + " 个游戏配置。";
            return updated;
        }

        internal static bool TryVerifyPreparedConfigs(int width, int height, out string message)
        {
            return TryVerifyPreparedConfigs(width, height, 0, out message);
        }

        internal static bool TryVerifyPreparedConfigs(int width, int height, int fullscreenMode, out string message)
        {
            List<string> files = FindConfigFiles();
            if (files.Count == 0)
            {
                message = "未找到可复核的 GameUserSettings.ini。";
                return false;
            }

            for (int i = 0; i < files.Count; i++)
            {
                GameDisplayState state;
                string stateMessage;
                if (!TryReadDisplayState(files[i], out state, out stateMessage))
                {
                    message = stateMessage;
                    return false;
                }
                bool matches = state.FullscreenMode == fullscreenMode &&
                               state.PreferredFullscreenMode == fullscreenMode &&
                               state.Width == width &&
                               state.Height == height &&
                               state.HasLetterbox &&
                               !state.Letterbox &&
                               (fullscreenMode != 1 ||
                                (state.HasUseDesktopResolutionForFullscreen && state.UseDesktopResolutionForFullscreen));
                if (!matches)
                {
                    message = "配置未达到模式 " + fullscreenMode + " + 填充" +
                              (fullscreenMode == 1 ? " + 跟随桌面" : string.Empty) + "：" + state;
                    return false;
                }
            }

            message = files.Count + " 个账号配置均为模式 " + fullscreenMode + "、" + width + "×" + height + "、填充" +
                      (fullscreenMode == 1 ? "、跟随桌面" : string.Empty);
            return true;
        }

        internal static bool HasBackups()
        {
            List<string> files = FindConfigFiles();
            for (int i = 0; i < files.Count; i++)
            {
                try
                {
                    if (File.Exists(files[i] + BackupSuffix)) return true;
                }
                catch
                {
                }
            }
            return false;
        }

        internal static int BackupConfigs(out string message)
        {
            List<string> files = FindConfigFiles();
            int backedUp = 0;
            List<string> errors = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                try
                {
                    string backup = files[i] + BackupSuffix;
                    if (!File.Exists(backup))
                    {
                        File.Copy(files[i], backup, false);
                        backedUp++;
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(Path.GetFileName(Path.GetDirectoryName(files[i])) + ": " + ex.Message);
                }
            }
            message = errors.Count == 0
                ? "已保护 " + backedUp + " 个游戏配置备份。"
                : "已保护 " + backedUp + " 个配置；部分备份失败：" + string.Join("；", errors.ToArray());
            return backedUp;
        }

        internal static bool TryReadFullscreenMode(out int mode, out string message)
        {
            mode = -1;
            List<string> files = FindConfigFiles();
            if (files.Count == 0)
            {
                message = "未找到游戏显示配置。";
                return false;
            }

            for (int i = 0; i < files.Count; i++)
            {
                try
                {
                    string text = File.ReadAllText(files[i], Encoding.UTF8);
                    Match match = Regex.Match(text, @"(?mi)^FullscreenMode\s*=\s*(\d+)\s*$");
                    int parsed;
                    if (match.Success && int.TryParse(match.Groups[1].Value, out parsed))
                    {
                        mode = parsed;
                        message = "已读取游戏显示模式 " + parsed + "。";
                        return true;
                    }
                }
                catch
                {
                }
            }

            message = "游戏配置中没有 FullscreenMode。";
            return false;
        }

        internal static bool TryReadActiveDisplayState(out GameDisplayState state, out string message)
        {
            List<string> files = FindConfigFiles();
            if (TrySelectActiveDisplayState(files, out state, out message))
            {
                message = "活跃配置 " + state;
                return true;
            }
            message = files.Count == 0 ? "未找到游戏显示配置。" : message;
            return false;
        }

        internal static bool TrySelectActiveDisplayState(IList<string> files, out GameDisplayState state, out string message)
        {
            state = null;
            string lastError = "无法读取活跃游戏显示配置。";
            if (files == null || files.Count == 0)
            {
                message = "未找到游戏显示配置。";
                return false;
            }

            for (int i = 0; i < files.Count; i++)
            {
                GameDisplayState candidate;
                string candidateMessage;
                if (!TryReadDisplayState(files[i], out candidate, out candidateMessage))
                {
                    lastError = candidateMessage;
                    continue;
                }
                state = candidate;
                message = candidateMessage;
                return true;
            }
            message = lastError;
            return false;
        }

        internal static bool WaitForRunningGameDisplayMode(
            int expectedMode,
            int expectedWidth,
            int expectedHeight,
            bool requireFill,
            int timeoutMilliseconds,
            int stableMilliseconds,
            out string message)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            DateTime stableSince = DateTime.MinValue;
            string last = "尚未读取游戏状态";
            List<string> configFiles = FindConfigFiles();
            GameDisplayState selectedState;
            string selectedMessage;
            if (!TrySelectActiveDisplayState(configFiles, out selectedState, out selectedMessage))
            {
                message = selectedMessage;
                return false;
            }
            while (DateTime.UtcNow < deadline)
            {
                bool coversDisplay;
                string windowMessage;
                bool hasWindow = TryGetRunningGamePresentation(out coversDisplay, out windowMessage);
                GameDisplayState state = null;
                string stateMessage = "未找到活跃游戏配置";
                // The CN/WeGame build can update the generic WindowsClient file
                // after the account file. Re-select on every pass so the runtime
                // write-back (especially bShouldLetterbox) is the source of truth.
                configFiles.Sort(CompareConfigActivity);
                bool hasState = TrySelectActiveDisplayState(configFiles, out state, out stateMessage);
                if (hasState) stateMessage = "活跃配置 " + state;
                bool stateMatches = hasState && MatchesExpectedDisplayState(
                    state,
                    expectedMode,
                    expectedWidth,
                    expectedHeight,
                    requireFill);

                bool presentationMatches = expectedMode == 2 ? hasWindow && !coversDisplay : hasWindow && coversDisplay;
                if (stateMatches && presentationMatches)
                {
                    if (stableSince == DateTime.MinValue) stableSince = DateTime.UtcNow;
                    if ((DateTime.UtcNow - stableSince).TotalMilliseconds >= stableMilliseconds)
                    {
                        message = stateMessage + "；" + windowMessage;
                        return true;
                    }
                }
                else
                {
                    stableSince = DateTime.MinValue;
                }

                last = (hasState ? stateMessage : "配置：" + stateMessage) + "；" + windowMessage;
                Thread.Sleep(220);
            }
            message = "期望模式 " + expectedMode +
                      (expectedWidth > 0 ? "、" + expectedWidth + "×" + expectedHeight : string.Empty) +
                      (requireFill ? "、填充" : string.Empty) + "；最后检测到：" + last;
            return false;
        }

        internal static bool MatchesExpectedDisplayState(
            GameDisplayState state,
            int expectedMode,
            int expectedWidth,
            int expectedHeight,
            bool requireFill)
        {
            if (state == null || state.FullscreenMode != expectedMode) return false;
            if (state.PreferredFullscreenMode >= 0 && state.PreferredFullscreenMode != expectedMode) return false;
            if (expectedWidth > 0 && (state.Width != expectedWidth || state.Height != expectedHeight)) return false;
            if (requireFill && (!state.HasLetterbox || state.Letterbox)) return false;
            return true;
        }

        private static bool TryReadDisplayState(string path, out GameDisplayState state, out string message)
        {
            state = null;
            try
            {
                string text = File.ReadAllText(path, Encoding.UTF8);
                GameDisplayState parsed = new GameDisplayState();
                parsed.ConfigPath = path;
                parsed.LastWriteUtc = File.GetLastWriteTimeUtc(path);
                parsed.FullscreenMode = ReadIntValue(text, "FullscreenMode", -1);
                // The generic WindowsClient file written by the CN build often
                // omits FullscreenMode but still records the live mode in the two
                // confirmed/preferred keys. Ignoring it hid the game's real
                // letterbox write-back and produced false success reports.
                if (parsed.FullscreenMode < 0)
                    parsed.FullscreenMode = ReadIntValue(text, "LastConfirmedFullscreenMode", -1);
                if (parsed.FullscreenMode < 0)
                    parsed.FullscreenMode = ReadIntValue(text, "PreferredFullscreenMode", -1);
                parsed.PreferredFullscreenMode = ReadIntValue(text, "PreferredFullscreenMode", -1);
                parsed.Width = ReadIntValue(text, "ResolutionSizeX", 0);
                parsed.Height = ReadIntValue(text, "ResolutionSizeY", 0);
                bool letterbox;
                parsed.HasLetterbox = TryReadBoolValue(text, "bShouldLetterbox", out letterbox);
                parsed.Letterbox = letterbox;
                bool useDesktopResolution;
                parsed.HasUseDesktopResolutionForFullscreen = TryReadBoolValue(
                    text,
                    "bUseDesktopResolutionForFullscreen",
                    out useDesktopResolution);
                parsed.UseDesktopResolutionForFullscreen = useDesktopResolution;
                if (parsed.FullscreenMode < 0)
                {
                    message = "配置缺少 FullscreenMode：" + path;
                    return false;
                }
                state = parsed;
                message = parsed.ToString();
                return true;
            }
            catch (Exception ex)
            {
                message = "读取配置失败：" + ex.Message;
                return false;
            }
        }

        private static int ReadIntValue(string text, string key, int fallback)
        {
            Match match = Regex.Match(text, @"(?mi)^" + Regex.Escape(key) + @"\s*=\s*(-?\d+)\s*$");
            int value;
            return match.Success && int.TryParse(match.Groups[1].Value, out value) ? value : fallback;
        }

        private static bool TryReadBoolValue(string text, string key, out bool value)
        {
            value = false;
            Match match = Regex.Match(text, @"(?mi)^" + Regex.Escape(key) + @"\s*=\s*(True|False|1|0)\s*$");
            if (!match.Success) return false;
            string raw = match.Groups[1].Value;
            value = string.Equals(raw, "True", StringComparison.OrdinalIgnoreCase) || raw == "1";
            return true;
        }

        internal static string UpdateSettingsText(string text, int width, int height)
        {
            return UpdateSettingsText(text, width, height, 0);
        }

        internal static string UpdateSettingsText(string text, int width, int height, int fullscreenMode)
        {
            if (text == null) text = string.Empty;
            string newline = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            Match section = Regex.Match(
                text,
                @"(?mi)^\[/Script/(?:ShooterGame\.)?ShooterGameUserSettings\]\s*$",
                RegexOptions.CultureInvariant);

            if (!section.Success)
            {
                if (text.Length > 0 && !text.EndsWith(newline, StringComparison.Ordinal)) text += newline;
                text += "[/Script/ShooterGame.ShooterGameUserSettings]" + newline;
                section = Regex.Match(text, @"(?mi)^\[/Script/(?:ShooterGame\.)?ShooterGameUserSettings\]\s*$");
            }

            int bodyStart = section.Index + section.Length;
            Match nextSection = Regex.Match(text.Substring(bodyStart), @"(?m)^\[[^\r\n]+\]\s*$");
            int bodyEnd = nextSection.Success ? bodyStart + nextSection.Index : text.Length;
            string body = text.Substring(bodyStart, bodyEnd - bodyStart);

            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            values["ResolutionSizeX"] = width.ToString();
            values["ResolutionSizeY"] = height.ToString();
            values["LastUserConfirmedResolutionSizeX"] = width.ToString();
            values["LastUserConfirmedResolutionSizeY"] = height.ToString();
            values["DesiredScreenWidth"] = width.ToString();
            values["DesiredScreenHeight"] = height.ToString();
            values["LastUserConfirmedDesiredScreenWidth"] = width.ToString();
            values["LastUserConfirmedDesiredScreenHeight"] = height.ToString();
            values["WindowPosX"] = "0";
            values["WindowPosY"] = "0";
            values["FullscreenMode"] = fullscreenMode.ToString();
            values["LastConfirmedFullscreenMode"] = fullscreenMode.ToString();
            values["PreferredFullscreenMode"] = fullscreenMode.ToString();
            values["bShouldLetterbox"] = "False";
            values["bLastConfirmedShouldLetterbox"] = "False";
            // Windowed-fullscreen must follow the active desktop resolution.
            // Keeping this False pins the borderless client to a stale configured
            // size; when VALORANT regains focus it can submit that mode to Windows
            // and undo the externally applied stretch.
            values["bUseDesktopResolutionForFullscreen"] = fullscreenMode == 1 ? "True" : "False";

            foreach (KeyValuePair<string, string> pair in values)
            {
                string pattern = @"(?mi)^" + Regex.Escape(pair.Key) + @"[^\S\r\n]*=[^\r\n]*";
                if (Regex.IsMatch(body, pattern))
                    body = Regex.Replace(body, pattern, pair.Key + "=" + pair.Value);
                else
                {
                    if (body.Length == 0 || (!body.EndsWith("\r\n", StringComparison.Ordinal) && !body.EndsWith("\n", StringComparison.Ordinal)))
                        body += newline;
                    body += pair.Key + "=" + pair.Value + newline;
                }
            }

            return text.Substring(0, bodyStart) + body + text.Substring(bodyEnd);
        }

        internal static int RestoreBackups(out string message)
        {
            List<string> configFiles = FindConfigFiles();
            int restored = 0;
            for (int i = 0; i < configFiles.Count; i++)
            {
                try
                {
                    string original = configFiles[i];
                    string backup = original + BackupSuffix;
                    if (!File.Exists(backup)) continue;
                    File.Copy(backup, original, true);
                    File.Delete(backup);
                    restored++;
                }
                catch
                {
                }
            }
            message = restored > 0 ? "已恢复 " + restored + " 个游戏配置备份。" : "没有待恢复的游戏配置备份。";
            return restored;
        }

        internal static bool TryGetRunningGameWindow(out IntPtr window, out string message)
        {
            window = IntPtr.Zero;
            Process[] candidates = Process.GetProcessesByName("VALORANT-Win64-Shipping");
            if (candidates.Length == 0)
            {
                message = "未检测到正在运行的《无畏契约》。";
                return false;
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                try
                {
                    if (candidates[i].MainWindowHandle != IntPtr.Zero)
                    {
                        window = candidates[i].MainWindowHandle;
                        break;
                    }
                }
                catch
                {
                }
            }
            if (window == IntPtr.Zero)
            {
                message = "检测到游戏进程，但游戏窗口尚未准备好。";
                return false;
            }

            message = "已检测到游戏窗口。";
            return true;
        }

        internal static bool TryFindGameLauncher(out GameLaunchInfo info, out string message)
        {
            info = null;

            string discoveredRoot;
            string discoverySource;
            if (TryFindGameInstallation(out discoveredRoot, out discoverySource))
            {
                GameLaunchInfo discoveredInfo;
                if (TryFindWeGameLaunchInfo(discoveredRoot, out discoveredInfo))
                {
                    info = discoveredInfo;
                    message = "已通过" + discoverySource + "定位 " + info.DisplayName + "。";
                    return true;
                }
                string discoveredGame = Path.Combine(discoveredRoot, "live", "VALORANT.exe");
                if (File.Exists(discoveredGame))
                {
                    info = NewLaunchInfo(discoveredGame, string.Empty, "VALORANT 启动程序");
                    message = "已通过" + discoverySource + "定位 " + info.DisplayName + "。";
                    return true;
                }
            }

            List<string> configs = FindConfigFiles();
            for (int i = 0; i < configs.Count; i++)
            {
                DirectoryInfo directory;
                try { directory = new FileInfo(configs[i]).Directory; }
                catch { continue; }
                for (int depth = 0; directory != null && depth < 10; depth++, directory = directory.Parent)
                {
                    if (!string.Equals(directory.Name, "live", StringComparison.OrdinalIgnoreCase)) continue;
                    string gameExecutable = Path.Combine(directory.FullName, "VALORANT.exe");
                    if (!File.Exists(gameExecutable)) continue;
                    GameLaunchInfo weGameInfo;
                    if (directory.Parent != null && TryFindWeGameLaunchInfo(directory.Parent.FullName, out weGameInfo))
                    {
                        info = weGameInfo;
                        message = "已定位 " + info.DisplayName + "。";
                        return true;
                    }

                    info = NewLaunchInfo(gameExecutable, string.Empty, "VALORANT 启动程序");
                    message = "已定位 " + info.DisplayName + "。";
                    return true;
                }
            }

            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { drives = new DriveInfo[0]; }
            for (int i = 0; i < drives.Length; i++)
            {
                try
                {
                    if (!drives[i].IsReady || drives[i].DriveType != DriveType.Fixed) continue;
                    string driveRoot = drives[i].RootDirectory.FullName;
                    string[] railRoots = GetWeGameRailRoots(driveRoot);
                    for (int root = 0; root < railRoots.Length; root++)
                    {
                        string railAppsRoot = railRoots[root];
                        if (!Directory.Exists(railAppsRoot)) continue;
                        string[] appDirectories;
                        try { appDirectories = Directory.GetDirectories(railAppsRoot); }
                        catch { continue; }
                        for (int app = 0; app < appDirectories.Length; app++)
                        {
                            string game = Path.Combine(appDirectories[app], "live", "VALORANT.exe");
                            GameLaunchInfo weGameInfo;
                            if (!File.Exists(game) || !TryFindWeGameLaunchInfo(appDirectories[app], out weGameInfo)) continue;
                            info = weGameInfo;
                            message = "已定位 " + info.DisplayName + "。";
                            return true;
                        }
                    }

                    string riotClient = Path.Combine(driveRoot, "Riot Games", "Riot Client", "RiotClientServices.exe");
                    if (File.Exists(riotClient))
                    {
                        info = NewLaunchInfo(
                            riotClient,
                            "--launch-product=valorant --launch-patchline=live",
                            "Riot Client");
                        message = "已定位 " + info.DisplayName + "。";
                        return true;
                    }
                }
                catch
                {
                }
            }

            message = "没有找到 WeGame 国服启动器或 Riot Client。";
            return false;
        }

        private static bool TryFindWeGameLaunchInfo(string productRoot, out GameLaunchInfo info)
        {
            info = null;
            if (string.IsNullOrEmpty(productRoot)) return false;

            // The CN client may expose a product-local launcher that goes directly
            // through ACLOS instead of merely opening the WeGame home window.
            string aclosLauncher = Path.Combine(productRoot, "ACLOS", "aclos-launcher.exe");
            if (File.Exists(aclosLauncher))
            {
                info = NewLaunchInfo(aclosLauncher, string.Empty, "WeGame 国服 ACLOS 直达启动器");
                return true;
            }

            string weGameLauncher = Path.Combine(productRoot, "WeGameLauncher", "launcher.exe");
            if (File.Exists(weGameLauncher))
            {
                info = NewLaunchInfo(weGameLauncher, string.Empty, "WeGame 国服启动器");
                return true;
            }
            return false;
        }

        internal static bool TryLaunchGame(out string launchPath, out string message)
        {
            launchPath = string.Empty;
            GameLaunchInfo info;
            if (!TryFindGameLauncher(out info, out message)) return false;
            try
            {
                ProcessStartInfo start = new ProcessStartInfo();
                start.FileName = info.FileName;
                start.Arguments = info.Arguments ?? string.Empty;
                start.WorkingDirectory = info.WorkingDirectory;
                start.UseShellExecute = true;
                Process.Start(start);
                launchPath = info.FileName;
                message = "已通过" + info.DisplayName + "发送启动请求。";
                return true;
            }
            catch (Exception ex)
            {
                message = "启动游戏失败：" + ex.Message;
                return false;
            }
        }

        internal static bool IsGameStarting()
        {
            return IsLoginProcessRunning() || IsShippingGameRunning();
        }

        internal static bool IsLoginProcessRunning()
        {
            return Process.GetProcessesByName("VALORANT").Length > 0 ||
                   Process.GetProcessesByName("aclos-launcher").Length > 0;
        }

        internal static bool IsShippingGameRunning()
        {
            return Process.GetProcessesByName("VALORANT-Win64-Shipping").Length > 0;
        }

        internal static bool IsWeGameRunning()
        {
            return Process.GetProcessesByName("wegame").Length > 0 ||
                   Process.GetProcessesByName("wegame_env").Length > 0 ||
                   Process.GetProcessesByName("rail").Length > 0;
        }

        internal static bool TryRestartWeGame(out string message)
        {
            if (IsGameStarting())
            {
                message = "检测到游戏正在启动，跳过 WeGame 重启。";
                return false;
            }

            string otherGame;
            if (TryFindOtherWeGameGame(out otherGame))
            {
                message = "检测到其他 WeGame 游戏正在运行（" + otherGame + "），为避免中断游戏，已取消自动重启 WeGame。";
                return false;
            }

            string[] processNames = { "wegame", "wegame_env", "rail", "tgp_daemon" };
            int currentSession = Process.GetCurrentProcess().SessionId;
            List<Process> targets = new List<Process>();
            for (int i = 0; i < processNames.Length; i++)
            {
                Process[] processes = Process.GetProcessesByName(processNames[i]);
                for (int p = 0; p < processes.Length; p++)
                {
                    try
                    {
                        if (processes[p].SessionId == currentSession) targets.Add(processes[p]);
                    }
                    catch
                    {
                    }
                }
            }

            if (targets.Count == 0)
            {
                message = "没有需要重启的 WeGame 后台进程。";
                return true;
            }

            for (int i = 0; i < targets.Count; i++)
            {
                try { targets[i].CloseMainWindow(); }
                catch { }
            }
            Thread.Sleep(2200);

            int stopped = 0;
            List<string> errors = new List<string>();
            for (int i = 0; i < targets.Count; i++)
            {
                try
                {
                    targets[i].Refresh();
                    if (!targets[i].HasExited) targets[i].Kill();
                    targets[i].WaitForExit(2500);
                    stopped++;
                }
                catch (Exception ex)
                {
                    errors.Add(targets[i].ProcessName + ": " + ex.Message);
                }
            }

            if (errors.Count > 0)
            {
                message = "WeGame 后台未完全停止：" + string.Join("；", errors.ToArray());
                return false;
            }
            message = "已重启前清理 " + stopped + " 个 WeGame 后台进程。";
            return true;
        }

        private static bool TryFindOtherWeGameGame(out string processName)
        {
            processName = string.Empty;
            Process[] processes = Process.GetProcesses();
            int currentSession = Process.GetCurrentProcess().SessionId;
            for (int i = 0; i < processes.Length; i++)
            {
                try
                {
                    if (processes[i].SessionId != currentSession) continue;
                    string path = processes[i].MainModule.FileName;
                    if (string.IsNullOrEmpty(path) || path.IndexOf("\\WeGameApps\\rail_apps\\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string name = processes[i].ProcessName;
                    if (name.Equals("VALORANT", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("VALORANT-Win64-Shipping", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("launcher", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("bugreport", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("TenioDL", StringComparison.OrdinalIgnoreCase))
                        continue;
                    processName = name;
                    return true;
                }
                catch
                {
                }
            }
            return false;
        }

        private static GameLaunchInfo NewLaunchInfo(string fileName, string arguments, string displayName)
        {
            GameLaunchInfo info = new GameLaunchInfo();
            info.FileName = fileName;
            info.Arguments = arguments;
            info.WorkingDirectory = Path.GetDirectoryName(fileName);
            info.DisplayName = displayName;
            return info;
        }

        internal static bool TryActivateRunningGame(out string message)
        {
            return TryActivateRunningGame(5000, out message);
        }

        internal static bool TryActivateRunningGame(int timeoutMilliseconds, out string message)
        {
            IntPtr window;
            if (!TryGetRunningGameWindow(out window, out message)) return false;

            const int SW_RESTORE = 9;
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(500, timeoutMilliseconds));
            int attempts = 0;
            bool usedThreadInput = false;

            while (DateTime.UtcNow < deadline)
            {
                attempts++;
                if (!IsWindow(window))
                {
                    if (!TryGetRunningGameWindow(out window, out message)) return false;
                }

                ShowWindowAsync(window, SW_RESTORE);
                BringWindowToTop(window);
                SetForegroundWindow(window);

                if (IsGameProcessForeground(window))
                {
                    message = "游戏窗口已置于前台（尝试 " + attempts + " 次）。";
                    return true;
                }

                // Windows deliberately restricts foreground changes when focus
                // belongs to another input queue. A display-mode transition can
                // briefly return focus to Explorer or this control panel, so a
                // single SetForegroundWindow call is not a reliable failure.
                // Temporarily join the input queues, request activation, then
                // detach immediately. This stays at the normal desktop/window
                // API level and does not inject into or inspect the game process.
                if (attempts >= 2)
                {
                    usedThreadInput = true;
                    TryActivateWithAttachedInput(window);
                    if (IsGameProcessForeground(window))
                    {
                        message = "游戏窗口已重新取得前台焦点（尝试 " + attempts + " 次）。";
                        return true;
                    }
                }

                Thread.Sleep(attempts < 3 ? 180 : 320);
            }

            message = "Windows 在 " + attempts + " 次尝试后仍未允许切换到游戏窗口。" +
                      (usedThreadInput ? " 已执行前台线程焦点恢复。" : string.Empty);
            return false;
        }

        private static bool IsGameProcessForeground(IntPtr gameWindow)
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero) return false;
            if (foreground == gameWindow) return true;

            uint gameProcessId;
            uint foregroundProcessId;
            GetWindowThreadProcessId(gameWindow, out gameProcessId);
            GetWindowThreadProcessId(foreground, out foregroundProcessId);
            return gameProcessId != 0 && gameProcessId == foregroundProcessId;
        }

        private static void TryActivateWithAttachedInput(IntPtr window)
        {
            IntPtr foreground = GetForegroundWindow();
            uint ignoredProcessId;
            uint currentThread = GetCurrentThreadId();
            uint targetThread = GetWindowThreadProcessId(window, out ignoredProcessId);
            uint foregroundThread = foreground == IntPtr.Zero
                ? 0
                : GetWindowThreadProcessId(foreground, out ignoredProcessId);
            bool attachedForeground = false;
            bool attachedTarget = false;

            try
            {
                if (foregroundThread != 0 && foregroundThread != currentThread)
                    attachedForeground = AttachThreadInput(currentThread, foregroundThread, true);
                if (targetThread != 0 && targetThread != currentThread && targetThread != foregroundThread)
                    attachedTarget = AttachThreadInput(currentThread, targetThread, true);

                ShowWindowAsync(window, 9);
                BringWindowToTop(window);
                SetForegroundWindow(window);
                SetActiveWindow(window);
                SetFocus(window);
            }
            finally
            {
                if (attachedTarget) AttachThreadInput(currentThread, targetThread, false);
                if (attachedForeground) AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        internal static bool TryToggleFullscreen(out string message)
        {
            if (!TryActivateRunningGame(out message)) return false;
            Thread.Sleep(350);

            // Alt+Enter is a normal Windows/Unreal display-mode shortcut. It does
            // not inject into the game process or read game memory.
            const byte VK_MENU = 0x12;
            const byte VK_RETURN = 0x0D;
            const uint KEYEVENTF_KEYUP = 0x0002;
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_RETURN, 0, 0, UIntPtr.Zero);
            keybd_event(VK_RETURN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            message = "已发送全屏模式切换快捷键。";
            return true;
        }

        internal static bool TryApplyVideoDisplaySettings(int fullscreenMode, bool fill, out string message)
        {
            if (fullscreenMode < 0 || fullscreenMode > 2)
            {
                message = "不支持的游戏显示模式 " + fullscreenMode + "。";
                return false;
            }

            IntPtr window;
            if (!TryGetRunningGameWindow(out window, out message)) return false;
            string activationMessage;
            if (!TryActivateRunningGame(5000, out activationMessage))
            {
                message = activationMessage;
                return false;
            }

            POINT originalCursor;
            bool restoreCursor = GetCursorPos(out originalCursor);
            bool settingsInteractionStarted = false;
            try
            {
                // The supplied tutorial changes these values through the game's
                // Video > General page. Writing GameUserSettings.ini while the
                // game is running is insufficient because the live settings
                // object otherwise writes its old Windowed value back to disk.
                TapKey(VK_ESCAPE);
                settingsInteractionStarted = true;
                Thread.Sleep(700);

                // Top-level Video tab and its General sub-tab.
                if (!TryClickClientRelative(window, 0.582, 0.038, out message)) return false;
                Thread.Sleep(320);
                if (!TryClickClientRelative(window, 0.456, 0.085, out message)) return false;
                Thread.Sleep(420);

                // Display mode dropdown. The game orders its entries as
                // Fullscreen, Windowed Fullscreen, Windowed.
                if (!TryClickClientRelative(window, 0.592, 0.128, out message)) return false;
                Thread.Sleep(180);
                TapKey(VK_HOME);
                for (int i = 0; i < fullscreenMode; i++) TapKey(VK_DOWN);
                TapKey(VK_RETURN);
                Thread.Sleep(1100);

                if ((fullscreenMode == 0 || fullscreenMode == 1) && fill)
                {
                    // "Fill" in the stretch-mode row from the tutorial.
                    if (!TryClickClientRelative(window, 0.652, 0.326, out message)) return false;
                    Thread.Sleep(260);
                }

                // Apply, then reacquire the game as the foreground target before
                // pressing Enter. A display-mode change can temporarily hand focus
                // to Explorer or this tool; sending Enter without this check used
                // to confirm the wrong window while the game silently reverted.
                if (!TryClickClientRelative(window, 0.487, 0.389, out message)) return false;
                Thread.Sleep(900);
                string confirmationFocusMessage;
                if (!TryActivateRunningGame(3000, out confirmationFocusMessage))
                {
                    message = "已点击应用，但无法安全确认游戏分辨率对话框：" + confirmationFocusMessage;
                    return false;
                }
                TapKey(VK_RETURN);
                Thread.Sleep(1500);
                message = activationMessage + " " + confirmationFocusMessage + " " + (fullscreenMode == 0
                    ? "已提交“全屏 + 填充”操作，等待游戏状态复核。"
                    : fill
                        ? "已提交“全屏窗口 + 填充”操作，等待游戏状态复核。"
                        : "已提交“全屏窗口”操作，等待游戏状态复核。");
                return true;
            }
            finally
            {
                // Applying a display option leaves VALORANT's settings page
                // open. The workflow calls this method twice; without closing it
                // here, the next call's opening Escape actually closes settings
                // and all later clicks land on gameplay while appearing to work.
                if (settingsInteractionStarted)
                {
                    Thread.Sleep(220);
                    string closeFocusMessage;
                    if (TryActivateRunningGame(2000, out closeFocusMessage))
                    {
                        TapKey(VK_ESCAPE);
                        Thread.Sleep(420);
                    }
                }
                if (restoreCursor) SetCursorPos(originalCursor.X, originalCursor.Y);
            }
        }

        private static bool TryClickClientRelative(IntPtr window, double relativeX, double relativeY, out string message)
        {
            RECT client;
            if (!GetClientRect(window, out client))
            {
                message = "无法读取游戏客户区，不能自动点击画面设置。";
                return false;
            }
            int width = client.Right - client.Left;
            int height = client.Bottom - client.Top;
            if (width < 640 || height < 480)
            {
                message = "游戏窗口过小，不能安全自动点击画面设置。";
                return false;
            }

            POINT origin = new POINT();
            if (!ClientToScreen(window, ref origin))
            {
                message = "无法定位游戏客户区。";
                return false;
            }

            int x = origin.X + (int)Math.Round((width - 1) * relativeX);
            int y = origin.Y + (int)Math.Round((height - 1) * relativeY);
            if (!SetCursorPos(x, y))
            {
                message = "Windows 拒绝移动鼠标到游戏设置。";
                return false;
            }
            mouse_event(MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(55);
            mouse_event(MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
            message = "成功";
            return true;
        }

        private static void TapKey(byte key)
        {
            keybd_event(key, 0, 0, UIntPtr.Zero);
            Thread.Sleep(45);
            keybd_event(key, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            Thread.Sleep(70);
        }

        internal static bool WaitForRunningGameFullscreen(int timeoutMilliseconds, out string message)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            string last = "尚未读取游戏窗口";
            while (DateTime.UtcNow < deadline)
            {
                bool fullscreen;
                if (TryGetRunningGamePresentation(out fullscreen, out last) && fullscreen)
                {
                    message = last;
                    return true;
                }
                Thread.Sleep(180);
            }
            message = last;
            return false;
        }

        internal static bool TryGetRunningGamePresentation(out bool fullscreen, out string message)
        {
            fullscreen = false;
            IntPtr window;
            if (!TryGetRunningGameWindow(out window, out message)) return false;

            RECT windowRect;
            RECT clientRect;
            if (!GetWindowRect(window, out windowRect) || !GetClientRect(window, out clientRect))
            {
                message = "无法读取游戏窗口尺寸。";
                return false;
            }

            IntPtr monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
            MONITORINFO monitorInfo = new MONITORINFO();
            monitorInfo.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref monitorInfo))
            {
                message = "无法读取游戏所在显示器。";
                return false;
            }

            int windowWidth = windowRect.Right - windowRect.Left;
            int windowHeight = windowRect.Bottom - windowRect.Top;
            int clientWidth = clientRect.Right - clientRect.Left;
            int clientHeight = clientRect.Bottom - clientRect.Top;
            int monitorWidth = monitorInfo.rcMonitor.Right - monitorInfo.rcMonitor.Left;
            int monitorHeight = monitorInfo.rcMonitor.Bottom - monitorInfo.rcMonitor.Top;
            long style = GetWindowLongPtr(window, GWL_STYLE).ToInt64();
            bool hasWindowFrame = (style & (WS_CAPTION | WS_THICKFRAME)) != 0;
            bool coversMonitor = Math.Abs(windowRect.Left - monitorInfo.rcMonitor.Left) <= 2 &&
                                 Math.Abs(windowRect.Top - monitorInfo.rcMonitor.Top) <= 2 &&
                                 Math.Abs(windowWidth - monitorWidth) <= 3 &&
                                 Math.Abs(windowHeight - monitorHeight) <= 3;
            bool clientCoversMonitor = clientWidth >= monitorWidth - 3 && clientHeight >= monitorHeight - 3;
            // Exclusive-fullscreen windows can retain style bits internally on
            // some Unreal/Windows builds. The decisive check is that both the
            // outer window and its drawable client cover the entire monitor.
            fullscreen = coversMonitor && clientCoversMonitor;
            message = "窗口 " + windowWidth + "×" + windowHeight +
                      "，客户区 " + clientWidth + "×" + clientHeight +
                      "，显示器 " + monitorWidth + "×" + monitorHeight +
                      (hasWindowFrame ? "，仍带窗口边框" : "，无窗口边框") + "。";
            return true;
        }

        internal static bool TryFitRunningGameWindowToCurrentMonitor(out string message)
        {
            IntPtr window;
            if (!TryGetRunningGameWindow(out window, out message)) return false;

            IntPtr monitor = MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST);
            MONITORINFO monitorInfo = new MONITORINFO();
            monitorInfo.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref monitorInfo))
            {
                message = "无法读取游戏所在显示器，不能校正无边框窗口。";
                return false;
            }

            int width = monitorInfo.rcMonitor.Right - monitorInfo.rcMonitor.Left;
            int height = monitorInfo.rcMonitor.Bottom - monitorInfo.rcMonitor.Top;
            bool moved = SetWindowPos(
                window,
                IntPtr.Zero,
                monitorInfo.rcMonitor.Left,
                monitorInfo.rcMonitor.Top,
                width,
                height,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
            if (!moved)
            {
                message = "Windows 拒绝把游戏无边框窗口调整到 " + width + "×" + height +
                          "（错误 " + Marshal.GetLastWin32Error() + "）。";
                return false;
            }

            Thread.Sleep(320);
            bool coversMonitor;
            string presentationMessage;
            if (!TryGetRunningGamePresentation(out coversMonitor, out presentationMessage))
            {
                message = presentationMessage;
                return false;
            }
            message = presentationMessage;
            return coversMonitor;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr SetActiveWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        private const int GWL_STYLE = -16;
        private const long WS_CAPTION = 0x00C00000L;
        private const long WS_THICKFRAME = 0x00040000L;
        private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
        private const byte VK_ESCAPE = 0x1B;
        private const byte VK_HOME = 0x24;
        private const byte VK_DOWN = 0x28;
        private const byte VK_RETURN = 0x0D;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }
    }
}
