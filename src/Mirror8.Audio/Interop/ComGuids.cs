namespace Mirror8.Audio.Interop;

/// <summary>
/// GUIDs e constantes HRESULT oficiais dos headers do Windows SDK (mmdeviceapi.h, audioclient.h, endpointvolume.h).
/// </summary>
internal static class ComGuids
{
    // CLSIDs
    public const string MMDeviceEnumeratorClsidString = "BCDE0395-E52F-467C-8E3D-C4579291692E";
    public const string PolicyConfigClientClsidString = "870AF99C-171D-4F9E-AF0D-E63DF40C2BC9";

    // IIDs
    public const string IMMDeviceEnumeratorIidString = "A95664D2-9614-4F35-A746-DE8DB63617E6";
    public const string IMMDeviceIidString = "D666063F-1587-4E43-81F1-B948E807363F";
    public const string IMMDeviceCollectionIidString = "0BD7A1BE-7A1A-44DB-8397-CC5392387B5E";
    public const string IPropertyStoreIidString = "886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99";
    public const string IMMNotificationClientIidString = "7991EEC9-7E89-4D85-8390-6C703CEC60C0";
    public const string IAudioClientIidString = "1CB9AD4C-DBFA-4C32-B178-C2F568A703B2";
    public const string IAudioCaptureClientIidString = "C8ADBD64-E71E-48A0-A4DE-185C395CD317";
    public const string IAudioRenderClientIidString = "F294ACFC-3146-4483-A7BF-ADDCA7C260E2";
    public const string IAudioEndpointVolumeIidString = "5CDF2C82-841E-4546-9722-0CF74078229A";
    public const string IAudioEndpointVolumeCallbackIidString = "657804FA-D6AD-4496-8A60-352752AF4F89";
    public const string IPolicyConfigIidString = "F8679F50-850A-41CF-9C72-430F290290C8";

    public static readonly Guid AudioClientIid = new(IAudioClientIidString);
    public static readonly Guid AudioCaptureClientIid = new(IAudioCaptureClientIidString);
    public static readonly Guid AudioRenderClientIid = new(IAudioRenderClientIidString);
    public static readonly Guid AudioEndpointVolumeIid = new(IAudioEndpointVolumeIidString);

    public static readonly Guid KsDataFormatSubtypePcm = new("00000001-0000-0010-8000-00AA00389B71");
    public static readonly Guid KsDataFormatSubtypeIeeeFloat = new("00000003-0000-0010-8000-00AA00389B71");

    public static readonly PropertyKey PkeyDeviceFriendlyName = new()
    {
        FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        PropertyId = 14,
    };

    // HRESULTs críticos WASAPI
    public const int SOk = 0;
    public const int SFalse = 1;
    public const int AudclntEBufferEmpty = unchecked((int)0x88890001);
    public const int AudclntEDeviceInvalidated = unchecked((int)0x88890004);
    public const int AudclntEResourcesInvalidated = unchecked((int)0x88890026);
    public const int AudclntEBufferTooLarge = unchecked((int)0x88890006);

    // AUDCLNT_BUFFERFLAGS
    public const uint BufferFlagDataDiscontinuity = 0x1;
    public const uint BufferFlagSilent = 0x2;

    // WaitForMultipleObjects
    public const uint WaitObject0 = 0x00000000;
    public const uint WaitTimeout = 0x00000102;
    public const uint WaitFailed = 0xFFFFFFFF;
    public const uint Infinite = 0xFFFFFFFF;
}
