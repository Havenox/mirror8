using System.Runtime.InteropServices;
using Mirror8.Audio.Interop;

namespace Mirror8.Audio;

/// <summary>
/// Wrapper seguro de IPolicyConfig::SetDefaultEndpoint para os 3 papéis (eConsole, eMultimedia, eCommunications).
/// Nunca propaga COMException para manter o motor funcional mesmo se um update do Windows alterar o IID.
/// </summary>
internal static class PolicyConfigClient
{
    public static bool TrySetDefaultEndpoint(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        IPolicyConfig? policyConfig = null;
        try
        {
            policyConfig = (IPolicyConfig)new PolicyConfigClientComObject();
            int hr1 = policyConfig.SetDefaultEndpoint(deviceId, ERole.Console);
            int hr2 = policyConfig.SetDefaultEndpoint(deviceId, ERole.Multimedia);
            int hr3 = policyConfig.SetDefaultEndpoint(deviceId, ERole.Communications);

            return hr1 >= 0 && hr2 >= 0 && hr3 >= 0;
        }
        catch (COMException)
        {
            return false;
        }
        catch (InvalidCastException)
        {
            return false;
        }
        finally
        {
            if (policyConfig is not null && Marshal.IsComObject(policyConfig))
            {
                Marshal.ReleaseComObject(policyConfig);
            }
        }
    }
}
