using WinDiag.Core.Model;

namespace WinDiag.Core.Collectors;

/// <summary>Dispositivo USB reportado pelo PnP com código de erro do ConfigManager.</summary>
/// <param name="Name">Nome do dispositivo informado pela WMI.</param>
/// <param name="PnpDeviceId">Identificador PNPDeviceID do dispositivo.</param>
/// <param name="ErrorCode">Código de erro do ConfigManager (ex.: 43).</param>
/// <param name="Description">Descrição adicional do dispositivo ou da falha.</param>
public sealed record RawUsbDevice(string Name, string PnpDeviceId, int ErrorCode, string? Description);

/// <summary>Unidade removível reportada pelo Windows (Win32_LogicalDisk com DriveType = 2).</summary>
/// <param name="DriveLetter">Letra da unidade (ex.: "D:").</param>
/// <param name="Model">Modelo ou rótulo disponível para a unidade.</param>
/// <param name="SizeBytes">Capacidade em bytes, ou null se inacessível.</param>
/// <param name="MediaLoaded">Indica se há mídia detectada, quando informado.</param>
/// <param name="HasIoError">true se ocorreu falha de E/S ao acessar a unidade.</param>
/// <param name="ErrorMessage">Mensagem de erro observada na leitura, se houver.</param>
public sealed record RawRemovableDrive(string DriveLetter, string? Model, long? SizeBytes, bool? MediaLoaded, bool HasIoError, string? ErrorMessage);

/// <summary>Diagnóstico puro para dispositivos USB com erro (Código 43) e unidades removíveis inacessíveis.</summary>
public static class UsbDiagnostics
{
    /// <summary>Identifica o estágio conhecido de enumeração USB em nomes/descrições de erro Código 43.</summary>
    /// <param name="name">Nome do dispositivo.</param>
    /// <param name="description">Descrição do dispositivo ou erro.</param>
    public static string? ExtractCode43Stage(string? name, string? description)
    {
        var text = $"{name} {description}";
        if (string.IsNullOrWhiteSpace(text)) return null;

        if (HasAny(text, "Device Descriptor Request Failed", "Falha na Solicitação de Descritor de Dispositivo", "Solicitação de Descritor de Dispositivo"))
            return Loc.T("Falha na solicitação do descritor de dispositivo", "Device Descriptor Request Failed");
        if (HasAny(text, "Port Reset Failed", "Falha na Redefinição de Porta", "Falha ao Redefinir Porta", "Redefinição de Porta"))
            return Loc.T("Falha na redefinição de porta", "Port Reset Failed");
        if (HasAny(text, "Set Address Failed", "Falha na Definição de Endereço", "Falha ao Definir Endereço", "Definição de Endereço"))
            return Loc.T("Falha na definição de endereço", "Set Address Failed");
        if (HasAny(text, "Invalid Configuration Descriptor", "Descritor de Configuração Inválido"))
            return Loc.T("Descritor de configuração inválido", "Invalid Configuration Descriptor");
        if (HasAny(text, "Link in Compliance Mode", "Link em Modo de Conformidade"))
            return Loc.T("Link em modo de conformidade", "Link in Compliance Mode");
        if (HasAny(text, "Enumeration", "Enumeração"))
            return Loc.T("Falha na enumeração USB", "USB enumeration failure");
        return null;
    }

    /// <summary>Emite grupo e achados de aviso para dispositivos USB com ConfigManagerErrorCode = 43.</summary>
    /// <param name="devices">Lista de dispositivos USB coletados.</param>
    /// <param name="res">Seção de armazenamento onde os resultados serão registrados.</param>
    public static void AnalyzePnpError43(IReadOnlyList<RawUsbDevice> devices, SectionResult res)
    {
        var failed = devices.Where(d => d.ErrorCode == 43).ToList();
        if (failed.Count == 0) return;

        var g = res.Group(Loc.T("Dispositivos USB com erro (Código 43)", "USB devices with errors (Code 43)"));
        for (int i = 0; i < failed.Count; i++)
        {
            var dev = failed[i];
            var display = string.IsNullOrWhiteSpace(dev.Name)
                ? Loc.T("Dispositivo USB não identificado", "Unidentified USB device")
                : dev.Name.Trim();
            var stage = ExtractCode43Stage(dev.Name, dev.Description);
            var generic = IsGenericUsbName(dev.Name);

            var evidenceParts = new List<string> { Loc.T("Código 43", "Code 43") };
            if (stage is not null) evidenceParts.Add(stage);
            if (!string.IsNullOrWhiteSpace(dev.PnpDeviceId)) evidenceParts.Add(dev.PnpDeviceId.Trim());
            var evidence = string.Join(" | ", evidenceParts);

            g.Add(display, evidence, Severity.Aviso);

            var explain = Loc.T(
                "O Windows interrompeu o dispositivo USB porque ele reportou problemas durante a inicialização.",
                "Windows stopped the USB device because it reported problems during initialization.");
            if (stage is not null)
                explain += " " + Loc.T($"Estágio reportado: {stage}.", $"Reported stage: {stage}.");
            if (generic)
                explain += " " + Loc.T(
                    "Como o nome é genérico/desconhecido, não atribua a falha a um periférico específico sem identificá-lo antes.",
                    "Because the name is generic/unknown, do not attribute the fault to a specific peripheral without identifying it first.");

            var action = generic
                ? Loc.T(
                    "Desconecte periféricos USB não essenciais um a um para identificar qual gera o erro; teste outra porta traseira ou cabo.",
                    "Disconnect non-essential USB peripherals one by one to identify which one triggers the error; test another rear port or cable.")
                : Loc.T(
                    "Teste em outra porta USB (preferencialmente traseira da placa-mãe) e com outro cabo; se persistir, verifique o dispositivo em outro PC.",
                    "Test in another USB port (preferably a rear motherboard port) and with another cable; if it persists, check the device on another PC.");

            var simple = generic
                ? Loc.T(
                    "Um dispositivo USB genérico ou desconhecido apresentou erro (Código 43). Não aponte um periférico específico antes de identificá-lo desconectando um por vez.",
                    "A generic or unknown USB device reported an error (Code 43). Do not blame a specific peripheral before identifying it by unplugging devices one at a time.")
                : Loc.T(
                    $"O dispositivo USB \"{display}\" apresentou erro (Código 43). Troque de porta ou cabo para testar.",
                    $"The USB device \"{display}\" reported an error (Code 43). Try another port or cable to test.");

            res.Find(
                Severity.Aviso,
                Loc.T("Erro USB (Código 43): ", "USB error (Code 43): ") + display,
                evidence,
                explain,
                action,
                id: $"storage.usb_code43.{i}",
                simple: simple);
        }
    }

