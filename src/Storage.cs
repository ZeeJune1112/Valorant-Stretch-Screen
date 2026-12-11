using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ValorantStretch
{
    internal static class AppPaths
    {
        internal static readonly string DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ValorantStretch");

        internal static readonly string BackupFile = Path.Combine(DataDirectory, "display-backup.ini");
        internal static readonly string SettingsFile = Path.Combine(DataDirectory, "settings.ini");
        internal static readonly string LogFile = Path.Combine(DataDirectory, "operations.log");
    }

    internal sealed class BackupRecord
    {
        internal string DeviceName;
        internal int Width;
        internal int Height;
        internal int BitsPerPixel;
        internal int Frequency;
        internal int Scaling;
        internal DateTime CreatedAt;

        internal DisplayMode ToMode()
        {
            DisplayMode mode = new DisplayMode();
            mode.Width = Width;
            mode.Height = Height;
            mode.BitsPerPixel = BitsPerPixel;
            mode.Frequency = Frequency;
            return mode;
        }
    }

    internal static class BackupStore
    {
        internal static void Save(BackupRecord record)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            values["DeviceName"] = record.DeviceName ?? string.Empty;
            values["Width"] = record.Width.ToString(CultureInfo.InvariantCulture);
            values["Height"] = record.Height.ToString(CultureInfo.InvariantCulture);
            values["BitsPerPixel"] = record.BitsPerPixel.ToString(CultureInfo.InvariantCulture);
            values["Frequency"] = record.Frequency.ToString(CultureInfo.InvariantCulture);
            values["Scaling"] = record.Scaling.ToString(CultureInfo.InvariantCulture);
            values["CreatedAt"] = record.CreatedAt.ToString("o", CultureInfo.InvariantCulture);
            KeyValueStore.Write(AppPaths.BackupFile, values);
        }

        internal static BackupRecord Load()
        {
            if (!File.Exists(AppPaths.BackupFile)) return null;
            Dictionary<string, string> values = KeyValueStore.Read(AppPaths.BackupFile);
            BackupRecord record = new BackupRecord();
            record.DeviceName = Get(values, "DeviceName", string.Empty);
            record.Width = GetInt(values, "Width", 0);
            record.Height = GetInt(values, "Height", 0);
            record.BitsPerPixel = GetInt(values, "BitsPerPixel", 32);
            record.Frequency = GetInt(values, "Frequency", 60);
            record.Scaling = GetInt(values, "Scaling", 128);
            DateTime parsed;
            if (!DateTime.TryParse(Get(values, "CreatedAt", string.Empty), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed))
                parsed = DateTime.MinValue;
            record.CreatedAt = parsed;
            if (record.Width <= 0 || record.Height <= 0) return null;
            return record;
        }

        internal static bool Exists()
        {
            return File.Exists(AppPaths.BackupFile);
        }

        private static string Get(Dictionary<string, string> values, string key, string fallback)
        {
            string value;
            return values.TryGetValue(key, out value) ? value : fallback;
        }

        private static int GetInt(Dictionary<string, string> values, string key, int fallback)
        {
            int value;
            return int.TryParse(Get(values, key, string.Empty), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }
    }

    internal static class UserSettings
    {
        internal static bool ScalingPrepared
        {
            get { return string.Equals(Get("ScalingPrepared", "false"), "true", StringComparison.OrdinalIgnoreCase); }
            set { Set("ScalingPrepared", value ? "true" : "false"); }
        }

        internal static string ConfirmedSignature
        {
            get { return Get("ConfirmedSignature", string.Empty); }
            set { Set("ConfirmedSignature", value ?? string.Empty); }
        }

        internal static string CustomGameRoot
        {
            get { return Get("CustomGameRoot", string.Empty); }
            set { Set("CustomGameRoot", value ?? string.Empty); }
        }

        internal static string ManagedMonitorInstanceId
        {
            get { return Get("ManagedMonitorInstanceId", string.Empty); }
            set { Set("ManagedMonitorInstanceId", value ?? string.Empty); }
        }

        internal static string ManagedMonitorName
        {
            get { return Get("ManagedMonitorName", string.Empty); }
            set { Set("ManagedMonitorName", value ?? string.Empty); }
        }

        internal static bool ManagedMonitorDisabledByTool
        {
            get { return string.Equals(Get("ManagedMonitorDisabledByTool", "false"), "true", StringComparison.OrdinalIgnoreCase); }
            set { Set("ManagedMonitorDisabledByTool", value ? "true" : "false"); }
        }

        internal static int TargetWidth
        {
            get { return GetIntSetting("TargetWidth", 1440); }
            set { Set("TargetWidth", Math.Max(640, value).ToString(CultureInfo.InvariantCulture)); }
        }

        internal static int TargetHeight
        {
            get { return GetIntSetting("TargetHeight", 1080); }
            set { Set("TargetHeight", Math.Max(480, value).ToString(CultureInfo.InvariantCulture)); }
        }

        internal static int GameLaunchDelaySeconds
        {
            get { return Math.Max(3, Math.Min(30, GetIntSetting("GameLaunchDelaySeconds", 9))); }
            set { Set("GameLaunchDelaySeconds", Math.Max(3, Math.Min(30, value)).ToString(CultureInfo.InvariantCulture)); }
        }

        internal static bool AutomationEnabled
        {
            get { return string.Equals(Get("AutomationEnabled", "false"), "true", StringComparison.OrdinalIgnoreCase); }
            set { Set("AutomationEnabled", value ? "true" : "false"); }
        }

        private static int GetIntSetting(string key, int fallback)
        {
            int value;
            return int.TryParse(Get(key, string.Empty), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : fallback;
        }

        private static string Get(string key, string fallback)
        {
            Dictionary<string, string> values = KeyValueStore.Read(AppPaths.SettingsFile);
            string value;
            return values.TryGetValue(key, out value) ? value : fallback;
        }

        private static void Set(string key, string value)
        {
            Dictionary<string, string> values = KeyValueStore.Read(AppPaths.SettingsFile);
            values[key] = value;
            KeyValueStore.Write(AppPaths.SettingsFile, values);
        }
    }

    internal static class KeyValueStore
    {
        internal static Dictionary<string, string> Read(string path)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return values;
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                int separator = line.IndexOf('=');
                if (separator <= 0) continue;
                values[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim();
            }
            return values;
        }

        internal static void Write(string path, Dictionary<string, string> values)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            List<string> lines = new List<string>();
            foreach (KeyValuePair<string, string> pair in values)
                lines.Add(pair.Key + "=" + pair.Value);
            lines.Sort(StringComparer.OrdinalIgnoreCase);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temp, lines.ToArray(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                File.Delete(temp);
            }
        }
    }

    internal static class OperationLog
    {
        internal static void Append(string message)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                File.AppendAllText(
                    AppPaths.LogFile,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch
            {
            }
        }
    }
}
