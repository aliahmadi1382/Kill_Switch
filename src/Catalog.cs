using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KillSwitch
{
    /// <summary>Lists what the user can protect: Start menu programs plus whatever is running now.</summary>
    static class Catalog
    {
        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        /// <summary>Must run on an STA thread.</summary>
        public static List<AppRule> Load()
        {
            var found = new Dictionary<string, AppRule>(StringComparer.OrdinalIgnoreCase);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
            {
                try
                {
                    string name = item.Name, id = item.Path;
                    int bang = id.IndexOf('!');
                    AppRule rule;
                    if (bang > 0) rule = FromPackage(name, id.Substring(0, bang), "shell:AppsFolder\\" + id);
                    else
                    {
                        string target = item.ExtendedProperty("System.Link.TargetParsingPath") as string;
                        if (target == null || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target)) continue;
                        if (IsWindows(target) || Path.GetFileName(target).ToLowerInvariant().Contains("unins")) continue;
                        rule = FromExe(name, target);
                    }
                    Add(found, rule);
                }
                catch { } // one broken Start menu entry must not empty the list
            }
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string path = p.MainModule.FileName;
                    if (IsWindows(path) || path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var rule = FromExe(null, path);
                    if (!found.Values.Any(f => f.Targets.Any(t => t.EndsWith("\\*") && path.StartsWith(t.Substring(0, t.Length - 1), StringComparison.OrdinalIgnoreCase))))
                        Add(found, rule);
                }
                catch { } // elevated or already gone
            }
            return found.Values.OrderBy(Rank).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static int Rank(AppRule a)
        {
            string n = a.Name.ToLowerInvariant();
            return new[] { "chatgpt", "codex", "claude", "chrome", "edge", "firefox", "brave", "opera", "telegram", "discord" }.Any(n.Contains) ? 0 : 1;
        }

        static void Add(Dictionary<string, AppRule> found, AppRule rule)
        {
            if (!found.ContainsKey(rule.Id) && rule.Targets.All(t => Targets.Refuse(t) == null)) found[rule.Id] = rule;
        }

        static bool IsWindows(string path)
        {
            return path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static AppRule FromPackage(string name, string family, string icon)
        {
            var targets = new List<string> { "pkg:" + family, Path.Combine(Local, "Packages", family) + "\\*" };
            // These programs also run executables they download outside their package.
            if (family.StartsWith("OpenAI."))
            {
                targets.Add(Path.Combine(Local, "OpenAI") + "\\*");
                targets.Add(Path.Combine(Home, ".cache", "codex-runtimes") + "\\*");
            }
            if (family.StartsWith("Claude_"))
            {
                targets.Add(Path.Combine(Local, "Claude-Data") + "\\*");
                targets.Add(Path.Combine(Roaming, "Claude") + "\\*");
            }
            return new AppRule { Id = "pkg:" + family, Name = name, Icon = icon, Targets = targets };
        }

        public static AppRule FromExe(string name, string exe)
        {
            string target = Targets.ForExecutable(exe);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = FileVersionInfo.GetVersionInfo(exe).FileDescription;
                if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(exe);
            }
            return new AppRule { Id = target.ToLowerInvariant(), Name = name.Trim(), Icon = exe, Targets = new List<string> { target } };
        }

        // ---- icons ---------------------------------------------------------------------------

        static readonly Dictionary<string, ImageSource> icons = new Dictionary<string, ImageSource>();

        public static ImageSource Icon(string source)
        {
            ImageSource image;
            if (string.IsNullOrEmpty(source)) return null;
            lock (icons) if (icons.TryGetValue(source, out image)) return image;
            image = LoadIcon(source);
            lock (icons) icons[source] = image;
            return image;
        }

        /// <summary>The icon if it was loaded before, so redrawing a row does not flicker.</summary>
        public static ImageSource Cached(string source)
        {
            ImageSource image;
            lock (icons) return source != null && icons.TryGetValue(source, out image) ? image : null;
        }

        static ImageSource LoadIcon(string source)
        {
            IntPtr bitmap = IntPtr.Zero;
            try
            {
                var iid = typeof(IShellItemImageFactory).GUID;
                IShellItemImageFactory factory;
                SHCreateItemFromParsingName(source, IntPtr.Zero, ref iid, out factory);
                if (factory.GetImage(new Size32 { cx = 64, cy = 64 }, 4 /* icon only */, out bitmap) != 0) return null;
                var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            catch { return null; }
            finally { if (bitmap != IntPtr.Zero) DeleteObject(bitmap); }
        }

        [StructLayout(LayoutKind.Sequential)] struct Size32 { public int cx, cy; }
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(Size32 size, int flags, out IntPtr bitmap); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, out IShellItemImageFactory item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    }
}
