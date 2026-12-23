using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Integra.Models;

// .NET 9+ marks CreateFromSignedFile obsolete, but it has no replacement for reading the signer off a signed file; it still works.
#pragma warning disable SYSLIB0057

namespace Integra.Services;

/// <summary>
/// Checks a program file's Authenticode signature: that the file is exactly what was signed, and who signed it.
/// Apps in the suite are signed with their own certificate (not one Windows trusts), so "the certificate's chain ends
/// in a root Windows doesn't trust" is expected and accepted. The trust comes from the thumbprint named in the
/// release's app description instead. A changed or unsigned file is always refused.
/// </summary>
public static class SignatureVerifier
{
    private const int Ok = 0;
    private const int UntrustedRoot = unchecked((int)0x800B0109); // CERT_E_UNTRUSTEDROOT: signature intact, root not trusted by Windows
    private const int NoSignature = unchecked((int)0x800B0100);   // TRUST_E_NOSIGNATURE
    private const int BadDigest = unchecked((int)0x80096010);     // TRUST_E_BAD_DIGEST: the file was changed after signing

    /// <summary>Throws unless <paramref name="path"/> is validly signed by <paramref name="expectedThumbprint"/>.</summary>
    public static void RequireSigner(string path, string expectedThumbprint)
    {
        var name = Path.GetFileName(path);
        var result = WinVerify(path);
        switch (result)
        {
            case Ok:
            case UntrustedRoot:
                break;
            case NoSignature:
                throw new UserFacingException($"{name} isn't signed, so Integra won't install it.");
            case BadDigest:
                throw new UserFacingException($"{name} has been changed since it was signed, so Integra won't install it.");
            default:
                throw new UserFacingException($"{name}'s signature isn't valid (Windows code 0x{result:X8}), so Integra won't install it.");
        }

        string actual;
        try
        {
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
            actual = cert.Thumbprint;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException)
        {
            throw new UserFacingException($"Couldn't read who signed {name}, so Integra won't install it.", ex);
        }

        if (!string.Equals(actual, ReleaseManifest.NormalizeThumbprint(expectedThumbprint), StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException($"{name} is signed by a different certificate than the release says ({actual}), so Integra won't install it.");
    }

    /// <summary>Thumbprint of the certificate that signed <paramref name="path"/>, or null when it carries no readable signature. Does not check the signature is valid; use <see cref="RequireSigner"/> for that.</summary>
    public static string? GetSignerThumbprint(string path)
    {
        try
        {
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
            return cert.Thumbprint;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Throws unless <paramref name="candidatePath"/> is validly signed by the same certificate as <paramref name="trustedPath"/>.
    /// Pins an update to the signer of the copy already running, so a release published by someone else can't replace it.
    /// </summary>
    public static void RequireSameSigner(string candidatePath, string trustedPath)
    {
        var trusted = GetSignerThumbprint(trustedPath);
        if (trusted is null)
            throw new UserFacingException($"{Path.GetFileName(trustedPath)} isn't signed, so Integra can't tell whether {Path.GetFileName(candidatePath)} comes from the same publisher. Install the official signed release instead.");
        RequireSigner(candidatePath, trusted);
    }

    private static int WinVerify(string path)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = path,
        };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,                // WTD_UI_NONE: never show a dialog
                fdwRevocationChecks = 0,       // WTD_REVOKE_NONE
                dwUnionChoice = 1,             // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 1,             // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x00000010,      // WTD_REVOCATION_CHECK_NONE: no network
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            data.dwStateAction = 2;            // WTD_STATEACTION_CLOSE
            WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(pFile);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
