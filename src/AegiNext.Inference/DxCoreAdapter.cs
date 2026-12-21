namespace AegiNext.Inference;

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal sealed unsafe class DxCoreAdapter : SafeHandleZeroOrMinusOneIsInvalid
{
    private static readonly Guid graphics = new("0c9ece4d-2f6e-4f01-8c96-e89e331b47b1");
    private static readonly Guid npu = new("d46140c4-add7-451b-9e56-06fe8c3b58ed");
    private const uint HARDWARE_ID = 3;
    private const uint IS_HARDWARE = 11;
    private const uint ENGINE_COUNT = 16;
    private const uint ENGINE_RUNNING_TIME_BY_PROCESS = 5;

    private DxCoreAdapter(nint adapter) : base(true)
    {
        SetHandle(adapter);
    }

    internal static bool AnyGpu() => HasAdapter(graphics, null);
    internal static bool AnyNpu(uint vendor) => HasAdapter(npu, vendor);
    internal static List<DxCoreAdapter> OpenNpus() => Open(npu, null);

    private static bool HasAdapter(Guid attribute, uint? vendor)
    {
        var adapters = Open(attribute, vendor);
        foreach (var adapter in adapters)
        {
            adapter.Dispose();
        }
        return adapters.Count != 0;
    }

    private static List<DxCoreAdapter> Open(Guid attribute, uint? vendor)
    {
        List<DxCoreAdapter> result = [];
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return result;
        }

        var factoryId = new Guid("78ee5945-c36e-4b13-a669-005dd11c0f06");
        var listId = new Guid("526c7776-40e9-459b-b711-f32ad76dfc28");
        var adapterId = attribute == npu
            ? new Guid("a0783366-cfa3-43be-9d79-55b2da97c63c")
            : new Guid("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e");
        nint factory = 0;
        nint list = 0;
        try
        {
            if (DXCoreCreateAdapterFactory(&factoryId, &factory) < 0)
            {
                return result;
            }
            var createList = (delegate* unmanaged[Stdcall]<nint, uint, Guid*, Guid*, nint*, int>)Slot(factory, 3);
            if (createList(factory, 1, &attribute, &listId, &list) < 0)
            {
                return result;
            }
            var count = ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(list, 4))(list);
            var getAdapter = (delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)Slot(list, 3);
            for (uint index = 0; index < count; index++)
            {
                nint pointer = 0;
                if (getAdapter(list, index, &adapterId, &pointer) < 0)
                {
                    continue;
                }
                var adapter = new DxCoreAdapter(pointer);
                if (adapter.Matches(attribute, vendor))
                {
                    result.Add(adapter);
                }
                else
                {
                    adapter.Dispose();
                }
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return result;
        }
        finally
        {
            if (list != 0)
            {
                Marshal.Release(list);
            }
            if (factory != 0)
            {
                Marshal.Release(factory);
            }
        }
        return result;
    }

    private bool Matches(Guid attribute, uint? vendor)
    {
        byte hardware = 0;
        if (!GetProperty(IS_HARDWARE, sizeof(byte), &hardware) || hardware == 0)
        {
            return false;
        }
        if (attribute == graphics)
        {
            return true;
        }
        var id = stackalloc uint[4];
        if (!GetProperty(HARDWARE_ID, 4 * sizeof(uint), id))
        {
            return false;
        }
        if (id[0] == 0x1022)
        {
            id[0] = InferenceHardware.AMD;
        }
        if (id[0] is not (InferenceHardware.INTEL or InferenceHardware.AMD) || (vendor.HasValue && id[0] != vendor))
        {
            return false;
        }
        return ((delegate* unmanaged[Stdcall]<nint, uint, byte>)Slot(handle, 8))(handle, ENGINE_RUNNING_TIME_BY_PROCESS) != 0
            && HasProcessCounter();
    }

    private bool HasProcessCounter()
    {
        var count = EngineCount;
        for (uint engine = 0; engine < count; engine++)
        {
            if (ReadTime(engine).HasValue)
            {
                return true;
            }
        }
        return false;
    }

    internal uint EngineCount
    {
        get
        {
            uint count = 0;
            uint physicalAdapter = 0;
            var read = (delegate* unmanaged[Stdcall]<nint, uint, nuint, void*, nuint, void*, int>)Slot(handle, 13);
            return read(handle, ENGINE_COUNT, sizeof(uint), &physicalAdapter, sizeof(uint), &count) >= 0 ? count : 0;
        }
    }

    internal ulong? ReadTime(uint engine)
    {
        var query = (delegate* unmanaged[Stdcall]<nint, uint, nuint, void*, nuint, void*, int>)Slot(handle, 9);
        var input = stackalloc uint[3] { 0, engine, (uint)Environment.ProcessId };
        var output = stackalloc ulong[2] { 0, 0 };
        var status = query(handle, ENGINE_RUNNING_TIME_BY_PROCESS, 3 * sizeof(uint), input, 2 * sizeof(ulong), output);
        GC.KeepAlive(this);
        return status >= 0 && (byte)output[1] != 0 ? output[0] : null;
    }

    private bool GetProperty(uint property, nuint size, void* data)
    {
        var read = (delegate* unmanaged[Stdcall]<nint, uint, nuint, void*, int>)Slot(handle, 6);
        return read(handle, property, size, data) >= 0;
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    protected override bool ReleaseHandle()
    {
        Marshal.Release(handle);
        return true;
    }

    [DllImport("dxcore.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DXCoreCreateAdapterFactory(Guid* iid, nint* factory);
}
