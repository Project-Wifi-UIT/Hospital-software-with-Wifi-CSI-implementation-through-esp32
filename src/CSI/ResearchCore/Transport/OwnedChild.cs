using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Csi.Research;

[SupportedOSPlatform("windows")]
internal sealed class OwnedChild : IDisposable
{
    private readonly SafeFileHandle job;
    private readonly Process process;
    internal NamedPipeServerStream Pipe { get; }

    internal OwnedChild(BridgeOptions options)
    {
        var exe = LocalPath(options.PythonExe);
        var script = LocalPath(options.Script);
        var root = LocalPath(options.ResearchRoot);
        if (!File.Exists(exe) || !File.Exists(script) || !Directory.Exists(root))
            throw new IOException();

        var name = $"csi-{Guid.NewGuid():N}";
        job = CreateJobObjectW(0, null);
        try
        {
            var limits = new ExtendedLimits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            Check(!job.IsInvalid && SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<ExtendedLimits>()));
            Pipe = CreateServer(name);
            process = Launch(exe, script, name, root, options.WarmCamera);
        }
        catch
        {
            Pipe?.Dispose();
            job.Dispose();
            throw;
        }
    }

    private static string LocalPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path[1] != ':' || path.Contains('"'))
            throw new IOException();
        return Path.GetFullPath(path);
    }

    private static NamedPipeServerStream CreateServer(string name)
    {
        using var user = WindowsIdentity.GetCurrent();
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(user.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        var descriptor = GCHandle.Alloc(acl.GetSecurityDescriptorBinaryForm(), GCHandleType.Pinned);
        try
        {
            var sa = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor.AddrOfPinnedObject() };
            // Duplex, first instance, overlapped, byte mode, PIPE_REJECT_REMOTE_CLIENTS.
            var handle = CreateNamedPipeW(@"\\.\pipe\" + name, 0x40080003, 8, 1, 4096, 4096, 0, ref sa);
            try
            {
                Check(!handle.IsInvalid);
                return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle);
            }
            catch { handle.Dispose(); throw; }
        }
        finally { descriptor.Free(); }
    }

    // Atomic job assignment also covers loss of the host during process creation.
    private Process Launch(string exe, string script, string name, string root, bool warmCamera)
    {
        nuint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size);
        var list = Marshal.AllocHGlobal((nint)size);
        var value = Marshal.AllocHGlobal(IntPtr.Size);
        var initialized = false;
        try
        {
            initialized = InitializeProcThreadAttributeList(list, 1, 0, ref size);
            Check(initialized);
            Marshal.WriteIntPtr(value, job.DangerousGetHandle());
            Check(UpdateProcThreadAttribute(list, 0, 0x2000D, value, (nuint)IntPtr.Size, 0, 0)); // JOB_LIST
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Attributes = list };
            var args = $"\"{exe}\" -I -B \"{script}\" {name} \"{Path.TrimEndingDirectorySeparator(root).TrimEnd('\\')}\\.\"";
            // No inherited handles, environment secrets or shell expansion.
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var cache = warmCamera && Path.IsPathFullyQualified(local) && local[1] == ':'
                ? "CSI_CUDA_CACHE=" + Path.Combine(local, "Csi", "ResearchStudio", "PreviewCudaCache") + "\0" : "";
            var env = cache + $"SystemRoot={Environment.GetFolderPath(Environment.SpecialFolder.Windows)}\0\0";
            Check(CreateProcessW(exe, new System.Text.StringBuilder(args), 0, 0, false,
                0x08080400, env, Path.GetDirectoryName(script)!, ref startup, out var info));
            using var thread = new SafeFileHandle(info.Thread, true);
            using var child = new SafeFileHandle(info.Process, true);
            return Process.GetProcessById(info.Id);
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(value);
            Marshal.FreeHGlobal(list);
            GC.KeepAlive(job);
        }
    }

    internal async Task ConnectAsync(CancellationToken token)
    {
        var connected = Pipe.WaitForConnectionAsync(token);
        var exited = process.WaitForExitAsync(token);
        if (await Task.WhenAny(connected, exited).ConfigureAwait(false) != connected)
            throw new IOException();
        await connected.ConfigureAwait(false);
        Check(GetNamedPipeClientProcessId(Pipe.SafePipeHandle, out var id));
        using var peer = Process.GetProcessById(id);
        Check(!process.HasExited && IsProcessInJob(peer.SafeHandle, job, out var owned) && owned);
        // A Windows venv redirector starts the real interpreter as its direct child.
        if (id != process.Id)
        {
            Check(NtQueryInformationProcess(peer.SafeHandle, 0, out var basic, Marshal.SizeOf<BasicInfo>(), 0) == 0
                && basic.Parent == process.Id);
        }
    }

    internal Task WaitAsync() => process.WaitForExitAsync();
    internal void Terminate() => job.Dispose();
    public void Dispose()
    {
        Terminate();
        Pipe.Dispose();
        process.Dispose();
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new IOException();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes { public int Length; public nint Descriptor; public int Inherit; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint Min, Max;
        public uint Count;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Read, Write, Other, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public nint ReservedData, Input, Output, Error, Attributes;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public nint Process, Thread; public int Id, ThreadId; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo { public nint Status, Peb, Affinity, Priority, Id, Parent; }

    private const string Kernel = "kernel32.dll";
    [DllImport(Kernel, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafePipeHandle CreateNamedPipeW(string name, uint open, uint mode, int instances,
        int output, int input, int timeout, ref SecurityAttributes attributes);
    [DllImport(Kernel, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport(Kernel)] private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref ExtendedLimits limits, int size);
    [DllImport(Kernel)] private static extern bool InitializeProcThreadAttributeList(nint list, int count, uint flags, ref nuint size);
    [DllImport(Kernel)] private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nuint key, nint value, nuint size, nint old, nint returned);
    [DllImport(Kernel)] private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport(Kernel, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateProcessW(string exe, System.Text.StringBuilder command, nint process, nint thread,
        bool inherit, uint flags, string environment, string cwd, ref StartupInfo startup, out ProcessInfo info);
    [DllImport(Kernel)] private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);
    [DllImport(Kernel)] private static extern bool IsProcessInJob(SafeProcessHandle process, SafeFileHandle job, out bool owned);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(SafeProcessHandle process, int type,
        out BasicInfo basic, int size, nint length);
}
