using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace KillSwitch
{
    /// <summary>
    /// A protected program. Targets are one of:
    ///   C:\dir\app.exe   exactly this file
    ///   C:\dir\*         every .exe below this folder (survives version folders)
    ///   pkg:FamilyName   every .exe of a Microsoft Store package, any version
    /// </summary>
    public sealed class AppRule
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Icon { get; set; }
        public List<string> Targets { get; set; }
        public int Files { get; set; }
    }

    public sealed class Config
    {
        public bool Enabled { get; set; }
        public string Owner { get; set; }
        public List<AppRule> Apps { get; set; }
        public Dictionary<string, bool> Trust { get; set; }
        /// <summary>Anthropic's addresses need the VPN in every program, browsers and extensions included.</summary>
        public bool Anthropic { get; set; }
        public Config() { Enabled = true; Anthropic = true; Apps = new List<AppRule>(); Trust = new Dictionary<string, bool>(); }
    }

    public sealed class Request
    {
        public string Cmd { get; set; }
        public bool On { get; set; }
        public string Key { get; set; }
        public AppRule App { get; set; }
    }

    public sealed class Status
    {
        public bool Enabled { get; set; }
        public bool VpnUp { get; set; }
        public bool Anthropic { get; set; }
        public List<AppRule> Apps { get; set; }
        public List<Tunnel> Tunnels { get; set; }
        public string Error { get; set; }
    }

    static class Json
    {
        static JavaScriptSerializer New() { return new JavaScriptSerializer { MaxJsonLength = 1 << 20 }; }
        public static string Write(object o) { return New().Serialize(o); }
        public static T Read<T>(string s) { return New().Deserialize<T>(s); }
    }

    sealed class Engine : IDisposable
    {
        public static readonly string DataDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KillSwitch");
        public static readonly string ConfigPath = Path.Combine(DataDir, "config.json");

        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Dictionary<string, byte[]> blocked = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly Wfp wfp = new Wfp();
        Config config;
        List<Tunnel> tunnels = new List<Tunnel>();
        string appliedTunnels, tunnelError, blockError;
        volatile bool rescan = true, stopping;
        Thread worker;

        public string Owner { get { return config.Owner; } }

        public void Start()
        {
            // A damaged config must not clear the filters, so let this throw: persistent blocks stay in place.
            config = Json.Read<Config>(File.ReadAllText(ConfigPath));
            if (config == null || config.Apps == null || config.Trust == null) throw new InvalidDataException("config.json");
            wfp.Initialize();
            lock (gate) { RefreshTunnels(); RefreshBlocks(); }
            Tunnels.OnChange(delegate { wake.Set(); });
            worker = new Thread(Loop) { IsBackground = true };
            worker.Start();
        }

        void Loop()
        {
            var lastScan = DateTime.UtcNow;
            while (!stopping)
            {
                wake.WaitOne(1000);
                if (stopping) return;
                lock (gate)
                {
                    RefreshTunnels();
                    if (rescan || blockError != null || (DateTime.UtcNow - lastScan).TotalSeconds > 60)
                    {
                        RefreshBlocks();
                        lastScan = DateTime.UtcNow;
                    }
                }
            }
        }

        void RefreshTunnels()
        {
            try
            {
                tunnels = Tunnels.Scan(config.Trust);
                var luids = tunnels.Where(t => t.Up && t.Trusted).Select(t => t.Luid).Distinct().OrderBy(x => x).ToList();
                string signature = string.Join(",", luids);
                if (signature != appliedTunnels) { wfp.SetTunnels(luids); appliedTunnels = signature; }
                tunnelError = null;
            }
            catch (Exception e)
            {
                tunnelError = e.Message;
                // Unknown state: close the exception rather than trust an old interface.
                try { wfp.SetTunnels(new ulong[0]); } catch { }
                appliedTunnels = null;
            }
        }

        void RefreshBlocks()
        {
            rescan = false;
            try
            {
                var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (config.Enabled)
                {
                    foreach (var app in config.Apps)
                    {
                        var files = app.Targets.SelectMany(Expand).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        app.Files = files.Count(File.Exists);
                        wanted.UnionWith(files);
                        // Keep files that vanished for a moment (an updater replacing them) blocked.
                        foreach (var old in blocked.Keys)
                            if (app.Targets.Any(t => Covers(t, old))) wanted.Add(old);
                    }
                }
                Watch();
                bool anthropic = config.Enabled && config.Anthropic;
                if (anthropic != appliedAnthropic || !wanted.SetEquals(blocked.Keys) || blockError != null || !config.Enabled || firstApply)
                {
                    var next = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                    foreach (var path in wanted)
                    {
                        byte[] id;
                        if (!blocked.TryGetValue(path, out id)) id = Wfp.AppId(path);
                        if (id == null) throw new IOException("Cannot identify " + path);
                        next[path] = id;
                    }
                    wfp.SetBlocked(next.Values.GroupBy(Convert.ToBase64String).Select(g => g.First()).ToList(), anthropic);
                    appliedAnthropic = anthropic;
                    blocked.Clear();
                    foreach (var p in next) blocked[p.Key] = p.Value;
                    firstApply = false;
                }
                blockError = null;
            }
            catch (Exception e) { blockError = e.Message; }
        }
        bool firstApply = true, appliedAnthropic;

        // ---- targets -------------------------------------------------------------------------

        static IEnumerable<string> StoreRoots()
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            foreach (var d in DriveInfo.GetDrives())
                if (d.DriveType == DriveType.Fixed) yield return Path.Combine(d.Name, "WindowsApps");
        }

        static bool IsPackageFolder(string folder, string family)
        {
            int cut = family.LastIndexOf('_');
            return folder.StartsWith(family.Substring(0, cut + 1), StringComparison.OrdinalIgnoreCase)
                && folder.EndsWith(family.Substring(cut), StringComparison.OrdinalIgnoreCase);
        }

        static IEnumerable<string> Expand(string target)
        {
            if (target.StartsWith("pkg:"))
            {
                string family = target.Substring(4);
                return StoreRoots().Where(Directory.Exists).SelectMany(Directory.GetDirectories)
                    .Where(d => IsPackageFolder(Path.GetFileName(d), family)).SelectMany(Executables);
            }
            if (target.EndsWith("\\*")) return Executables(target.Substring(0, target.Length - 2));
            return new[] { target };
        }

        static bool Covers(string target, string file)
        {
            if (target.StartsWith("pkg:"))
            {
                foreach (var root in StoreRoots())
                    if (file.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                        return IsPackageFolder(file.Substring(root.Length + 1).Split('\\')[0], target.Substring(4));
                return false;
            }
            if (target.EndsWith("\\*")) return file.StartsWith(target.Substring(0, target.Length - 1), StringComparison.OrdinalIgnoreCase);
            return string.Equals(target, file, StringComparison.OrdinalIgnoreCase);
        }

        static List<string> Executables(string root)
        {
            var found = new List<string>();
            var pending = new Stack<string>();
            if (Directory.Exists(root)) pending.Push(root);
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                try
                {
                    found.AddRange(Directory.GetFiles(dir, "*.exe").Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)));
                    foreach (var sub in new DirectoryInfo(dir).GetDirectories())
                        if ((sub.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(sub.FullName);
                }
                catch (IOException) { }                  // removed while scanning
                catch (UnauthorizedAccessException) { }
            }
            return found;
        }

        /// <summary>New executables (updates) must be blocked before they first run, so watch for them.</summary>
        void Watch()
        {
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (config.Enabled)
                foreach (var t in config.Apps.SelectMany(a => a.Targets))
                    if (t.StartsWith("pkg:")) roots.UnionWith(StoreRoots());
                    else if (t.EndsWith("\\*")) roots.Add(t.Substring(0, t.Length - 2));
            roots.RemoveWhere(r => !Directory.Exists(r));
            if (roots.SetEquals(watchers.Select(w => w.Path))) return;
            ClearWatchers();
            foreach (var root in roots)
            {
                try
                {
                    var w = new FileSystemWatcher(root)
                    {
                        IncludeSubdirectories = true, InternalBufferSize = 65536,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                    };
                    w.Created += (s, e) => Changed(e.FullPath);
                    w.Renamed += (s, e) => Changed(e.FullPath);
                    w.Error += (s, e) => { rescan = true; wake.Set(); };
                    w.EnableRaisingEvents = true;
                    watchers.Add(w);
                }
                catch (Exception e) { Log.Write("watch " + root + ": " + e.Message); }
            }
        }

        void Changed(string path)
        {
            if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Directory.Exists(path)) { rescan = true; wake.Set(); }
        }

        void ClearWatchers() { foreach (var w in watchers) w.Dispose(); watchers.Clear(); }

        // ---- commands ------------------------------------------------------------------------

        public Status Handle(Request r)
        {
            lock (gate)
            {
                switch (r.Cmd)
                {
                    case "status": break;
                    case "enable": config.Enabled = r.On; Commit(); break;
                    case "anthropic": config.Anthropic = r.On; Commit(); break;
                    case "trust":
                        if (tunnels.Any(t => t.Key == r.Key)) { config.Trust[r.Key] = r.On; Save(); RefreshTunnels(); }
                        break;
                    case "add":
                        Validate(r.App);
                        config.Apps.RemoveAll(a => a.Id == r.App.Id);
                        config.Apps.Add(r.App);
                        Commit();
                        break;
                    case "remove": config.Apps.RemoveAll(a => a.Id == r.Key); Commit(); break;
                    default: throw new ArgumentException("Unknown command.");
                }
                return new Status
                {
                    Enabled = config.Enabled, Anthropic = config.Anthropic, Apps = config.Apps, Tunnels = tunnels,
                    VpnUp = tunnels.Any(t => t.Up && t.Trusted), Error = blockError ?? tunnelError
                };
            }
        }

        void Commit() { Save(); RefreshBlocks(); }

        void Save()
        {
            string temp = ConfigPath + ".new";
            File.WriteAllText(temp, Json.Write(config));
            if (File.Exists(ConfigPath)) File.Replace(temp, ConfigPath, null); else File.Move(temp, ConfigPath);
        }

        static void Validate(AppRule a)
        {
            if (a == null || string.IsNullOrWhiteSpace(a.Id) || string.IsNullOrWhiteSpace(a.Name) || a.Targets == null
                || a.Targets.Count == 0 || a.Targets.Count > 20) throw new ArgumentException("Invalid program.");
            foreach (var t in a.Targets)
            {
                string reason = Targets.Refuse(t);
                if (reason != null) throw new ArgumentException(reason);
            }
        }

        public void Dispose()
        {
            stopping = true; wake.Set();
            if (worker != null) worker.Join(3000);
            lock (gate) { ClearWatchers(); wfp.Dispose(); }
        }
    }

    static class Targets
    {
        static string Dir(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }

        /// <summary>Reason a target cannot be protected, or null. Blocking these would break the VPN or Windows.</summary>
        public static string Refuse(string t)
        {
            if (t.StartsWith("pkg:"))
                return System.Text.RegularExpressions.Regex.IsMatch(t, @"^pkg:[A-Za-z0-9.\-]+_[a-z0-9]{13}$") ? null : "This app package is not valid.";
            bool folder = t.EndsWith("\\*");
            string path = folder ? t.Substring(0, t.Length - 2) : t;
            if (path.Length < 4 || path[1] != ':' || path[2] != '\\' || path.IndexOfAny(new[] { '*', '?', '/' }) >= 0 || path.Contains(".."))
                return "This app path is not valid.";
            if (!folder && !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "Only .exe files can be added.";
            string low = path.ToLowerInvariant(), name = Path.GetFileName(low);
            if (low.Contains("\\windscribe")) return "Windscribe itself can't be blocked, because it could no longer connect.";
            if (name == "svchost.exe" || name == "lsass.exe" || name == "services.exe") return "This file is part of Windows.";
            if (folder && IsShared(path)) return "This folder holds too many unrelated apps.";
            return null;
        }

        /// <summary>Folders holding unrelated programs, where only the single file should be covered.</summary>
        public static bool IsShared(string folder)
        {
            folder = folder.TrimEnd('\\').ToLowerInvariant();
            if (folder.Length <= 2) return true;
            string win = Dir(Environment.SpecialFolder.Windows).ToLowerInvariant();
            if (folder == win || folder.StartsWith(win + "\\")) return true;
            string[] parts = folder.Split('\\');
            if (parts.Length == 2) return parts[1] == "users" || parts[1].StartsWith("program") || parts[1] == "windowsapps";
            if (parts[1] == "users")
            {
                if (parts.Length == 3) return true;
                string rest = string.Join("\\", parts.Skip(3));
                return new[] { "desktop", "downloads", "documents", "appdata", "appdata\\local", "appdata\\roaming", "appdata\\local\\temp",
                    "appdata\\local\\programs", "appdata\\local\\packages", "appdata\\local\\microsoft", "appdata\\local\\microsoft\\windowsapps" }.Contains(rest);
            }
            return folder.EndsWith("\\windowsapps") || folder.EndsWith("\\common files");
        }

        /// <summary>Covers helper processes and later versions of a classic desktop program.</summary>
        public static string ForExecutable(string exe)
        {
            string dir = Path.GetDirectoryName(exe);
            if (IsShared(dir)) return exe;
            string parent = Path.GetDirectoryName(dir);
            if (parent != null && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(dir), @"^(app-)?\d+(\.\d+)+") && !IsShared(parent)) dir = parent;
            return dir + "\\*";
        }
    }
}
