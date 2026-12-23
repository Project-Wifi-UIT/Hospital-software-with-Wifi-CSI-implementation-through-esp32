using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Csi.Research;

[SupportedOSPlatform("windows")]
internal static class PreviewPipe
{
    // Mirror the control pipe's protected DACL, first-instance and remote rejection flags.
    internal static NamedPipeServerStream CreateServer(string name)
    {
        using var user = WindowsIdentity.GetCurrent();
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(user.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        var descriptor = GCHandle.Alloc(acl.GetSecurityDescriptorBinaryForm(), GCHandleType.Pinned);
        try
        {
            var sa = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor.AddrOfPinnedObject() };
            // Inbound, first instance, overlapped, byte mode, PIPE_REJECT_REMOTE_CLIENTS.
            var handle = CreateNamedPipeW(@"\\.\pipe\" + name, 0x40080001, 8, 1, 4096, 4096, 0, ref sa);
            try
            {
                Check(!handle.IsInvalid);
                return new NamedPipeServerStream(PipeDirection.In, true, false, handle);
            }
            catch { handle.Dispose(); throw; }
        }
        finally { descriptor.Free(); }
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new IOException();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes { public int Length; public nint Descriptor; public int Inherit; }
    private const string Kernel = "kernel32.dll";
    [DllImport(Kernel, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafePipeHandle CreateNamedPipeW(string name, uint open, uint mode, int instances,
        int output, int input, int timeout, ref SecurityAttributes attributes);

    [DllImport(Kernel)] private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);

    internal static void Verify(SafePipeHandle control, NamedPipeServerStream preview)
    {
        // The control connection already passed the job and venv redirector checks.
        Check(GetNamedPipeClientProcessId(control, out int expected));
        Check(GetNamedPipeClientProcessId(preview.SafePipeHandle, out int actual) && actual == expected);
    }

    // CPV1 (40 bytes, little endian), then exactly 640 x 360 packed RGB24.
    // Sequence counts captured frames starting at 1. Dropped counts overwritten
    // frames between capture and IPC. Time is relative to the bridge session.
    internal static PreviewStatus Parse(ReadOnlySpan<byte> bytes, PreviewStatus previous)
    {
        Wire.Require(bytes[..4].SequenceEqual("CPV1"u8));
        long sequence = BinaryPrimitives.ReadInt64LittleEndian(bytes[4..]);
        long us = BinaryPrimitives.ReadInt64LittleEndian(bytes[12..]);
        long dropped = BinaryPrimitives.ReadInt64LittleEndian(bytes[20..]);
        int backend = BinaryPrimitives.ReadInt32LittleEndian(bytes[28..]);
        double hz = BinaryPrimitives.ReadDoubleLittleEndian(bytes[32..]);
        Wire.Require(sequence > previous.Sequence && us > previous.ElapsedUs &&
            dropped >= previous.Dropped && dropped - previous.Dropped == sequence - previous.Sequence - 1 &&
            backend is 0 or 1 && hz is >= 0 and <= 12);
        string device = backend == 1 ? "cuda" : "cpu";
        Wire.Require(previous.Sequence == 0 || previous.Backend == device);
        return new("running", device, sequence, us, dropped, hz, 0);
    }
}
