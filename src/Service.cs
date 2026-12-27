using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace KillSwitch
{
    static class Log
    {
        static readonly object gate = new object();
        public static void Write(string text)
        {
            try
            {
                lock (gate)
                {
                    string path = Path.Combine(Engine.DataDir, "log.txt");
                    if (File.Exists(path) && new FileInfo(path).Length > 500000) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("s") + " " + text + Environment.NewLine);
                }
            }
            catch { }
        }
    }

    sealed class GuardService : ServiceBase
    {
        public const string Name = "KillSwitchGuard";
        Engine engine;
        PipeServer pipe;

        public GuardService() { ServiceName = Name; CanStop = true; CanShutdown = true; }

        protected override void OnStart(string[] args)
        {
            try
            {
                engine = new Engine();
                engine.Start();
                pipe = new PipeServer(engine);
                pipe.Start();
                Log.Write("started");
            }
            catch (Exception e) { Log.Write("start failed: " + e); throw; }
        }

        // Block filters are persistent on purpose: with the service stopped, protected programs stay offline.
        protected override void OnStop() { if (engine != null) engine.Dispose(); Log.Write("stopped"); }
        protected override void OnShutdown() { OnStop(); }
    }

    sealed class PipeServer
    {
        const int Instances = 4;
        readonly Engine engine;
        public PipeServer(Engine e) { engine = e; }

        public void Start()
        {
            for (int i = 0; i < Instances; i++) new Thread(Serve) { IsBackground = true }.Start();
        }

        void Serve()
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(engine.Owner), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            while (true)
            {
                try
                {
                    using (var pipe = new NamedPipeServerStream(Client.PipeName, PipeDirection.InOut, Instances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536, security))
                    {
                        pipe.WaitForConnection();
                        // Drops clients that connect and never finish, so they cannot hold an instance.
                        using (new Timer(delegate { try { pipe.Dispose(); } catch { } }, null, 15000, Timeout.Infinite))
                        {
                            string reply;
                            try { reply = Json.Write(engine.Handle(Json.Read<Request>(Client.ReadLine(pipe)))); }
                            catch (ArgumentException e) { reply = "!" + e.Message; }
                            catch (Exception e) { Log.Write("request: " + e); reply = "!" + e.Message; }
                            Client.WriteLine(pipe, reply);
                            pipe.WaitForPipeDrain();
                        }
                    }
                }
                catch (Exception e) { Log.Write("pipe: " + e.Message); Thread.Sleep(200); }
            }
        }
    }

    static class Client
    {
        public const string PipeName = "KillSwitchGuard";

        public static Status Send(Request r)
        {
            using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(1500);
                WriteLine(pipe, Json.Write(r));
                string reply = ReadLine(pipe);
                if (reply.StartsWith("!")) throw new InvalidOperationException(reply.Substring(1));
                return Json.Read<Status>(reply);
            }
        }

        public static void WriteLine(Stream s, string text)
        {
            var data = Encoding.UTF8.GetBytes(text + "\n");
            s.Write(data, 0, data.Length);
            s.Flush();
        }

        public static string ReadLine(Stream s)
        {
            var data = new MemoryStream();
            var chunk = new byte[4096];
            while (data.Length < 1 << 20)
            {
                int n = s.Read(chunk, 0, chunk.Length);
                if (n == 0) break;
                if (chunk[n - 1] == '\n') { data.Write(chunk, 0, n - 1); return Encoding.UTF8.GetString(data.ToArray()); }
                data.Write(chunk, 0, n);
            }
            throw new IOException("Connection to the service ended early.");
        }
    }

    static class Installer
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KillSwitch");
        public static readonly string Exe = Path.Combine(Dir, "KillSwitch.exe");
        const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\KillSwitch";
        const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        static string Shortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Kill Switch.lnk"); }
        }

        public static bool IsInstalled
        {
            get
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + GuardService.Name)) return k != null;
            }
        }

        public static void Install(string ownerSid)
        {
            var owner = new SecurityIdentifier(ownerSid); // throws when malformed
            bool upgrade = IsInstalled;
            if (upgrade) StopService();
            CloseWindows();

            // Any user may create folders in ProgramData; never adopt one we did not make.
            if (!upgrade && Directory.Exists(Engine.DataDir)) Directory.Delete(Engine.DataDir, true);
            Directory.CreateDirectory(Engine.DataDir);
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(Engine.DataDir, acl);

            var config = File.Exists(Engine.ConfigPath) ? Json.Read<Config>(File.ReadAllText(Engine.ConfigPath)) : new Config();
            config.Owner = owner.Value;
            File.WriteAllText(Engine.ConfigPath, Json.Write(config));

            Directory.CreateDirectory(Dir);
            string self = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(self, Exe, StringComparison.OrdinalIgnoreCase)) CopyWithRetry(self, Exe);

            if (!upgrade)
                Run("create " + GuardService.Name + " binPath= \"\\\"" + Exe + "\\\" --service\" start= auto depend= BFE DisplayName= \"Kill Switch Guard\"");
            Run("description " + GuardService.Name + " \"Keeps selected programs offline unless a trusted VPN is connected.\"");
            Run("failure " + GuardService.Name + " reset= 60 actions= restart/1000/restart/1000/restart/5000");

            using (var k = Registry.LocalMachine.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "Kill Switch");
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                k.SetValue("Publisher", "Kill Switch");
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            }
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic link = shell.CreateShortcut(Shortcut);
            link.TargetPath = Exe;
            link.Save();

            using (var s = new ServiceController(GuardService.Name))
            {
                s.Start();
                s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
            }
            RegisterLogonTask(owner.Value);
        }

        /// <summary>
        /// Opens the window at sign-in. Explorer delays and throttles its Run entries; a logon task is not delayed.
        /// Protection does not depend on this: the filters load with Windows, before anyone signs in.
        /// </summary>
        static void RegisterLogonTask(string sid)
        {
            string file = Path.Combine(Engine.DataDir, "task.xml");
            File.WriteAllText(file, @"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + sid + @"</UserId></LogonTrigger></Triggers>
  <Principals><Principal id=""User""><UserId>" + sid + @"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""User""><Exec><Command>" + System.Security.SecurityElement.Escape(Exe) + @"</Command></Exec></Actions>
</Task>", Encoding.Unicode);
            Run("/create /tn KillSwitch /f /xml \"" + file + "\"", "schtasks.exe");
            File.Delete(file);
            using (var k = Registry.LocalMachine.CreateSubKey(RunKey)) k.DeleteValue("KillSwitch", false); // used by 1.0.0
        }

        public static void Uninstall()
        {
            CloseWindows();
            if (IsInstalled) { StopService(); Run("delete " + GuardService.Name); }
            using (var wfp = new Wfp()) wfp.RemoveEverything();
            using (var k = Registry.LocalMachine.CreateSubKey(RunKey)) k.DeleteValue("KillSwitch", false);
            try { Run("/delete /tn KillSwitch /f", "schtasks.exe"); } catch (InvalidOperationException) { } // already gone
            Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
            if (File.Exists(Shortcut)) File.Delete(Shortcut);
            if (Directory.Exists(Engine.DataDir)) Directory.Delete(Engine.DataDir, true);
            if (Directory.Exists(Dir)) // our own exe may still be running from here
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + Dir + "\"")
                { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
        }

        static void StopService()
        {
            using (var s = new ServiceController(GuardService.Name))
            {
                if (s.Status == ServiceControllerStatus.Stopped) return;
                s.Stop();
                s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
        }

        static void CloseWindows()
        {
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcessesByName("KillSwitch"))
            {
                try
                {
                    if (p.Id != me && p.SessionId != 0 && string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase))
                    { p.Kill(); p.WaitForExit(5000); }
                }
                catch { }
            }
        }

        static void CopyWithRetry(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Copy(from, to, true); return; }
                catch (IOException) { if (i == 20) throw; Thread.Sleep(250); }
            }
        }

        static void Run(string args, string tool = "sc.exe")
        {
            string exe = Path.Combine(Environment.SystemDirectory, tool);
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false }))
            {
                p.WaitForExit();
                if (p.ExitCode != 0) throw new InvalidOperationException(tool + " " + args.Split(' ')[0] + " failed: " + p.ExitCode);
            }
        }
    }
}
