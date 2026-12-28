using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

namespace Penchant.Update
{
    public class Release
    {
        public Version Version;
        public string Url, Sha256, Page;
    }

    /// <summary>
    /// Looks for a newer release on GitHub once a day. The only thing sent is the request itself.
    /// An installer is run only if it comes from this project's releases and matches the checksum GitHub publishes for it.
    /// </summary>
    public class Updater
    {
        public const string Repository = "the-decrypter/Penchant";
        const string Api = "https://api.github.com/repos/" + Repository + "/releases/latest";
        const string Downloads = "https://github.com/" + Repository + "/releases/download/";

        public static Version Current { get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); } }

        /// <summary>Downloaded, checked and ready to install.</summary>
        public Release Ready { get; private set; }
        public string Status { get; private set; }
        public event Action Changed;

        readonly string folder;
        string installer;
        int busy;

        public Updater(string folder) { this.folder = folder; Status = ""; }

        public void Check()
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Report("Checking..."); Run(); }
                catch (WebException ex)
                {
                    var response = ex.Response as HttpWebResponse;
                    Report(response != null && response.StatusCode == HttpStatusCode.NotFound ? "No releases yet." : "Couldn't reach GitHub. It will try again later.");
                }
                catch (IOException) { Report("Couldn't save the update. Your antivirus may have stopped it."); }
                catch (UnauthorizedAccessException) { Report("Couldn't save the update. Your antivirus may have stopped it."); }
                finally { busy = 0; }
            });
        }

        void Run()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Release latest;
            using (var web = Client()) latest = Parse(web.DownloadString(Api));
            if (latest == null || latest.Version <= Current) { Report("You have the latest version."); return; }

            Report("Downloading " + latest.Version + "...");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "Penchant-Setup-" + latest.Version + ".exe");
            if (!Matches(path, latest.Sha256))
            {
                using (var web = Client()) web.DownloadFile(latest.Url, path);
                if (!Matches(path, latest.Sha256)) { File.Delete(path); Report("The download didn't match its checksum, so it was deleted."); return; }
            }
            installer = path;
            Ready = latest;
            Report("Version " + latest.Version + " is ready to install.");
        }

        /// <summary>For tests.</summary>
        internal void PretendReady(string path) { installer = path; Ready = new Release { Version = new Version(9, 0, 0), Sha256 = new string('0', 64) }; }

        /// <summary>Runs the installer, which shows its progress and asks nothing. It closes the app, replaces it and starts it again.</summary>
        public void Install()
        {
            if (Ready == null) return;
            try
            {
                if (Matches(installer, Ready.Sha256))
                {
                    Process.Start(new ProcessStartInfo(installer, "/SILENT /SUPPRESSMSGBOXES /NORESTART /UPDATE=1") { UseShellExecute = true });
                    Ready = null;       // once is enough
                    return;
                }
            }
            catch (IOException) { }                             // an antivirus is holding or has removed the file
            catch (UnauthorizedAccessException) { }
            catch (System.ComponentModel.Win32Exception) { }    // or Windows wouldn't start it
            Ready = null;       // don't keep trying; tomorrow's check starts over
            Report("The update was blocked, so nothing was changed. Your antivirus may have stopped it.");
        }

        /// <summary>Reads GitHub's answer. Null means there is nothing we would trust.</summary>
        public static Release Parse(string json)
        {
            var data = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            Version version;
            if (data == null || !Version.TryParse((Get(data, "tag_name") ?? "").TrimStart('v'), out version) || version.Build < 0) return null;
            var assets = data.ContainsKey("assets") ? data["assets"] as object[] : null;
            foreach (Dictionary<string, object> asset in assets ?? new object[0])
            {
                string url = Get(asset, "browser_download_url") ?? "", digest = Get(asset, "digest") ?? "";
                if (url.StartsWith(Downloads, StringComparison.OrdinalIgnoreCase) && url.EndsWith("Setup.exe", StringComparison.OrdinalIgnoreCase) && digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71)
                    return new Release { Version = version, Url = url, Sha256 = digest.Substring(7), Page = Get(data, "html_url") };
            }
            return null;
        }

        static string Get(Dictionary<string, object> d, string key) { object v; return d.TryGetValue(key, out v) ? v as string : null; }

        public static bool Matches(string path, string sha256)
        {
            if (path == null || !File.Exists(path)) return false;
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").Equals(sha256, StringComparison.OrdinalIgnoreCase);
        }

        static WebClient Client()
        {
            var web = new WebClient();
            web.Headers[HttpRequestHeader.UserAgent] = "Penchant";
            return web;
        }

        void Report(string status) { Status = status; if (Changed != null) Changed(); }
    }
}
