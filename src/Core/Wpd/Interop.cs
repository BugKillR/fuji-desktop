using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace FujiDesktop.Wpd;

// Hand-written declarations for the parts of Windows Portable Devices this app uses.
// Method order is the COM vtable order and must not change. Slots the app never calls are
// placeholders. The interfaces for files stop before the methods that write to or delete from a
// device, so the app has no way to call them.

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PropertyKey(string formatId, uint propertyId)
{
    public Guid FormatId = new(formatId);
    public uint PropertyId = propertyId;
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public double Double;

    public const ushort VtDate = 7;

    [DllImport("ole32.dll")]
    public static extern int PropVariantClear(ref PropVariant value);
}

internal static class Keys
{
    private const string ObjectProperties = "EF6B490D-5CD8-437A-AFFC-DA8B60EE4A3C";
    private const string DeviceProperties = "26D4979A-E643-4626-9E2B-736DC0C92FDC";
    private const string ClientInfo = "204D9F0C-2292-4080-9F42-40664E70F859";

    public static PropertyKey ObjectName = new(ObjectProperties, 4);
    public static PropertyKey ObjectContentType = new(ObjectProperties, 7);
    public static PropertyKey ObjectSize = new(ObjectProperties, 11);
    public static PropertyKey ObjectFileName = new(ObjectProperties, 12);
    public static PropertyKey ObjectDateCreated = new(ObjectProperties, 18);
    public static PropertyKey ObjectDateModified = new(ObjectProperties, 19);
    public static PropertyKey ObjectDateAuthored = new(ObjectProperties, 20);

    public static PropertyKey DeviceFirmware = new(DeviceProperties, 3);
    public static PropertyKey DevicePowerLevel = new(DeviceProperties, 4);
    public static PropertyKey DeviceModel = new(DeviceProperties, 8);

    public static PropertyKey ClientName = new(ClientInfo, 2);
    public static PropertyKey ClientMajorVersion = new(ClientInfo, 3);
    public static PropertyKey ClientMinorVersion = new(ClientInfo, 4);
    public static PropertyKey ClientRevision = new(ClientInfo, 5);
    public static PropertyKey ClientDesiredAccess = new(ClientInfo, 9);

    public static PropertyKey ResourceDefault = new("E81E79BE-34F0-41BF-B53F-F1A06AE87842", 0);
    public static PropertyKey ResourceThumbnail = new("C7C407BA-98FA-46B5-9960-23FEC124CFDE", 0);

    public static readonly Guid ContentFolder = new("27E2E392-A111-48E0-AB0C-E17705A05F85");
    public static readonly Guid ContentFunctionalObject = new("99ED0160-17FF-4C44-9D98-1D7A6F941921");
}

internal static class Com
{
    public static readonly Guid PortableDeviceManager = new("0AF10CEC-2ECD-4B92-9581-34F6AE0637F3");
    public static readonly Guid PortableDevice = new("F7C0039A-4762-488A-B4B3-760EF9A1BA9B");
    public static readonly Guid PortableDeviceValues = new("0C15D503-D017-47CE-9016-7B3F978721CC");
    public static readonly Guid PortableDeviceKeyCollection = new("DE2D022D-2480-43BE-97F0-D1FA2CF98F4F");

    public static IPortableDevice Open(string deviceId, uint access)
    {
        var device = Create<IPortableDevice>(PortableDevice);
        var client = Create<IPortableDeviceValues>(PortableDeviceValues);
        try
        {
            client.SetStringValue(ref Keys.ClientName, "Fuji Desktop");
            client.SetUnsignedIntegerValue(ref Keys.ClientMajorVersion, 1);
            client.SetUnsignedIntegerValue(ref Keys.ClientMinorVersion, 0);
            client.SetUnsignedIntegerValue(ref Keys.ClientRevision, 0);
            client.SetUnsignedIntegerValue(ref Keys.ClientDesiredAccess, access);
            device.Open(deviceId, client);
            return device;
        }
        catch
        {
            Release(device);
            throw;
        }
        finally { Release(client); }
    }

    public static T Create<T>(Guid classId) where T : class =>
        (T)Activator.CreateInstance(Type.GetTypeFromCLSID(classId, throwOnError: true)!)!;

    public static void Release(object? instance)
    {
        if (instance is not null && Marshal.IsComObject(instance)) Marshal.FinalReleaseComObject(instance);
    }
}

