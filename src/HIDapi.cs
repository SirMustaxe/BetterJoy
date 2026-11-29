using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace BetterJoyForCemu;

public static class HIDapi
{
    [StructLayout(LayoutKind.Sequential)]
    public struct hid_device_info
    {
        [MarshalAs(UnmanagedType.LPStr)]
        public string path;

        public ushort vendor_id;
        public ushort product_id;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string serial_number;

        public ushort release_number;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string manufacturer_string;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string product_string;

        public ushort usage_page;
        public ushort usage;
        public int interface_number;
        public IntPtr next;
    }

    private const string dll = "hidapi.dll";
    private static bool _resolverRegistered;

    public static void EnsureLoaded()
    {
        if (_resolverRegistered) return;
        _resolverRegistered = true;
        NativeLibrary.SetDllImportResolver(typeof(HIDapi).Assembly, ResolveNativeLibrary);
    }

    private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, dll, StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        string arch = Environment.Is64BitProcess ? "x64" : "x86";
        string candidate = Path.Combine(AppContext.BaseDirectory, arch, "hidapi.dll");
        if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out IntPtr handle))
        {
            return handle;
        }

        string localCandidate = Path.Combine(AppContext.BaseDirectory, "hidapi.dll");
        if (File.Exists(localCandidate) && NativeLibrary.TryLoad(localCandidate, out IntPtr localHandle))
        {
            return localHandle;
        }

        return IntPtr.Zero;
    }

    public static bool IsBluetoothPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        string lower = path.ToLowerInvariant();
        return lower.Contains("{00001124-0000-1000-8000-00805f9b34fb}")
            || lower.Contains("{00001812-0000-1000-8000-00805f9b34fb}")
            || lower.Contains("bthenum")
            || lower.Contains("bthle")
            || lower.Contains("hidbth");
    }

    public static string ExtractMacOrSerial(string serialNumber, string path)
    {
        if (!string.IsNullOrWhiteSpace(serialNumber))
        {
            string cleaned = Regex.Replace(serialNumber.Trim(), "[^0-9a-fA-F]", "");
            if (cleaned.Length == 12)
            {
                return cleaned.ToLowerInvariant();
            }
            return serialNumber.Trim();
        }

        if (!string.IsNullOrEmpty(path))
        {
            Match m = Regex.Match(path, @"(?:_|&)([0-9a-fA-F]{12})(?:_|#|$)");
            if (m.Success)
            {
                return m.Groups[1].Value.ToLowerInvariant();
            }
        }

        return string.Empty;
    }

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_init();

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_exit();

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr hid_enumerate(ushort vendor_id, ushort product_id);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void hid_free_enumeration(IntPtr phid_device_info);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr hid_open(ushort vendor_id, ushort product_id, [MarshalAs(UnmanagedType.LPWStr)] string serial_number);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr hid_open_path([MarshalAs(UnmanagedType.LPStr)] string path);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_write(IntPtr device, byte[] data, UIntPtr length);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_read_timeout(IntPtr dev, byte[] data, UIntPtr length, int milliseconds);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_read(IntPtr device, byte[] data, UIntPtr length);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_set_nonblocking(IntPtr device, int nonblock);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_send_feature_report(IntPtr device, byte[] data, UIntPtr length);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_get_feature_report(IntPtr device, byte[] data, UIntPtr length);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void hid_close(IntPtr device);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_get_manufacturer_string(IntPtr device, [MarshalAs(UnmanagedType.LPWStr)] string string_, UIntPtr maxlen);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_get_product_string(IntPtr device, [MarshalAs(UnmanagedType.LPWStr)] string string_, UIntPtr maxlen);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_get_serial_number_string(IntPtr device, [MarshalAs(UnmanagedType.LPWStr)] string string_, UIntPtr maxlen);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int hid_get_indexed_string(IntPtr device, int string_index, [MarshalAs(UnmanagedType.LPWStr)] string string_, UIntPtr maxlen);

    [DllImport(dll, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.LPWStr)]
    public static extern string hid_error(IntPtr device);
}