    /// <summary>Emite achados de aviso para unidades removíveis reconhecidas pelo Windows cuja capacidade está inacessível ou com erro de E/S.</summary>
    /// <param name="drives">Lista de unidades removíveis coletadas.</param>
    /// <param name="res">Seção de armazenamento onde os resultados serão registrados.</param>
    public static void AnalyzeRemovableDrives(IReadOnlyList<RawRemovableDrive> drives, SectionResult res)
    {
        var problematic = drives.Where(d => d.SizeBytes is null or <= 0 || d.HasIoError).ToList();
        if (problematic.Count == 0) return;

        var g = res.Group(Loc.T("Unidades removíveis com falha de acesso", "Removable drives with access errors"));
        for (int i = 0; i < problematic.Count; i++)
        {
            var drv = problematic[i];
            var rawLetter = string.IsNullOrWhiteSpace(drv.DriveLetter) ? $"#{i}" : drv.DriveLetter.Trim();
            var display = rawLetter.EndsWith(':') || rawLetter.StartsWith('#') ? rawLetter : rawLetter + ":";
            var idSuffix = rawLetter.TrimEnd(':').ToUpperInvariant();

            var evidenceParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(drv.Model)) evidenceParts.Add(drv.Model.Trim());
            if (drv.HasIoError) evidenceParts.Add(Loc.T("erro de E/S", "I/O error"));
            if (drv.SizeBytes is null) evidenceParts.Add(Loc.T("capacidade inacessível", "capacity unavailable"));
            else if (drv.SizeBytes <= 0) evidenceParts.Add(Loc.T($"capacidade {drv.SizeBytes} B", $"capacity {drv.SizeBytes} B"));
            if (drv.MediaLoaded == false) evidenceParts.Add(Loc.T("mídia não carregada", "media not loaded"));
            if (!string.IsNullOrWhiteSpace(drv.ErrorMessage)) evidenceParts.Add(drv.ErrorMessage.Trim());
            var evidence = string.Join(" | ", evidenceParts);

            g.Add(display, evidence, Severity.Aviso);

            var title = Loc.T($"Unidade removível inacessível: {display}", $"Inaccessible removable drive: {display}");
            var explain = Loc.T(
                $"O Windows reconheceu o dispositivo ({display}), mas não conseguiu acessar a capacidade dele. Isso pode ocorrer por mau contato, cabo defeituoso, leitor sem mídia ou falha no controlador/memória do dispositivo.",
                $"Windows recognized the device ({display}), but could not access its capacity. This can happen due to poor contact, a faulty cable, an empty reader slot, or a controller/memory failure.");
            var action = Loc.T(
                "Reconecte o dispositivo em outra porta USB (evite hubs) e teste em outro computador. Se houver arquivos importantes, evite ações que gravem na mídia e verifique apenas em modo de leitura ou com o utilitário do fabricante.",
                "Reconnect the device to another USB port (avoid hubs) and test on another computer. If important files are stored on it, avoid writing to the media and inspect it in read-only mode or with the manufacturer's utility.");
            var simple = Loc.T(
                $"O Windows reconheceu a unidade {display}, mas não conseguiu ler a capacidade dela. Teste outra porta USB ou outro PC antes de tomar qualquer decisão sobre os dados.",
                $"Windows recognized drive {display}, but could not read its capacity. Try another USB port or another PC before making any decision about your data.");

            res.Find(
                Severity.Aviso,
                title,
                evidence,
                explain,
                action,
                id: $"storage.usb_io.{idSuffix}",
                simple: simple);
        }
    }

    /// <summary>Indica se o nome retornado para o dispositivo USB é genérico ou desconhecido.</summary>
    /// <param name="name">Nome do dispositivo.</param>
    private static bool IsGenericUsbName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        var trimmed = name.Trim();
        if (trimmed.Equals("USB Device", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Dispositivo USB", StringComparison.OrdinalIgnoreCase))
            return true;
        return HasAny(trimmed, "Unknown USB Device", "Dispositivo USB Desconhecido", "Unknown Device", "Dispositivo Desconhecido");
    }

    /// <summary>Verifica se o texto contém qualquer um dos trechos informados (sem diferenciar maiúsculas).</summary>
    /// <param name="text">Texto analisado.</param>
    /// <param name="terms">Trechos procurados.</param>
    private static bool HasAny(string text, params string[] terms)
        => terms.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
}
