using System.Runtime.InteropServices;
using Mirror8.Audio.Interop;
using Mirror8.Core.Models;

namespace Mirror8.Audio;

/// <summary>
/// Enumera endpoints de renderização ativos do Windows via IMMDeviceEnumerator.
/// </summary>
public static class DeviceCatalog
{
    public static IReadOnlyList<AudioDeviceInfo> GetActiveRenderDevices()
    {
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            return GetActiveRenderDevices(enumerator);
        }
        catch (COMException)
        {
            return [];
        }
        finally
        {
            ReleaseCom(enumerator);
        }
    }

    internal static IReadOnlyList<AudioDeviceInfo> GetActiveRenderDevices(IMMDeviceEnumerator enumerator)
    {
        string? defaultId = GetDefaultRenderDeviceId(enumerator);
        IMMDeviceCollection? collection = null;
        List<AudioDeviceInfo> result = [];

        try
        {
            int hr = enumerator.EnumAudioEndpoints(EDataFlow.Render, DeviceStateFlags.Active, out collection);
            if (hr < 0 || collection is null)
            {
                return result;
            }

            if (collection.GetCount(out uint count) < 0)
            {
                return result;
            }

            for (uint i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                try
                {
                    if (collection.Item(i, out device) < 0 || device is null)
                    {
                        continue;
                    }

                    string? id = ReadDeviceId(device);
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }

                    string friendlyName = ReadFriendlyName(device) ?? id;
                    bool isDefault = defaultId is not null &&
                                     string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase);

                    result.Add(new AudioDeviceInfo(id, friendlyName, isDefault, IsActive: true));
                }
                finally
                {
                    ReleaseCom(device);
                }
            }
        }
        catch (COMException)
        {
            return result;
        }
        finally
        {
            ReleaseCom(collection);
        }

        result.Sort(static (a, b) =>
        {
            int byDefault = b.IsDefault.CompareTo(a.IsDefault);
            return byDefault != 0
                ? byDefault
                : string.Compare(a.FriendlyName, b.FriendlyName, StringComparison.OrdinalIgnoreCase);
        });

        return result;
    }

    internal static string? GetDefaultRenderDeviceId(IMMDeviceEnumerator enumerator)
    {
        IMMDevice? device = null;
        try
        {
            int hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out device);
            if (hr < 0 || device is null)
            {
                return null;
            }

            return ReadDeviceId(device);
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            ReleaseCom(device);
        }
    }

    internal static IMMDevice? GetDeviceById(IMMDeviceEnumerator enumerator, string deviceId)
    {
        try
        {
            int hr = enumerator.GetDevice(deviceId, out IMMDevice? device);
            return hr >= 0 ? device : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    internal static string? ReadDeviceId(IMMDevice device)
    {
        nint idPtr = nint.Zero;
        try
        {
            int hr = device.GetId(out idPtr);
            if (hr < 0 || idPtr == nint.Zero)
            {
                return null;
            }

            return Marshal.PtrToStringUni(idPtr);
        }
        finally
        {
            if (idPtr != nint.Zero)
            {
                NativeMethods.CoTaskMemFree(idPtr);
            }
        }
    }

    internal static string? ReadFriendlyName(IMMDevice device)
    {
        IPropertyStore? store = null;
        PropVariant prop = default;
        try
        {
            int hr = device.OpenPropertyStore(StorageAccessMode.Read, out store);
            if (hr < 0 || store is null)
            {
                return null;
            }

            PropertyKey key = ComGuids.PkeyDeviceFriendlyName;
            hr = store.GetValue(in key, out prop);
            if (hr < 0 || prop.Vt != VarEnumTypes.VtLpwsTr || prop.PointerValue == nint.Zero)
            {
                return null;
            }

            return Marshal.PtrToStringUni(prop.PointerValue);
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            _ = NativeMethods.PropVariantClear(ref prop);
            ReleaseCom(store);
        }
    }

    internal static void ReleaseCom(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.ReleaseComObject(comObject);
        }
    }
}
