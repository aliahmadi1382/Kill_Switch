using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace KillSwitch
{
    /// <summary>
    /// Windows Filtering Platform rules. Inside our own sublayer, highest weight first:
    ///   1. permit loopback                      (persistent)
    ///   2. permit anything on a trusted tunnel  (dynamic: disappears if the service dies)
    ///   3. block every protected executable     (persistent: survives crash and reboot)
    /// The permits are "soft", so Windows Firewall and the VPN's own firewall still apply.
    /// Nothing has to happen when a VPN drops: the only open path simply stops existing.
    /// </summary>
    sealed class Wfp : IDisposable
    {
        static readonly Guid ProviderKey = new Guid("7d0c1f0e-52b4-4c1e-9a53-3f6f2a8e1b01");
        static readonly Guid SublayerKey = new Guid("7d0c1f0e-52b4-4c1e-9a53-3f6f2a8e1b02");

        static readonly Guid[] Layers =
        {
            new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82"), // ALE_AUTH_CONNECT_V4
            new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4"), // ALE_AUTH_CONNECT_V6
            new Guid("e1cd9fe7-f4b5-4273-96c0-592e487b8650"), // ALE_AUTH_RECV_ACCEPT_V4
            new Guid("a3b42c97-9f04-4672-b87e-cee9c483257f")  // ALE_AUTH_RECV_ACCEPT_V6
        };
        static readonly Guid CondAppId = new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971");
        static readonly Guid CondInterface = new Guid("4cd62a49-59c3-4969-b7f3-bda5d32890a4");
        static readonly Guid CondFlags = new Guid("632ce23b-5167-435c-86d7-e903684aa80c");

        static readonly Guid CondRemote = new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");

        // Published by Anthropic: https://platform.claude.com/docs/en/api/ip-addresses (checked 2026-12-27).
        // claude.ai, the API, the Console and the browser extension all live here, and nobody else does.
        static readonly uint[][] AnthropicV4 =
        {
            new[] { 0xA04F6800u, 0xFFFFF800u }, // 160.79.104.0/21
            new[] { 0x993DE000u, 0xFFFFFC00u }  // 153.61.224.0/22
        };
        static readonly byte[] AnthropicV6 = { 0x26, 0x07, 0x6b, 0xc0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 48 }; // 2607:6bc0::/48

        const uint AlreadyExists = 0x80320009, FilterNotFound = 0x80320003,
                   SublayerNotFound = 0x80320007, ProviderNotFound = 0x80320005;
        const uint ActionBlock = 0x1001, ActionPermit = 0x1002;
        const uint FlagPersistent = 1, FlagClearActionRight = 8;
        const int TypeUInt8 = 1, TypeUInt32 = 3, TypeUInt64 = 4, TypeBlob = 12, TypeV4Mask = 0x100, TypeV6Mask = 0x101;
        const int MatchEqual = 0, MatchAllSet = 6;
        const int AppsPerFilter = 400, MaxBlockSlots = 64;

        IntPtr persistent, dynamic;

        public Wfp()
        {
            persistent = Open(false);
            dynamic = Open(true);
        }

        public void Initialize()
        {
            Transaction(persistent, delegate
            {
                using (var m = new Mem())
                {
                    var p = new Provider { key = ProviderKey, name = m.Str("KillSwitch"), flags = FlagPersistent };
                    Check(FwpmProviderAdd0(persistent, ref p, IntPtr.Zero), AlreadyExists);
                    var s = new Sublayer
                    {
                        key = SublayerKey, name = m.Str("KillSwitch"), flags = FlagPersistent,
                        providerKey = m.Struct(ProviderKey), weight = 0xFFFF
                    };
                    Check(FwpmSubLayerAdd0(persistent, ref s, IntPtr.Zero), AlreadyExists);
                }
            });
        }

        /// <summary>Atomically replaces what is blocked: these executables, and Anthropic's addresses for every program.</summary>
        public void SetBlocked(ICollection<byte[]> appIds, bool anthropic)
        {
            if (appIds.Count > AppsPerFilter * MaxBlockSlots)
                throw new InvalidOperationException("Too many executables selected.");
            Transaction(persistent, delegate
            {
                RemoveBlockFilters();
                if (appIds.Count == 0 && !anthropic) return;
                using (var m = new Mem())
                {
                    var loopback = new List<Condition> { new Condition
                        { field = CondFlags, match = MatchAllSet, type = TypeUInt32, value = (IntPtr)1 } };
                    for (int l = 0; l < 4; l++)
                        Add(persistent, m, Key(1, 0, l), l, loopback, ActionPermit, 15, FlagPersistent, "KillSwitch: loopback");

                    if (anthropic)
                    {
                        var v4 = new List<Condition>();
                        foreach (var range in AnthropicV4)
                            v4.Add(new Condition { field = CondRemote, match = MatchEqual, type = TypeV4Mask, value = m.Struct((ulong)range[1] << 32 | range[0]) });
                        var v6 = new List<Condition> { new Condition { field = CondRemote, match = MatchEqual, type = TypeV6Mask, value = m.Bytes(AnthropicV6) } };
                        for (int l = 0; l < 4; l++)
                            Add(persistent, m, Key(4, 0, l), l, l % 2 == 0 ? v4 : v6, ActionBlock, 1,
                                FlagPersistent | FlagClearActionRight, "KillSwitch: Anthropic only through VPN");
                    }

                    var all = new List<byte[]>(appIds);
                    for (int slot = 0; slot * AppsPerFilter < all.Count; slot++)
                    {
                        // Conditions on the same field are OR-ed by WFP.
                        var conds = new List<Condition>();
                        for (int i = slot * AppsPerFilter; i < Math.Min(all.Count, (slot + 1) * AppsPerFilter); i++)
                            conds.Add(new Condition { field = CondAppId, match = MatchEqual, type = TypeBlob, value = m.Blob(all[i]) });
                        for (int l = 0; l < 4; l++)
                            Add(persistent, m, Key(2, slot, l), l, conds, ActionBlock, 1,
                                FlagPersistent | FlagClearActionRight, "KillSwitch: block outside VPN");
                    }
                }
            });
        }

        /// <summary>Atomically replaces the set of interfaces protected programs may use.</summary>
        public void SetTunnels(ICollection<ulong> luids)
        {
            Transaction(dynamic, delegate
            {
                for (int l = 0; l < 4; l++) Delete(dynamic, Key(3, 0, l));
                if (luids.Count == 0) return;
                using (var m = new Mem())
                {
                    var conds = new List<Condition>();
                    foreach (ulong luid in luids)
                        conds.Add(new Condition { field = CondInterface, match = MatchEqual, type = TypeUInt64, value = m.Struct(luid) });
                    for (int l = 0; l < 4; l++)
                        Add(dynamic, m, Key(3, 0, l), l, conds, ActionPermit, 10, 0, "KillSwitch: allow VPN");
                }
            });
        }

        /// <summary>Removes every trace of the program from the filtering engine.</summary>
        public void RemoveEverything()
        {
            Transaction(persistent, delegate
            {
                RemoveBlockFilters();
                Guid s = SublayerKey, p = ProviderKey;
                Check(FwpmSubLayerDeleteByKey0(persistent, ref s), SublayerNotFound);
                Check(FwpmProviderDeleteByKey0(persistent, ref p), ProviderNotFound);
            });
        }

        void RemoveBlockFilters()
        {
            for (int l = 0; l < 4; l++)
            {
                Delete(persistent, Key(1, 0, l));
                Delete(persistent, Key(4, 0, l));
                for (int slot = 0; slot < MaxBlockSlots; slot++) Delete(persistent, Key(2, slot, l));
            }
        }

        // Fixed keys, so a restarted service or the uninstaller always finds the old filters.
        static Guid Key(int kind, int slot, int layer)
        {
            return new Guid(0x7d0c1f0e, 0x52b4, 0x4c1f, 0x9a, 0x53, 0, 0, 0, (byte)kind, (byte)slot, (byte)layer);
        }

        static void Add(IntPtr engine, Mem m, Guid key, int layer, List<Condition> conds, uint action, byte weight, uint flags, string name)
        {
            var f = new Filter
            {
                key = key, name = m.Str(name), flags = flags, layerKey = Layers[layer], sublayerKey = SublayerKey,
                weightType = TypeUInt8, weight = weight, conditionCount = (uint)conds.Count,
                conditions = m.Array(conds), action = action
            };
            if ((flags & FlagPersistent) != 0) f.providerKey = m.Struct(ProviderKey);
            ulong id;
            Check(FwpmFilterAdd0(engine, ref f, IntPtr.Zero, out id));
        }

        static void Delete(IntPtr engine, Guid key) { Check(FwpmFilterDeleteByKey0(engine, ref key), FilterNotFound); }

        static void Transaction(IntPtr engine, Action body)
        {
            Check(FwpmTransactionBegin0(engine, 0));
            try { body(); Check(FwpmTransactionCommit0(engine)); }
            catch { FwpmTransactionAbort0(engine); throw; }
        }

        static IntPtr Open(bool isDynamic)
        {
            using (var m = new Mem())
            {
                var s = new Session { name = m.Str("KillSwitch"), flags = isDynamic ? 1u : 0u, timeout = 10000 };
                IntPtr h;
                Check(FwpmEngineOpen0(null, 10, IntPtr.Zero, ref s, out h));
                return h;
            }
        }

        static void Check(uint code, uint ignored = 0)
        {
            if (code != 0 && code != ignored)
                throw new Win32Exception((int)code, "WFP error 0x" + code.ToString("X8"));
        }

        public void Dispose()
        {
            if (dynamic != IntPtr.Zero) FwpmEngineClose0(dynamic);
            if (persistent != IntPtr.Zero) FwpmEngineClose0(persistent);
            dynamic = persistent = IntPtr.Zero;
        }

        /// <summary>Kernel identity of an executable. Also works for files that do not exist right now.</summary>
        public static byte[] AppId(string path)
        {
            IntPtr blob;
            if (FwpmGetAppIdFromFileName0(path, out blob) == 0)
            {
                try
                {
                    var data = new byte[Marshal.ReadInt32(blob)];
                    Marshal.Copy(Marshal.ReadIntPtr(blob, 8), data, 0, data.Length);
                    return data;
                }
                finally { FwpmFreeMemory0(ref blob); }
            }
            var device = new StringBuilder(512);
            if (path.Length < 3 || path[1] != ':' || QueryDosDevice(path.Substring(0, 2), device, device.Capacity) == 0) return null;
            return Encoding.Unicode.GetBytes((device + path.Substring(2)).ToLowerInvariant() + "\0");
        }

        /// <summary>Unmanaged allocations that live as long as one WFP call sequence.</summary>
        sealed class Mem : IDisposable
        {
            readonly List<IntPtr> blocks = new List<IntPtr>();
            IntPtr Alloc(int size) { var p = Marshal.AllocHGlobal(Math.Max(size, 1)); blocks.Add(p); return p; }
            public IntPtr Str(string s) { var p = Marshal.StringToHGlobalUni(s); blocks.Add(p); return p; }
            public IntPtr Struct<T>(T v) where T : struct
            { var p = Alloc(Marshal.SizeOf(typeof(T))); Marshal.StructureToPtr(v, p, false); return p; }
            public IntPtr Bytes(byte[] data) { var p = Alloc(data.Length); Marshal.Copy(data, 0, p, data.Length); return p; }
            public IntPtr Blob(byte[] data)
            {
                var d = Alloc(data.Length); Marshal.Copy(data, 0, d, data.Length);
                var p = Alloc(16); Marshal.WriteInt64(p, 0); Marshal.WriteInt32(p, data.Length); Marshal.WriteIntPtr(p, 8, d);
                return p;
            }
            public IntPtr Array(List<Condition> items)
            {
                int size = Marshal.SizeOf(typeof(Condition));
                var p = Alloc(size * items.Count);
                for (int i = 0; i < items.Count; i++) Marshal.StructureToPtr(items[i], p + i * size, false);
                return p;
            }
            public void Dispose() { foreach (var p in blocks) Marshal.FreeHGlobal(p); }
        }

        // x64 layouts from fwpmtypes.h; the build targets x64 only.
        [StructLayout(LayoutKind.Explicit, Size = 200)]
        struct Filter
        {
            [FieldOffset(0)] public Guid key;
            [FieldOffset(16)] public IntPtr name;
            [FieldOffset(32)] public uint flags;
            [FieldOffset(40)] public IntPtr providerKey;
            [FieldOffset(64)] public Guid layerKey;
            [FieldOffset(80)] public Guid sublayerKey;
            [FieldOffset(96)] public int weightType;
            [FieldOffset(104)] public ulong weight;
            [FieldOffset(112)] public uint conditionCount;
            [FieldOffset(120)] public IntPtr conditions;
            [FieldOffset(128)] public uint action;
        }
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct Condition
        {
            [FieldOffset(0)] public Guid field;
            [FieldOffset(16)] public int match;
            [FieldOffset(24)] public int type;
            [FieldOffset(32)] public IntPtr value;
        }
        [StructLayout(LayoutKind.Explicit, Size = 72)]
        struct Sublayer
        {
            [FieldOffset(0)] public Guid key;
            [FieldOffset(16)] public IntPtr name;
            [FieldOffset(32)] public uint flags;
            [FieldOffset(40)] public IntPtr providerKey;
            [FieldOffset(64)] public ushort weight;
        }
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        struct Provider
        {
            [FieldOffset(0)] public Guid key;
            [FieldOffset(16)] public IntPtr name;
            [FieldOffset(32)] public uint flags;
        }
        [StructLayout(LayoutKind.Explicit, Size = 72)]
        struct Session
        {
            [FieldOffset(16)] public IntPtr name;
            [FieldOffset(32)] public uint flags;
            [FieldOffset(36)] public uint timeout;
        }

        const string Dll = "fwpuclnt.dll";
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern uint FwpmEngineOpen0(string server, uint auth, IntPtr identity, ref Session session, out IntPtr engine);
        [DllImport(Dll)] static extern uint FwpmEngineClose0(IntPtr engine);
        [DllImport(Dll)] static extern uint FwpmTransactionBegin0(IntPtr engine, uint flags);
        [DllImport(Dll)] static extern uint FwpmTransactionCommit0(IntPtr engine);
        [DllImport(Dll)] static extern uint FwpmTransactionAbort0(IntPtr engine);
        [DllImport(Dll)] static extern uint FwpmProviderAdd0(IntPtr engine, ref Provider p, IntPtr sd);
        [DllImport(Dll)] static extern uint FwpmProviderDeleteByKey0(IntPtr engine, ref Guid key);
        [DllImport(Dll)] static extern uint FwpmSubLayerAdd0(IntPtr engine, ref Sublayer s, IntPtr sd);
        [DllImport(Dll)] static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine, ref Guid key);
        [DllImport(Dll)] static extern uint FwpmFilterAdd0(IntPtr engine, ref Filter f, IntPtr sd, out ulong id);
        [DllImport(Dll)] static extern uint FwpmFilterDeleteByKey0(IntPtr engine, ref Guid key);
        [DllImport(Dll, CharSet = CharSet.Unicode)] static extern uint FwpmGetAppIdFromFileName0(string file, out IntPtr blob);
        [DllImport(Dll)] static extern void FwpmFreeMemory0(ref IntPtr p);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint QueryDosDevice(string name, StringBuilder target, int max);
    }
}
