namespace Bread.Application.Installation;

using System.Runtime.InteropServices;

/// <summary>Authenticode trust state of a portable executable file.</summary>
public enum SignatureStatus
{
    /// <summary>Windows trusts the embedded signature and the file digest matches.</summary>
    Verified,

    /// <summary>No embedded signature is present.</summary>
    NotSigned,

    /// <summary>A signature is present but invalid, distrusted or broken, or the file is missing.</summary>
    Invalid,
}

/// <summary>Result of an Authenticode verification pass.</summary>
public sealed record SignatureVerificationResult(SignatureStatus Status, string Detail)
{
    public bool IsVerified => Status == SignatureStatus.Verified;

    public string StatusText => Status switch
    {
        SignatureStatus.Verified => "Verified",
        SignatureStatus.NotSigned => "Not signed",
        _ => "Invalid",
    };
}

/// <summary>Verifies the Authenticode signature of a downloaded or extracted executable.</summary>
public interface ISignatureVerifier
{
    SignatureVerificationResult Verify(string filePath);
}

/// <summary>
/// Windows Authenticode verification through <c>WinVerifyTrust</c> with the generic
/// <c>WINTRUST_ACTION_GENERIC_VERIFY_V2</c> policy. No UI is shown, revocation checks are
/// disabled for offline-safe operation and the result maps to the three
/// <see cref="SignatureStatus"/> states.
/// </summary>
public sealed class AuthenticodeVerifier : ISignatureVerifier
{
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdRevocationCheckNone = 0x00000010;
    private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;

    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);
    private const int TrustEProviderUnknown = unchecked((int)0x800B0001);
    private const int TrustEBadDigest = unchecked((int)0x80096010);
    private const int TrustEExplicitDistrust = unchecked((int)0x800B0111);
    private const int TrustESubjectNotTrusted = unchecked((int)0x800B0004);
    private const int CertEUntrustedRoot = unchecked((int)0x800B0109);
    private const int CertEChaining = unchecked((int)0x800B010A);

    private static readonly Guid GenericVerifyV2 = new("00aac56b-cd44-11d0-8cc2-00c04fc295ee");

    public SignatureVerificationResult Verify(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new SignatureVerificationResult(
                SignatureStatus.Invalid,
                "File not found for Authenticode verification.");
        }

        if (!OperatingSystem.IsWindows())
        {
            return new SignatureVerificationResult(
                SignatureStatus.Invalid,
                "Authenticode verification is only available on Windows.");
        }

        var filePathPointer = IntPtr.Zero;
        try
        {
            filePathPointer = Marshal.StringToCoTaskMemUni(Path.GetFullPath(filePath));
            var fileInfo = new WinTrustFileInfo
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                FilePath = filePathPointer,
                FileHandle = IntPtr.Zero,
                KnownSubject = IntPtr.Zero,
            };

            var data = new WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustData>(),
                PolicyCallbackData = IntPtr.Zero,
                SipClientData = IntPtr.Zero,
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceFile,
                FileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>()),
                StateAction = WtdStateActionVerify,
                StateData = IntPtr.Zero,
                UrlReference = IntPtr.Zero,
                ProvFlags = WtdRevocationCheckNone | WtdCacheOnlyUrlRetrieval,
                UiContext = 0,
                SignatureSettings = IntPtr.Zero,
            };

            try
            {
                Marshal.StructureToPtr(fileInfo, data.FileInfo, fDeleteOld: false);
                var action = GenericVerifyV2;
                var result = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
                data.StateAction = WtdStateActionClose;
                WinVerifyTrust(IntPtr.Zero, ref action, ref data);
                return MapResult(result, filePath);
            }
            finally
            {
                if (data.FileInfo != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(data.FileInfo);
                }
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or SEHException)
        {
            return new SignatureVerificationResult(
                SignatureStatus.Invalid,
                $"Authenticode verification could not run: {exception.Message}");
        }
        finally
        {
            if (filePathPointer != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(filePathPointer);
            }
        }
    }

    private static SignatureVerificationResult MapResult(int result, string filePath)
    {
        var fileName = Path.GetFileName(filePath);
        return result switch
        {
            0 => new SignatureVerificationResult(
                SignatureStatus.Verified,
                $"Authenticode signature of {fileName} is valid."),
            TrustENoSignature or TrustESubjectFormUnknown or TrustEProviderUnknown => new SignatureVerificationResult(
                SignatureStatus.NotSigned,
                $"{fileName} has no Authenticode signature."),
            TrustEBadDigest => new SignatureVerificationResult(
                SignatureStatus.Invalid,
                $"{fileName} does not match its embedded signature (digest mismatch)."),
            TrustEExplicitDistrust => new SignatureVerificationResult(
                SignatureStatus.Invalid,
                $"The signing certificate of {fileName} is explicitly distrusted."),
            TrustESubjectNotTrusted => new SignatureVerificationResult(
                SignatureStatus.Invalid,
                $"The signer of {fileName} is not trusted."),
            CertEUntrustedRoot => new SignatureVerificationResult(
                SignatureStatus.Invalid,
                $"The signature of {fileName} chains to an untrusted root certificate."),
            CertEChaining => new SignatureVerificationResult(
                SignatureStatus.Invalid,
                $"The signature certificate chain of {fileName} could not be built."),
            _ => new SignatureVerificationResult(
                SignatureStatus.Invalid,
                $"Authenticode verification of {fileName} failed with 0x{result:X8}."),
        };
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, ref WinTrustData data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint StructSize;
        public IntPtr FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint StructSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfo;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProvFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }
}
