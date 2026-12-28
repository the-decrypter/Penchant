using System;
using System.IO;
using System.Web.Script.Serialization;

namespace Penchant.Core
{
    /// <summary>Loads and saves settings.json. It lives outside the install folder, so updates and reinstalls never touch it.</summary>
    public class SettingsStore
    {
        readonly string folder;
        public SettingsStore(string folder) { this.folder = folder; }

        public string FilePath { get { return Path.Combine(folder, "settings.json"); } }
        string BackupPath { get { return Path.Combine(folder, "settings.backup.json"); } }

        /// <summary>True when Load found settings from an earlier install.</summary>
        public bool FoundExisting { get; private set; }

        public Settings Load()
        {
            foreach (string path in new[] { FilePath, BackupPath })
            {
                var s = TryRead(path);
                if (s != null) { FoundExisting = true; return s; }
            }
            return Settings.Default();
        }

        public static Settings TryRead(string path)
        {
            try
            {
                var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path));
                if (s == null || s.Profiles == null || s.Profiles.Count == 0) return null;
                s.Repair();
                return s;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }          // not JSON
            catch (InvalidOperationException) { return null; }  // JSON, but not ours
        }

        public void Save(Settings settings)
        {
            Directory.CreateDirectory(folder);
            string temp = FilePath + ".tmp";
            Write(settings, temp);
            // Swap in one step and keep the previous file, so a crash can't lose both.
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, BackupPath);
            else File.Move(temp, FilePath);
        }

        public static void Write(Settings settings, string path) { File.WriteAllText(path, new JavaScriptSerializer().Serialize(settings)); }
    }
}
