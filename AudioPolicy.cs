using System.Runtime.InteropServices;

namespace AudioRouter;

/// <summary>
/// Per-app output routing through the undocumented Windows.Media.Internal.AudioPolicyConfig
/// factory (the same one the Windows Settings volume mixer uses). There is no public API for
/// this, so the interface is called directly through its vtable.
/// </summary>
internal static unsafe class AudioPolicy
{
    private const string ClassId = "Windows.Media.Internal.AudioPolicyConfig";
    private static readonly Guid IidWin11 = new("ab3d4648-e242-459f-b02f-541c70306324"); // 21H2 and later
    private static readonly Guid IidWin10 = new("2a59116d-6c4f-45e0-a74f-707e3fef9258"); // before 21H2

    private const string DevicePrefix = @"\\?\SWD#MMDEVAPI#";
    private const string RenderSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    // IUnknown (3) + IInspectable (3) + 19 unrelated methods come first.
    private const int SlotSetPersisted = 25;
    private const int SlotGetPersisted = 26;
    private const int SlotClearAll = 27;

    private const int FlowRender = 0;
    private const int RoleConsole = 0;
    private const int RoleMultimedia = 1;

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr classId, in Guid iid, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern char* WindowsGetStringRawBuffer(IntPtr hstring, uint* length);

    private static IntPtr _factory;

    private static IntPtr Factory
    {
        get
        {
            if (_factory != IntPtr.Zero) return _factory;

            Marshal.ThrowExceptionForHR(WindowsCreateString(ClassId, ClassId.Length, out var cls));
            try
            {
                int hr = RoGetActivationFactory(cls, IidWin11, out _factory);
                if (hr < 0) hr = RoGetActivationFactory(cls, IidWin10, out _factory);
                if (hr < 0)
                    throw new NotSupportedException(
                        $"This Windows build does not expose the per-app audio routing interface (0x{hr:X8}).");
            }
            finally
            {
                WindowsDeleteString(cls);
            }
            return _factory;
        }
    }

    /// <summary>Returns the device id the process is routed to, or "" for the system default.</summary>
    public static string GetDevice(int pid)
    {
        var f = Factory;
        var get = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr*, int>)(*(void***)f)[SlotGetPersisted];
        IntPtr h = IntPtr.Zero;
        int hr = get(f, (uint)pid, FlowRender, RoleMultimedia, &h);
        if (hr < 0 || h == IntPtr.Zero) return "";
        try
        {
            uint len;
            char* buf = WindowsGetStringRawBuffer(h, &len);
            return Unpack(new string(buf, 0, (int)len));
        }
        finally
        {
            WindowsDeleteString(h);
        }
    }

    /// <summary>Routes a process to a device. Null or "" sends it back to the system default.</summary>
    public static bool SetDevice(int pid, string? deviceId)
    {
        var f = Factory;
        var set = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr, int>)(*(void***)f)[SlotSetPersisted];
        IntPtr h = IntPtr.Zero;
        if (!string.IsNullOrEmpty(deviceId))
        {
            string full = DevicePrefix + deviceId + RenderSuffix;
            Marshal.ThrowExceptionForHR(WindowsCreateString(full, full.Length, out h));
        }
        try
        {
            int hr1 = set(f, (uint)pid, FlowRender, RoleConsole, h);
            int hr2 = set(f, (uint)pid, FlowRender, RoleMultimedia, h);
            return hr1 >= 0 && hr2 >= 0;
        }
        finally
        {
            if (h != IntPtr.Zero) WindowsDeleteString(h);
        }
    }

    /// <summary>Removes every per-app device assignment on the system.</summary>
    public static bool ClearAll()
    {
        var f = Factory;
        var clear = (delegate* unmanaged[Stdcall]<IntPtr, int>)(*(void***)f)[SlotClearAll];
        return clear(f) >= 0;
    }

    private static string Unpack(string id)
    {
        if (id.StartsWith(DevicePrefix, StringComparison.OrdinalIgnoreCase))
            id = id[DevicePrefix.Length..];
        if (id.EndsWith(RenderSuffix, StringComparison.OrdinalIgnoreCase))
            id = id[..^RenderSuffix.Length];
        return id;
    }
}