[ComImport, Guid("A1567595-4C2F-4574-A6FA-ECEF917B9A40"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceManager
{
    void GetDevices([In, Out, MarshalAs(UnmanagedType.LPArray)] IntPtr[]? deviceIds, ref uint count);
    void RefreshDeviceList();
    [PreserveSig] int GetDeviceFriendlyName([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [In, Out, MarshalAs(UnmanagedType.LPArray)] char[]? name, ref uint length);
    [PreserveSig] int GetDeviceDescription([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [In, Out, MarshalAs(UnmanagedType.LPArray)] char[]? description, ref uint length);
}

[ComImport, Guid("625E2DF8-6392-4CF0-9AD1-3CFA5F17775C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDevice
{
    void Open([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IPortableDeviceValues clientInfo);
    void SlotSendCommand();
    void Content(out IPortableDeviceContent content);
    void SlotCapabilities();
    void Cancel();
    void Close();
}

[ComImport, Guid("6A96ED84-7C73-4480-9938-BF5AF477D426"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceContent
{
    void EnumObjects(uint flags, [MarshalAs(UnmanagedType.LPWStr)] string parentId, IPortableDeviceValues? filter, out IEnumPortableDeviceObjectIDs objects);
    void Properties(out IPortableDeviceProperties properties);
    void Transfer(out IPortableDeviceResources resources);
}

[ComImport, Guid("10ECE955-CF41-4728-BFA0-41EEDF1BBF19"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumPortableDeviceObjectIDs
{
    [PreserveSig] int Next(uint count, [In, Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] objectIds, ref uint fetched);
}

[ComImport, Guid("7F6D695C-03DF-4439-A809-59266BEEE3A6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceProperties
{
    void SlotGetSupportedProperties();
    void SlotGetPropertyAttributes();
    [PreserveSig] int GetValues([MarshalAs(UnmanagedType.LPWStr)] string objectId, IPortableDeviceKeyCollection? keys, out IPortableDeviceValues? values);
}

[ComImport, Guid("FD8878AC-D841-4D17-891C-E6829CDB6934"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceResources
{
    void SlotGetSupportedResources();
    void SlotGetResourceAttributes();
    [PreserveSig] int GetStream([MarshalAs(UnmanagedType.LPWStr)] string objectId, [In] ref PropertyKey resource, uint mode, ref uint optimalBufferSize, out IStream? stream);
}

[ComImport, Guid("DADA2357-E0AD-492E-98DB-DD61C53BA353"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceKeyCollection
{
    void GetCount(ref uint count);
    void GetAt(uint index, ref PropertyKey key);
    void Add([In] ref PropertyKey key);
}

[ComImport, Guid("6848F6F2-3155-4F86-B6F5-263EEEAB3143"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPortableDeviceValues
{
    void GetCount(ref uint count);
    void SlotGetAt();
    void SetValue([In] ref PropertyKey key, [In] ref PropVariant value);
    [PreserveSig] int GetValue([In] ref PropertyKey key, out PropVariant value);
    void SetStringValue([In] ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] string value);
    [PreserveSig] int GetStringValue([In] ref PropertyKey key, out IntPtr value);
    void SetUnsignedIntegerValue([In] ref PropertyKey key, uint value);
    [PreserveSig] int GetUnsignedIntegerValue([In] ref PropertyKey key, out uint value);
    void SlotSetSignedInteger();
    void SlotGetSignedInteger();
    void SetUnsignedLargeIntegerValue([In] ref PropertyKey key, ulong value);
    [PreserveSig] int GetUnsignedLargeIntegerValue([In] ref PropertyKey key, out ulong value);
    void SlotSetSignedLargeInteger();
    void SlotGetSignedLargeInteger();
    void SlotSetFloat();
    void SlotGetFloat();
    void SlotSetError();
    void SlotGetError();
    void SlotSetKey();
    void SlotGetKey();
    void SlotSetBool();
    void SlotGetBool();
    void SlotSetUnknown();
    void SlotGetUnknown();
    void SetGuidValue([In] ref PropertyKey key, [In] ref Guid value);
    [PreserveSig] int GetGuidValue([In] ref PropertyKey key, out Guid value);
}

internal static class ValueReader
{
    public static string? Text(this IPortableDeviceValues values, PropertyKey key)
    {
        if (values.GetStringValue(ref key, out var pointer) < 0 || pointer == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(pointer); }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    public static uint? Number(this IPortableDeviceValues values, PropertyKey key) =>
        values.GetUnsignedIntegerValue(ref key, out var value) >= 0 ? value : null;

    public static ulong? BigNumber(this IPortableDeviceValues values, PropertyKey key) =>
        values.GetUnsignedLargeIntegerValue(ref key, out var value) >= 0 ? value : null;

    public static Guid? Id(this IPortableDeviceValues values, PropertyKey key) =>
        values.GetGuidValue(ref key, out var value) >= 0 ? value : null;

    public static DateTime? Date(this IPortableDeviceValues values, PropertyKey key)
    {
        if (values.GetValue(ref key, out var value) < 0) return null;
        try
        {
            if (value.Type != PropVariant.VtDate || value.Double < 1) return null;
            return DateTime.FromOADate(value.Double);
        }
        catch (ArgumentException) { return null; }
        finally { PropVariant.PropVariantClear(ref value); }
    }
}
