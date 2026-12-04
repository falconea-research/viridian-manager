// Copyright (c) 2026 falconea
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace Falconea.ViridianManager
{
    public sealed class VmInfo
    {
        public Guid Id;
        public string WmiName;   // Msvm_ComputerSystem.Name, the VM GUID as Hyper-V formats it
        public string Name;      // display name
        public ushort State;
        public ushort EnhancedModeState;   // Msvm_ComputerSystem.EnhancedSessionModeState; 0 when the host doesn't say

        /// <summary>
        /// Hyper-V offers an enhanced session now: the host's policy allows it and the guest is ready for it.
        /// A host that doesn't report it is taken at its word that it might.
        /// </summary>
        public bool EnhancedAvailable
        {
            get { return EnhancedModeState == 0 || EnhancedModeState == HyperV.EnhancedModeAvailable; }
        }

        /// <summary>The host's policy forbids enhanced sessions, so asking for one can never work.</summary>
        public bool EnhancedForbidden
        {
            get { return EnhancedModeState == HyperV.EnhancedModeNotAllowed; }
        }

        /// <summary>Has a console to connect to: running, paused, or on its way up or down.</summary>
        public bool IsLive
        {
            get { return IsRunning || IsPaused || State == HyperV.StateStarting || State == HyperV.StateShuttingDown; }
        }

        public bool IsRunning { get { return State == HyperV.StateRunning; } }
        public bool IsPaused { get { return State == HyperV.StatePaused || State == HyperV.StatePausedV1; } }
        public bool IsSaved { get { return State == HyperV.StateSaved || State == HyperV.StateSavedV1; } }
        public bool IsOff { get { return State == HyperV.StateOff; } }

        /// <summary>Off or saved: the state a VM is started from.</summary>
        public bool IsStopped { get { return IsOff || IsSaved; } }

        /// <summary>
        /// The VM list draws its rows itself, but the list box still keeps this text for each one:
        /// typing a name's first letters jumps to it, and screen readers read it.
        /// </summary>
        public override string ToString()
        {
            return (Name ?? "") + ", " + StateText;
        }

        public string StateText
        {
            get
            {
                if (IsRunning) return "Running";
                if (IsPaused) return "Paused";
                if (IsSaved) return "Saved";
                if (IsOff) return "Off";
                switch (State)
                {
                    case HyperV.StateShuttingDown: return "Shutting down";
                    case HyperV.StateStarting: return "Starting";
                    case 32770: return "Starting";
                    case 32771: return "Taking checkpoint";
                    case 32772: return "Migrating";
                    case 32773: return "Saving";
                    case 32774: return "Stopping";
                    case 32776: return "Pausing";
                    case 32777: return "Resuming";
                    default: return "State " + State;
                }
            }
        }
    }

    /// <summary>One checkpoint of a VM, placed in its tree.</summary>
    public sealed class CheckpointInfo
    {
        public string Name;
        public DateTime Created;
        public string Path;        // WMI path of its Msvm_VirtualSystemSettingData, what the methods take
        public string InstanceId;
        public string ParentId;    // InstanceId of the checkpoint it was taken from, or null
        public int Depth;          // 0 for a root of the tree
        public int Indent;         // for display: a straight chain stays level, only a branch steps in
        public bool IsCurrent;     // the checkpoint the VM is running from now
        public bool HasChildren;
        public bool StartsBranch;  // its parent has other children too
        public string ParentName;
    }

    public static class HyperV
    {
        // Msvm_ComputerSystem.EnabledState. The v2 namespace reports a paused VM as 9 and a saved one
        // as 6 (measured on Server 2025); the documentation's 32768 and 32769 are taken as well.
        public const ushort StateRunning = 2;
        public const ushort StateOff = 3;
        public const ushort StateShuttingDown = 4;
        public const ushort StateSaved = 6;
        public const ushort StatePaused = 9;
        public const ushort StateStarting = 10;
        public const ushort StatePausedV1 = 32768;
        public const ushort StateSavedV1 = 32769;

        // Msvm_ComputerSystem.EnhancedSessionModeState.
        public const ushort EnhancedModeAvailable = 2;      // allowed and available
        public const ushort EnhancedModeNotAllowed = 3;     // the host's Enhanced Session Mode Policy is off
        public const ushort EnhancedModeNotAvailable = 6;   // allowed, but the guest doesn't offer it now

        // RequestStateChange's RequestedState.
        private const ushort RequestStart = 2;     // also resumes a paused VM and restores a saved one
        private const ushort RequestTurnOff = 3;   // also discards a saved state
        private const ushort RequestSave = 6;
        private const ushort RequestPause = 9;
        private const ushort RequestReset = 11;

        private const uint JobStarted = 4096;
        private static readonly TimeSpan JobTimeout = TimeSpan.FromMinutes(30);

        private static ManagementScope Connect(string host)
        {
            // Packet privacy encrypts the WMI traffic to a remote host: Type clipboard sends the
            // clipboard text (often a password) as keystrokes through it.
            var options = new ConnectionOptions
            {
                Authentication = AuthenticationLevel.PacketPrivacy,
                Impersonation = ImpersonationLevel.Impersonate,
            };
            var scope = new ManagementScope(@"\\" + host + @"\root\virtualization\v2", options);
            scope.Connect();
            return scope;
        }

        /// <summary>A value as a WQL string literal, with backslashes and quotes escaped.</summary>
        private static string Wql(string value)
        {
            return "'" + value.Replace("\\", "\\\\").Replace("'", "\\'") + "'";
        }

        /// <summary>Returns every VM on the host with its state, sorted by name.</summary>
        public static List<VmInfo> GetVms(string host)
        {
            var list = new List<VmInfo>();
            var scope = Connect(host);
            // SELECT * rather than naming EnhancedSessionModeState: a host without it would refuse the query.
            var query = new ObjectQuery("SELECT * FROM Msvm_ComputerSystem");
            using (var searcher = new ManagementObjectSearcher(scope, query))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        // The host itself is also an Msvm_ComputerSystem; only VMs have a GUID name.
                        string name = (string)mo["Name"];
                        Guid id;
                        if (!Guid.TryParse(name, out id)) continue;

                        ushort state = Convert.ToUInt16(mo["EnabledState"]);
                        list.Add(new VmInfo
                        {
                            Id = id,
                            WmiName = name,
                            Name = (string)mo["ElementName"],
                            State = state,
                            EnhancedModeState = EnhancedModeOf(mo),
                        });
                    }
                }
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        private static ushort EnhancedModeOf(ManagementBaseObject vm)
        {
            try
            {
                object value = vm["EnhancedSessionModeState"];
                return value == null ? (ushort)0 : Convert.ToUInt16(value);
            }
            catch (ManagementException)
            {
                return 0;   // not a property on this host
            }
        }

        // ---------------- power ----------------

        // Each takes an optional progress: the percentage Hyper-V reports for the operation's job.
        public static void Start(string host, string vmWmiName, IProgress<int> progress = null) { RequestState(host, vmWmiName, RequestStart, progress); }
        public static void TurnOff(string host, string vmWmiName, IProgress<int> progress = null) { RequestState(host, vmWmiName, RequestTurnOff, progress); }
        public static void Save(string host, string vmWmiName, IProgress<int> progress = null) { RequestState(host, vmWmiName, RequestSave, progress); }
        public static void Pause(string host, string vmWmiName, IProgress<int> progress = null) { RequestState(host, vmWmiName, RequestPause, progress); }
        public static void Resume(string host, string vmWmiName, IProgress<int> progress = null) { RequestState(host, vmWmiName, RequestStart, progress); }
        public static void Reset(string host, string vmWmiName, IProgress<int> progress = null) { RequestState(host, vmWmiName, RequestReset, progress); }

        /// <summary>
        /// Asks the guest to shut down (or restart) through its shutdown integration service. Returns once
        /// the guest has the request; the VM gets there in its own time. Force: open programs cannot stop it.
        /// </summary>
        public static void ShutDown(string host, string vmWmiName, bool restart)
        {
            var scope = Connect(host);
            using (ManagementObject component = First(scope, "SELECT * FROM Msvm_ShutdownComponent WHERE SystemName = " + Wql(vmWmiName)))
            {
                if (component == null)
                    throw new InvalidOperationException("The VM has no shutdown integration service. Use Turn off instead.");
                var status = component["OperationalStatus"] as ushort[];
                if (status == null || status.Length == 0 || status[0] != 2)
                    throw new InvalidOperationException("The guest's shutdown service isn't answering (the OS may still be starting, or has no integration services). Use Turn off instead.");

                string method = restart ? "InitiateReboot" : "InitiateShutdown";
                ManagementBaseObject args = component.GetMethodParameters(method);
                args["Force"] = true;
                args["Reason"] = "Requested from " + Brand.ProductName;
                Run(scope, component, method, args);
            }
        }

        private static void RequestState(string host, string vmWmiName, ushort state, IProgress<int> progress = null)
        {
            var scope = Connect(host);
            using (ManagementObject vm = GetVm(scope, vmWmiName))
            {
                ManagementBaseObject args = vm.GetMethodParameters("RequestStateChange");
                args["RequestedState"] = state;
                Run(scope, vm, "RequestStateChange", args, progress);
            }
        }

        private static ushort GetState(ManagementScope scope, string vmWmiName)
        {
            using (ManagementObject vm = GetVm(scope, vmWmiName))
                return Convert.ToUInt16(vm["EnabledState"]);
        }

        // ---------------- checkpoints ----------------

        /// <summary>The VM's checkpoints in tree order (each after its parent, siblings oldest first).</summary>
        public static List<CheckpointInfo> GetCheckpoints(string host, string vmWmiName)
        {
            var scope = Connect(host);
            var all = new List<CheckpointInfo>();
            string query = "SELECT * FROM Msvm_VirtualSystemSettingData WHERE VirtualSystemIdentifier = " + Wql(vmWmiName) +
                           " AND VirtualSystemType = 'Microsoft:Hyper-V:Snapshot:Realized'";
            using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query)))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    using (mo)
                    {
                        all.Add(new CheckpointInfo
                        {
                            Name = (string)mo["ElementName"],
                            Created = ParseCimDate(mo["CreationTime"] as string),
                            Path = mo.Path.Path,
                            InstanceId = (string)mo["InstanceID"],
                            ParentId = InstanceIdOf(mo["Parent"] as string),
                        });
                    }
                }
            }

            // The VM's own settings name the checkpoint it runs from as their parent.
            string current = CurrentCheckpointId(scope, vmWmiName);

            var byId = new Dictionary<string, CheckpointInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (CheckpointInfo c in all) byId[c.InstanceId] = c;
            var children = new Dictionary<string, List<CheckpointInfo>>(StringComparer.OrdinalIgnoreCase);
            var roots = new List<CheckpointInfo>();
            foreach (CheckpointInfo c in all)
            {
                c.IsCurrent = string.Equals(c.InstanceId, current, StringComparison.OrdinalIgnoreCase);
                if (c.ParentId != null && byId.ContainsKey(c.ParentId))
                {
                    List<CheckpointInfo> list;
                    if (!children.TryGetValue(c.ParentId, out list)) children[c.ParentId] = list = new List<CheckpointInfo>();
                    list.Add(c);
                    byId[c.ParentId].HasChildren = true;
                }
                else roots.Add(c);
            }

            var ordered = new List<CheckpointInfo>();
            // A VM built in steps can have a long straight chain of checkpoints: indenting every step
            // would push the last ones off the menu, so only where the tree branches does it step in.
            Action<List<CheckpointInfo>, int, int> walk = null;
            walk = (level, depth, indent) =>
            {
                level.Sort((a, b) => a.Created.CompareTo(b.Created));
                foreach (CheckpointInfo c in level)
                {
                    c.Depth = depth;
                    c.Indent = indent;
                    c.StartsBranch = level.Count > 1;
                    CheckpointInfo parent;
                    if (c.ParentId != null && byId.TryGetValue(c.ParentId, out parent)) c.ParentName = parent.Name;
                    ordered.Add(c);
                    List<CheckpointInfo> kids;
                    if (children.TryGetValue(c.InstanceId, out kids)) walk(kids, depth + 1, kids.Count > 1 ? indent + 1 : indent);
                }
            };
            walk(roots, 0, roots.Count > 1 ? 1 : 0);
            return ordered;
        }

        /// <summary>Takes a checkpoint of the VM (of the type its settings say) and names it.</summary>
        public static void CreateCheckpoint(string host, string vmWmiName, string name, IProgress<int> progress = null)
        {
            var scope = Connect(host);
            using (ManagementObject service = Service(scope, "Msvm_VirtualSystemSnapshotService"))
            using (ManagementObject vm = GetVm(scope, vmWmiName))
            {
                ManagementBaseObject args = service.GetMethodParameters("CreateSnapshot");
                args["AffectedSystem"] = vm.Path.Path;
                args["SnapshotSettings"] = "";
                args["SnapshotType"] = (ushort)2;   // a full checkpoint
                Run(scope, service, "CreateSnapshot", args, progress);
            }

            if (string.IsNullOrWhiteSpace(name)) return;
            // CreateSnapshot leaves ResultingSnapshot empty when it runs as a job, so the new checkpoint
            // is found as the one the VM now runs from.
            string id = CurrentCheckpointId(scope, vmWmiName);
            if (id == null) throw new InvalidOperationException("The checkpoint was taken, but could not be found to name it.");
            RenameCheckpoint(scope, CheckpointPath(scope, id), name);
        }

        public static void RenameCheckpoint(string host, string checkpointPath, string name)
        {
            RenameCheckpoint(Connect(host), checkpointPath, name);
        }

        private static void RenameCheckpoint(ManagementScope scope, string checkpointPath, string name)
        {
            using (var checkpoint = new ManagementObject(scope, new ManagementPath(checkpointPath), null))
            using (ManagementObject service = Service(scope, "Msvm_VirtualSystemManagementService"))
            {
                checkpoint.Get();
                checkpoint["ElementName"] = name;
                ManagementBaseObject args = service.GetMethodParameters("ModifySystemSettings");
                args["SystemSettings"] = checkpoint.GetText(TextFormat.CimDtd20);
                Run(scope, service, "ModifySystemSettings", args);
            }
        }

        /// <summary>
        /// Applies a checkpoint. Hyper-V refuses that on a running or paused VM, so such a VM is turned off
        /// first. With <paramref name="startAfter"/> the VM is started afterwards: a checkpoint taken while
        /// running resumes where it was taken, one taken while off boots.
        /// </summary>
        public static void ApplyCheckpoint(string host, string vmWmiName, string checkpointPath, bool startAfter, IProgress<int> progress = null)
        {
            var scope = Connect(host);
            var before = new VmInfo { State = GetState(scope, vmWmiName) };
            if (before.IsLive) RequestState(host, vmWmiName, RequestTurnOff);

            using (ManagementObject service = Service(scope, "Msvm_VirtualSystemSnapshotService"))
            {
                ManagementBaseObject args = service.GetMethodParameters("ApplySnapshot");
                args["Snapshot"] = checkpointPath;
                Run(scope, service, "ApplySnapshot", args, progress);
            }

            if (startAfter) RequestState(host, vmWmiName, RequestStart);
        }

        /// <summary>Deletes a checkpoint (or it and every checkpoint taken from it). Hyper-V merges its disks in the background.</summary>
        public static void DeleteCheckpoint(string host, string checkpointPath, bool withSubtree, IProgress<int> progress = null)
        {
            var scope = Connect(host);
            using (ManagementObject service = Service(scope, "Msvm_VirtualSystemSnapshotService"))
            {
                string method = withSubtree ? "DestroySnapshotTree" : "DestroySnapshot";
                ManagementBaseObject args = service.GetMethodParameters(method);
                args[withSubtree ? "SnapshotSettingData" : "AffectedSnapshot"] = checkpointPath;
                Run(scope, service, method, args, progress);
            }
        }

        private static string CurrentCheckpointId(ManagementScope scope, string vmWmiName)
        {
            string query = "SELECT Parent FROM Msvm_VirtualSystemSettingData WHERE VirtualSystemIdentifier = " + Wql(vmWmiName) +
                           " AND VirtualSystemType = 'Microsoft:Hyper-V:System:Realized'";
            using (ManagementObject settings = First(scope, query))
                return settings == null ? null : InstanceIdOf(settings["Parent"] as string);
        }

        private static string CheckpointPath(ManagementScope scope, string instanceId)
        {
            using (ManagementObject mo = First(scope, "SELECT * FROM Msvm_VirtualSystemSettingData WHERE InstanceID = " + Wql(instanceId)))
            {
                if (mo == null) throw new InvalidOperationException("Checkpoint " + instanceId + " not found.");
                return mo.Path.Path;
            }
        }

        /// <summary>The InstanceID out of a settings-data path such as ...Msvm_VirtualSystemSettingData.InstanceID="Microsoft:..."</summary>
        private static string InstanceIdOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            const string key = "InstanceID=\"";
            int i = path.IndexOf(key, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            i += key.Length;
            int j = path.IndexOf('"', i);
            return j < 0 ? null : path.Substring(i, j - i).Replace("\\\\", "\\");
        }

        private static DateTime ParseCimDate(string value)
        {
            if (string.IsNullOrEmpty(value)) return DateTime.MinValue;
            try { return ManagementDateTimeConverter.ToDateTime(value); }
            catch (Exception) { return DateTime.MinValue; }
        }

        // ---------------- WMI plumbing ----------------

        private static ManagementObject GetVm(ManagementScope scope, string vmWmiName)
        {
            ManagementObject vm = First(scope, "SELECT * FROM Msvm_ComputerSystem WHERE Name = " + Wql(vmWmiName));
            if (vm == null) throw new InvalidOperationException("The VM no longer exists.");
            return vm;
        }

        private static ManagementObject Service(ManagementScope scope, string className)
        {
            ManagementObject service = First(scope, "SELECT * FROM " + className);
            if (service == null) throw new InvalidOperationException(className + " is not available on this host.");
            return service;
        }

        private static ManagementObject First(ManagementScope scope, string query)
        {
            using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query)))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject mo in results) return mo;
            }
            return null;
        }

        /// <summary>
        /// Invokes a Hyper-V method and, when it answers with a job, waits for the job to finish,
        /// passing on the percentage the job reports as it changes.
        /// </summary>
        private static void Run(ManagementScope scope, ManagementObject target, string method, ManagementBaseObject args,
            IProgress<int> progress = null)
        {
            string jobPath;
            using (ManagementBaseObject result = target.InvokeMethod(method, args, null))
            {
                uint rc = Convert.ToUInt32(result["ReturnValue"]);
                if (rc == 0) return;
                if (rc != JobStarted) throw new InvalidOperationException(Describe(rc));
                jobPath = (string)result["Job"];
            }

            using (var job = new ManagementObject(scope, new ManagementPath(jobPath), null))
            {
                DateTime deadline = DateTime.UtcNow + JobTimeout;
                int reported = -1;
                while (true)
                {
                    job.Get();
                    ushort state = Convert.ToUInt16(job["JobState"]);
                    int percent = PercentOf(job);
                    if (progress != null && percent >= 0 && percent != reported)
                    {
                        reported = percent;
                        progress.Report(percent);
                    }
                    if (state == 7) return;                                   // Completed
                    if (state >= 8)                                           // Terminated, Killed, Exception, Service
                    {
                        string text = job["ErrorDescription"] as string;
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(text) ? "The operation failed (job state " + state + ")." : text.Trim());
                    }
                    if (DateTime.UtcNow > deadline) throw new TimeoutException("Hyper-V did not finish the operation within " + JobTimeout.TotalMinutes + " minutes.");
                    System.Threading.Thread.Sleep(300);
                }
            }
        }

        private static int PercentOf(ManagementObject job)
        {
            try
            {
                object value = job["PercentComplete"];
                return value == null ? -1 : Convert.ToInt32(value);
            }
            catch (ManagementException)
            {
                return -1;
            }
        }

        private static string Describe(uint rc)
        {
            switch (rc)
            {
                case 32768: return "Hyper-V reported a failure (32768).";
                case 32769: return "Access denied. Run as an administrator or a member of Hyper-V Administrators.";
                case 32770: return "Hyper-V does not support this operation for this VM.";
                case 32772: return "Hyper-V timed out.";
                case 32773: return "Hyper-V rejected a parameter (32773).";
                case 32774: return "The VM is busy with another operation. Try again in a moment.";
                case 32775: return "The VM is not in a state that allows this.";
                case 32777: return "The VM is not available.";
                case 32778: return "The host is out of memory.";
                default: return "Hyper-V returned code " + rc + ".";
            }
        }

        /// <summary>Sends Ctrl+Alt+Del through the VM's synthetic keyboard (basic session).</summary>
        public static void SendCtrlAltDel(string host, string vmWmiName)
        {
            using (ManagementObject keyboard = GetKeyboard(host, vmWmiName))
                Invoke(keyboard, "TypeCtrlAltDel", null);
        }

        /// <summary>
        /// Types text into the VM as keystrokes, like vmconnect's "Type clipboard text".
        /// Characters are translated to scancodes with the host keyboard layout, so the guest
        /// should use the same layout. Line breaks become Enter and tabs become Tab; characters
        /// the layout can't produce are skipped. Returns the number of skipped characters.
        /// Reports the share typed so far (0-100) and stops between batches when cancelled: a batch
        /// always ends after a whole character, so no Shift or AltGr is left held down.
        /// </summary>
        /// <remarks>
        /// Msvm_Keyboard.TypeText is not used: guests without Unicode keyboard support (e.g. Linux)
        /// receive its characters as raw scancodes.
        /// </remarks>
        public static int TypeText(string host, string vmWmiName, string text, IntPtr keyboardLayout,
            IProgress<int> progress, CancellationToken cancel)
        {
            const int FlushAt = 512;
            int skipped = 0;

            using (ManagementObject keyboard = GetKeyboard(host, vmWmiName))
            {
                var codes = new List<byte>();
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c == '\r' || c == '\n')
                    {
                        if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                        AddKey(codes, ScanEnter);
                    }
                    else if (c == '\t')
                    {
                        AddKey(codes, ScanTab);
                    }
                    else if (!AddChar(codes, c, keyboardLayout))
                    {
                        skipped++;
                    }

                    if (codes.Count >= FlushAt)
                    {
                        cancel.ThrowIfCancellationRequested();
                        Invoke(keyboard, "TypeScancodes", new object[] { codes.ToArray() });
                        codes.Clear();
                        if (progress != null) progress.Report((int)((i + 1) * 100L / text.Length));
                    }
                }
                cancel.ThrowIfCancellationRequested();
                if (codes.Count > 0) Invoke(keyboard, "TypeScancodes", new object[] { codes.ToArray() });
                if (progress != null) progress.Report(100);
            }
            return skipped;
        }

        // Scan code set 1; 0xE0xx marks an extended key.
        private const uint ScanEnter = 0x1C, ScanTab = 0x0F, ScanSpace = 0x39;
        private const uint ScanLShift = 0x2A, ScanLCtrl = 0x1D, ScanLAlt = 0x38, ScanAltGr = 0xE038;
        private const uint MAPVK_VK_TO_CHAR = 2, MAPVK_VK_TO_VSC_EX = 4;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern short VkKeyScanEx(char ch, IntPtr hkl);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr hkl);

        private static bool AddChar(List<byte> codes, char c, IntPtr hkl)
        {
            if (char.IsControl(c)) return false;
            short res = VkKeyScanEx(c, hkl);
            if (res == -1) return false;

            uint vk = (uint)(res & 0xFF);
            int mods = (res >> 8) & 0xFF;
            uint scan = MapVirtualKeyEx(vk, MAPVK_VK_TO_VSC_EX, hkl);
            if (scan == 0) return false;

            var held = new List<uint>();
            if ((mods & 1) != 0) held.Add(ScanLShift);
            if ((mods & 6) == 6) held.Add(ScanAltGr);
            else
            {
                if ((mods & 2) != 0) held.Add(ScanLCtrl);
                if ((mods & 4) != 0) held.Add(ScanLAlt);
            }

            foreach (uint m in held) AddPress(codes, m, true);
            AddKey(codes, scan);
            for (int i = held.Count - 1; i >= 0; i--) AddPress(codes, held[i], false);

            // A dead key only produces its own character when followed by a space.
            if ((MapVirtualKeyEx(vk, MAPVK_VK_TO_CHAR, hkl) & 0x80000000) != 0) AddKey(codes, ScanSpace);
            return true;
        }

        private static void AddKey(List<byte> codes, uint scan)
        {
            AddPress(codes, scan, true);
            AddPress(codes, scan, false);
        }

        private static void AddPress(List<byte> codes, uint scan, bool down)
        {
            if ((scan & 0xFF00) == 0xE000) codes.Add(0xE0);
            codes.Add((byte)((scan & 0x7Fu) | (down ? 0x00u : 0x80u)));
        }

        private static ManagementObject GetKeyboard(string host, string vmWmiName)
        {
            var scope = Connect(host);
            var query = new ObjectQuery("SELECT * FROM Msvm_Keyboard WHERE SystemName = " + Wql(vmWmiName));
            using (var searcher = new ManagementObjectSearcher(scope, query))
            using (var results = searcher.Get())
            {
                foreach (ManagementObject keyboard in results)
                    return keyboard;
            }
            throw new InvalidOperationException("No keyboard device found for this VM.");
        }

        private static void Invoke(ManagementObject keyboard, string method, object[] args)
        {
            object rc = keyboard.InvokeMethod(method, args);
            if (rc != null && Convert.ToUInt32(rc) != 0)
                throw new InvalidOperationException(method + " failed with code " + rc + ".");
        }
    }
}
