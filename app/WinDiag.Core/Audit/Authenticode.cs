using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace WinDiag.Core.Audit;

/// <summary>Verificação nativa de assinatura digital Authenticode via <c>wintrust.dll</c> (sem PowerShell e sem acesso à rede).</summary>
public static class Authenticode
{
    /// <summary>GUID da ação padrão <c>WINTRUST_ACTION_GENERIC_VERIFY_V2</c>.</summary>
    private static readonly Guid GenericVerifyV2 = new("{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}");

    /// <summary>Sem interface gráfica.</summary>
    private const uint WtdUiNone = 2;
    /// <summary>Sem verificação de revogação online (evita travar sem internet).</summary>
    private const uint WtdRevokeNone = 0;
    /// <summary>Tipo de alvo: arquivo.</summary>
    private const uint WtdChoiceFile = 1;
    /// <summary>Executa a verificação.</summary>
    private const uint WtdStateActionVerify = 1;
    /// <summary>Fecha o estado e libera handles.</summary>
    private const uint WtdStateActionClose = 2;
    /// <summary>Sinalizador para não acessar a rede durante a verificação.</summary>
    private const uint WtdCacheOnlyUrlRetrieval = 0x1000;
    /// <summary>Código retornado quando não há assinatura no arquivo.</summary>
    private const uint TrustENoSignature = 0x800B0100;
    /// <summary>Código retornado quando a assinatura ou cadeia não é confiável.</summary>
    private const uint TrustESubjectNotTrusted = 0x800B0004;
    /// <summary>Código retornado quando o certificado está fora da validade ou revogado.</summary>
    private const uint CertEExpired = 0x800B0101;
    /// <summary>Código retornado quando a cadeia é inválida.</summary>
    private const uint CertEUntrustedRoot = 0x800B0109;

    /// <summary>Estrutura nativa <c>WINTRUST_FILE_INFO</c>.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        /// <summary>Tamanho da estrutura em bytes.</summary>
        public uint StructSize;
        /// <summary>Caminho completo do arquivo.</summary>
        public string FilePath;
        /// <summary>Handle opcional do arquivo.</summary>
        public IntPtr FileHandle;
        /// <summary>GUID opcional do assunto conhecido.</summary>
        public IntPtr KnownSubject;
    }

    /// <summary>Estrutura nativa <c>WINTRUST_DATA</c>.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        /// <summary>Tamanho da estrutura em bytes.</summary>
        public uint StructSize;
        /// <summary>Ponteiro para dados de política.</summary>
        public IntPtr PolicyCallbackData;
        /// <summary>Ponteiro para dados SIP.</summary>
        public IntPtr SipClientData;
        /// <summary>Modo de UI (<c>WTD_UI_NONE</c>).</summary>
        public uint UIChoice;
        /// <summary>Verificação de revogação (<c>WTD_REVOKE_NONE</c>).</summary>
        public uint RevocationChecks;
        /// <summary>Tipo de entrada (<c>WTD_CHOICE_FILE</c>).</summary>
        public uint UnionChoice;
        /// <summary>Ponteiro para <see cref="WinTrustFileInfo"/>.</summary>
        public IntPtr FileInfoPtr;
        /// <summary>Ação de estado (verify/close).</summary>
        public uint StateAction;
        /// <summary>Handle de estado devolvido pelo Windows.</summary>
        public IntPtr StateData;
        /// <summary>Referência opcional de URL.</summary>
        public string? UrlReference;
        /// <summary>Sinalizadores do provedor.</summary>
        public uint ProvFlags;
        /// <summary>Contexto de UI.</summary>
        public uint UIContext;
        /// <summary>Configurações de assinatura.</summary>
        public IntPtr SignatureSettings;
    }

    /// <summary>Importação nativa de <c>WinVerifyTrust</c> em <c>wintrust.dll</c>.</summary>
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionId, ref WinTrustData pWvtData);

    /// <summary>Verifica a assinatura Authenticode de um executável sem lançar exceções e sem consultar a rede.</summary>
    /// <param name="filePath">Caminho completo do arquivo.</param>
    public static (SignatureStatus Status, string? Signer) Verify(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (SignatureStatus.NotFound, null);

        IntPtr filePtr = IntPtr.Zero;
        var wtd = new WinTrustData();
        bool opened = false;
        try
        {
            var fi = new WinTrustFileInfo
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                FilePath = filePath,
                FileHandle = IntPtr.Zero,
                KnownSubject = IntPtr.Zero,
            };
            filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fi, filePtr, false);

            wtd = new WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustData>(),
                UIChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceFile,
                FileInfoPtr = filePtr,
                StateAction = WtdStateActionVerify,
                ProvFlags = WtdCacheOnlyUrlRetrieval,
            };
            opened = true;
            uint hr = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref wtd);
            var signer = ReadSigner(filePath);
            var status = hr switch
            {
                0 => SignatureStatus.Valid,
                TrustENoSignature => SignatureStatus.Unsigned,
                TrustESubjectNotTrusted or CertEExpired or CertEUntrustedRoot => SignatureStatus.Untrusted,
                _ => signer is null ? SignatureStatus.Unsigned : SignatureStatus.Untrusted,
            };
            return (status, signer);
        }
        catch
        {
            return (SignatureStatus.Unknown, null);
        }
        finally
        {
            if (opened)
            {
                try
                {
                    wtd.StateAction = WtdStateActionClose;
                    _ = WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref wtd);
                }
                catch { }
            }
            if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
        }
    }

    /// <summary>Extrai o nome comum (CN) do certificado embutido, se existir.</summary>
    /// <param name="filePath">Caminho completo do arquivo.</param>
    private static string? ReadSigner(string filePath)
    {
        try
        {
            using var cert = X509Certificate.CreateFromSignedFile(filePath);
            using var cert2 = new X509Certificate2(cert);
            var cn = cert2.GetNameInfo(X509NameType.SimpleName, false);
            return string.IsNullOrWhiteSpace(cn) ? cert2.Subject : cn;
        }
        catch
        {
            return null;
        }
    }
}
