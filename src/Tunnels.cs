using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace KillSwitch
{
    public sealed class Tunnel
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public bool Up { get; set; }
        public bool Trusted { get; set; }
        internal ulong Luid;
    }

    /// <summary>Finds virtual interfaces that can be a VPN. Physical adapters are never offered.</summary>
    static class Tunnels
    {
        // Trusted without asking. Anything else is listed but stays untrusted until the user allows it.
        static readonly string[] Known =
        {
            "windscribe", "openvpn", "tap-windows", "wireguard", "wintun", "nordvpn", "nordlynx", "protonvpn",
            "mullvad", "expressvpn", "surfshark", "cloudflare warp", "cyberghost", "private internet access"
        };
        static readonly string[] Never =
        {
            "wan miniport", "teredo", "isatap", "6to4", "ip-https", "loopback", "hyper-v", "bluetooth", "wi-fi direct", "kernel debug"
        };

        public static List<Tunnel> Scan(IDictionary<string, bool> choices)
        {
            var result = new List<Tunnel>();
            IntPtr table;
            int error = GetIfTable2(out table);
            if (error != 0) throw new System.ComponentModel.Win32Exception(error);
            try
            {
                int count = Marshal.ReadInt32(table);
                for (int i = 0; i < count; i++)
                {
                    IntPtr row = table + 8 + i * 1352; // MIB_IF_ROW2, x64
                    string alias = Marshal.PtrToStringUni(row + 28), desc = Marshal.PtrToStringUni(row + 542);
                    int type = Marshal.ReadInt32(row, 1128);
                    byte flags = Marshal.ReadByte(row, 1152);
                    if ((flags & 3) != 0) continue; // hardware, or a filter driver stacked on another adapter
                    string text = (alias + " " + desc).ToLowerInvariant();
                    if (Never.Any(text.Contains)) continue;
                    bool known = Known.Any(text.Contains);
                    if (!known && type != 23 && type != 53 && type != 131) continue; // PPP, virtual, tunnel
                    string key = (alias + "|" + desc).ToLowerInvariant();
                    bool choice;
                    result.Add(new Tunnel
                    {
                        Key = key, Name = alias, Description = desc,
                        Luid = (ulong)Marshal.ReadInt64(row), Up = Marshal.ReadInt32(row, 1156) == 1,
                        Trusted = choices.TryGetValue(key, out choice) ? choice : known
                    });
                }
            }
            finally { FreeMibTable(table); }
            return result.OrderByDescending(t => t.Up).ThenBy(t => t.Name).ToList();
        }

        delegate void ChangeCallback(IntPtr context, IntPtr row, int type);
        static ChangeCallback keepAlive;

        public static void OnChange(Action action)
        {
            keepAlive = delegate { action(); };
            IntPtr handle;
            NotifyIpInterfaceChange(0, keepAlive, IntPtr.Zero, false, out handle);
        }

        [DllImport("iphlpapi.dll")] static extern int GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi.dll")] static extern void FreeMibTable(IntPtr table);
        [DllImport("iphlpapi.dll")]
        static extern int NotifyIpInterfaceChange(ushort family, ChangeCallback cb, IntPtr ctx,
            [MarshalAs(UnmanagedType.U1)] bool initial, out IntPtr handle);
    }
}
