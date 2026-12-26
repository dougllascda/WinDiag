using WinDiag.Core.Model;

namespace WinDiag.Core.Audit;

/// <summary>Tipo de ação suportada pelo motor de limpeza segura.</summary>
public enum CleanupActionKind
{
    /// <summary>Muda um serviço de terceiros de início Automático para Manual (reversível por snapshot).</summary>
    ServiceToManual,
    /// <summary>Remove uma entrada órfã, duplicada ou residual do Registro (reversível por snapshot).</summary>
    RemoveRegistryValue,
    /// <summary>Exclui um serviço Win32 órfão cujo executável não existe mais (salva backup .reg antes).</summary>
    DeleteOrphanService,
    /// <summary>Remove uma tarefa agendada órfã ou residual (salva backup .xml antes).</summary>
    UnregisterScheduledTask,
    /// <summary>Abre o desinstalador oficial interativo de um programa redundante (nunca silencioso).</summary>
    LaunchInteractiveUninstall,
}

/// <summary>Nível de reversibilidade de uma ação de limpeza.</summary>
public enum CleanupReversibility
{
    /// <summary>Totalmente reversível pelo histórico de snapshots do WinDiag.</summary>
    ReversibleSnapshot,
    /// <summary>Exige confirmação e salva backup (.reg ou .xml) antes de remover.</summary>
    BackupBeforeDelete,
    /// <summary>Delega ao desinstalador oficial interativo do fabricante.</summary>
    InteractiveExternal,
}

/// <summary>Resultado da verificação de assinatura digital Authenticode de um executável.</summary>
public enum SignatureStatus
{
    /// <summary>Assinatura digital válida e confiável.</summary>
    Valid,
    /// <summary>Arquivo sem assinatura digital.</summary>
    Unsigned,
    /// <summary>Assinatura presente, mas inválida ou não confiável.</summary>
    Untrusted,
    /// <summary>Arquivo não encontrado no disco.</summary>
    NotFound,
    /// <summary>Não foi possível determinar a assinatura.</summary>
    Unknown,
}

/// <summary>Entrada de inicialização inspecionada pela auditoria (Run, RunOnce, Startup ou StartupApproved).</summary>
public sealed class AuditStartupEntry
{
    /// <summary>Caminho completo da chave de registro no formato <c>HKLM:\...</c> ou <c>HKCU:\...</c>.</summary>
    public string RegistryPath { get; init; } = "";
    /// <summary>Rótulo curto da origem (ex.: "HKLM Run", "HKLM Run32", "StartupApproved").</summary>
    public string Location { get; init; } = "";
    /// <summary>Nome do valor no registro ou do arquivo na pasta Inicializar.</summary>
    public string Name { get; init; } = "";
    /// <summary>Comando configurado (vazio para entradas apenas em StartupApproved).</summary>
    public string Command { get; init; } = "";
    /// <summary>Caminho de executável extraído do comando, quando identificável.</summary>
    public string? TargetExe { get; init; }
    /// <summary>true se o executável alvo existe no disco; false se não existe; null se não verificável.</summary>
    public bool? TargetExists { get; init; }
    /// <summary>Outra versão instalada detectada na mesma pasta pai quando o executável ausente está em pasta versionada.</summary>
    public string? InstalledSiblingVersion { get; init; }
    /// <summary>true se o item está habilitado na inicialização.</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>true se vem de uma chave RunOnce.</summary>
    public bool IsRunOnce { get; init; }
    /// <summary>true se o executável alvo não existe mais no disco.</summary>
    public bool IsOrphan { get; init; }
    /// <summary>true se é entrada duplicada em WOW6432Node já gerenciada em HKCU.</summary>
    public bool IsDuplicate { get; init; }
    /// <summary>true se é resíduo em StartupApproved sem entrada correspondente ativa.</summary>
    public bool IsResidualApproved { get; init; }
    /// <summary>true se a entrada pertence ao perfil do usuário atual (HKCU).</summary>
    public bool PerUser { get; init; }
    /// <summary>true se protegida pela trava de segurança.</summary>
    public bool Protected { get; init; }
    /// <summary>Motivo da proteção, quando <see cref="Protected"/> é true.</summary>
    public string? ProtectionReason { get; init; }
}

/// <summary>Tarefa agendada não-Windows ou oculta encontrada na auditoria.</summary>
public sealed class AuditTaskEntry
{
    /// <summary>Caminho completo da tarefa (ex.: <c>\Pasta\Nome</c>).</summary>
    public string FullPath { get; init; } = "";
    /// <summary>Pasta da tarefa (ex.: <c>\</c> ou <c>\Vendor\</c>).</summary>
    public string TaskPath { get; init; } = "";
    /// <summary>Nome da tarefa.</summary>
    public string TaskName { get; init; } = "";
    /// <summary>Estado da tarefa (Ready, Running, Queued, etc.).</summary>
    public string State { get; init; } = "";
    /// <summary>true se a tarefa está marcada como oculta.</summary>
    public bool Hidden { get; init; }
    /// <summary>Resumo das ações configuradas (executável e argumentos).</summary>
    public string Actions { get; init; } = "";
    /// <summary>Caminho do executável principal extraído da ação, se houver.</summary>
    public string? TargetExe { get; init; }
    /// <summary>true se o executável existe; false se não existe; null se não verificável.</summary>
    public bool? TargetExists { get; init; }
    /// <summary>Outra versão instalada detectada na mesma pasta pai quando o executável ausente está em pasta versionada.</summary>
    public string? InstalledSiblingVersion { get; init; }
    /// <summary>true se o executável local da tarefa não existe mais.</summary>
    public bool IsOrphan { get; init; }
    /// <summary>true se corresponde a padrão residual de programa já removido.</summary>
    public bool IsResidual { get; init; }
    /// <summary>true se protegida pela trava de segurança.</summary>
    public bool Protected { get; init; }
    /// <summary>Motivo da proteção, quando <see cref="Protected"/> é true.</summary>
    public string? ProtectionReason { get; init; }
}

/// <summary>Serviço de terceiros inspecionado pela auditoria.</summary>
public sealed class AuditServiceEntry
{
    /// <summary>Nome interno do serviço (SERVICE_NAME).</summary>
    public string Name { get; init; } = "";
    /// <summary>Nome amigável do serviço.</summary>
    public string DisplayName { get; init; } = "";
    /// <summary>Modo de início (Auto, Manual, Disabled, etc.).</summary>
    public string StartMode { get; init; } = "";
    /// <summary>Estado atual (Running, Stopped, etc.).</summary>
    public string State { get; init; } = "";
    /// <summary>Tipo do serviço reportado pelo WMI (ex.: Own Process, Kernel Driver).</summary>
    public string ServiceType { get; init; } = "";
    /// <summary>Caminho completo registrado em <c>PathName</c>.</summary>
    public string PathName { get; init; } = "";
    /// <summary>Caminho de executável extraído (null para drivers kernel/FS).</summary>
    public string? TargetExe { get; init; }
    /// <summary>true se o executável existe; false se não existe; null se não verificável.</summary>
    public bool? TargetExists { get; init; }
    /// <summary>Outra versão instalada detectada na mesma pasta pai quando o executável ausente está em pasta versionada.</summary>
    public string? InstalledSiblingVersion { get; init; }
    /// <summary>true se é driver kernel ou de sistema de arquivos (nunca tratado como órfão).</summary>
    public bool IsDriver { get; init; }
    /// <summary>true se é serviço Win32 órfão (não driver, não protegido e .exe ausente).</summary>
    public bool IsOrphan { get; init; }
    /// <summary>true se protegido pela trava de segurança.</summary>
    public bool Protected { get; init; }
    /// <summary>Motivo da proteção, quando <see cref="Protected"/> é true.</summary>
    public string? ProtectionReason { get; init; }
}

/// <summary>Grupo de processos em execução sem janela visível fora da pasta do Windows.</summary>
public sealed class AuditHiddenProcess
{
    /// <summary>Nome do processo.</summary>
    public string ProcessName { get; init; } = "";
    /// <summary>Quantidade de instâncias compartilhando o mesmo executável.</summary>
    public int InstanceCount { get; init; }
    /// <summary>Soma do working set das instâncias, em MB.</summary>
    public double RamMB { get; init; }
    /// <summary>Resultado da verificação Authenticode.</summary>
    public SignatureStatus Signature { get; init; }
    /// <summary>Nome do assinante (CN do certificado), quando disponível.</summary>
    public string? Signer { get; init; }
    /// <summary>Caminho completo do executável.</summary>
    public string ExecutablePath { get; init; } = "";
}

/// <summary>Vínculo de persistência WMI em <c>root\subscription</c>.</summary>
/// <param name="Filter">Referência ao filtro de evento (<c>__EventFilter</c>).</param>
/// <param name="Consumer">Referência ao consumidor de evento.</param>
public sealed record AuditWmiBinding(string Filter, string Consumer);

/// <summary>Programa instalado avaliado quanto à proteção, redundância e anomalias.</summary>
public sealed class AuditInstalledApp
{
    /// <summary>Nome exibido (<c>DisplayName</c>).</summary>
    public string Name { get; init; } = "";
    /// <summary>Versão instalada.</summary>
    public string Version { get; init; } = "";
    /// <summary>Publicador.</summary>
    public string Publisher { get; init; } = "";
    /// <summary>Data de instalação informada (quando houver).</summary>
    public string InstallDate { get; init; } = "";
    /// <summary>Comando de desinstalação interativa (<c>UninstallString</c>).</summary>
    public string UninstallString { get; init; } = "";
    /// <summary>Pasta de instalação informada.</summary>
    public string InstallLocation { get; init; } = "";
    /// <summary>true se vem de <c>HKCU</c>.</summary>
    public bool FromUserHive { get; init; }
    /// <summary>true se é pacote Appx/MSIX.</summary>
    public bool IsAppx { get; init; }
    /// <summary>true se protegido pela trava de segurança.</summary>
    public bool Protected { get; init; }
    /// <summary>Motivo da proteção, quando <see cref="Protected"/> é true.</summary>
    public string? ProtectionReason { get; init; }
    /// <summary>Nome do grupo de redundância detectado (null quando não redundante).</summary>
    public string? RedundancyGroup { get; init; }
    /// <summary>true se a entrada parece anômala/suspeita (alerta somente leitura).</summary>
    public bool SuspiciousEntry { get; init; }
    /// <summary>Motivo do alerta de entrada suspeita.</summary>
    public string? SuspiciousReason { get; init; }
}

/// <summary>Ação candidata à limpeza segura (sempre desmarcada por padrão na interface).</summary>
public sealed class CleanupCandidate
{
    /// <summary>Identificador único do candidato na auditoria.</summary>
    public string Id { get; init; } = "";
    /// <summary>Tipo da ação.</summary>
    public CleanupActionKind Kind { get; init; }
    /// <summary>Nível de reversibilidade.</summary>
    public CleanupReversibility Reversibility { get; init; }
    /// <summary>Título curto exibido ao usuário.</summary>
    public string Title { get; init; } = "";
    /// <summary>Alvo técnico (serviço, chave/valor, tarefa ou programa).</summary>
    public string Target { get; init; } = "";
    /// <summary>Motivo pelo qual foi sugerido.</summary>
    public string Reason { get; init; } = "";
    /// <summary>Caminho da chave de registro (quando aplicável).</summary>
    public string? RegistryPath { get; init; }
    /// <summary>Nome do valor no registro (quando aplicável).</summary>
    public string? RegistryValueName { get; init; }
    /// <summary>Nome do serviço do Windows (quando aplicável).</summary>
    public string? ServiceName { get; init; }
    /// <summary>Caminho completo da tarefa agendada (quando aplicável).</summary>
    public string? TaskFullPath { get; init; }
    /// <summary>Caminho do executável esperado (para revalidação de órfãos antes de excluir).</summary>
    public string? TargetExe { get; init; }
    /// <summary>Outra versão instalada detectada na mesma pasta pai quando o executável ausente está em pasta versionada.</summary>
    public string? InstalledSiblingVersion { get; init; }
    /// <summary>Programa associado para desinstalação interativa (quando aplicável).</summary>
    public AuditInstalledApp? UninstallApp { get; init; }
    /// <summary>true se altera dados do usuário atual (HKCU).</summary>
    public bool PerUser { get; init; }
    /// <summary>true se bloqueado pela trava de segurança.</summary>
    public bool Protected { get; init; }
    /// <summary>Motivo da proteção.</summary>
    public string? ProtectionReason { get; init; }
    /// <summary>Seleção inicial na interface (sempre false por segurança).</summary>
    public bool DefaultSelected { get; init; }
}

/// <summary>Item avaliado no plano de simulação (Dry-Run) da limpeza segura.</summary>
public sealed class CleanupPlanItem
{
    /// <summary>Candidato original.</summary>
    public required CleanupCandidate Candidate { get; init; }
    /// <summary>true se passou por todas as travas de segurança e permissão.</summary>
    public bool Allowed { get; init; }
    /// <summary>Motivo do bloqueio quando <see cref="Allowed"/> é false.</summary>
    public string? BlockReason { get; init; }
    /// <summary>Descrição exata da ação que seria executada.</summary>
    public string ActionPreview { get; init; } = "";
    /// <summary>Descrição simples da ação em linguagem natural, sem comandos técnicos.</summary>
    public string SimplePreview { get; init; } = "";
    /// <summary>Caminho do arquivo de backup prévio (.reg ou .xml), quando aplicável.</summary>
    public string? BackupPath { get; init; }
}

/// <summary>Plano consolidado de simulação/execução da limpeza segura.</summary>
public sealed class CleanupPlan
{
    /// <summary>Itens incluídos no plano.</summary>
    public IReadOnlyList<CleanupPlanItem> Items { get; init; } = Array.Empty<CleanupPlanItem>();
    /// <summary>true se existe ao menos um item permitido de Nível 2 (backup antes de excluir).</summary>
    public bool HasLevel2Actions => Items.Any(i => i.Allowed && i.Candidate.Reversibility == CleanupReversibility.BackupBeforeDelete);
}

/// <summary>Resultado completo da auditoria de persistência e limpeza (100% somente leitura).</summary>
public sealed class AuditReport
{
    /// <summary>Momento da coleta em UTC.</summary>
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
    /// <summary>true se o processo rodou como administrador.</summary>
    public bool IsAdmin { get; init; }
    /// <summary>true se foi elevado com outra conta de administrador (HKCU omitido).</summary>
    public bool ElevatedAsOtherUser { get; init; }
    /// <summary>Entradas de inicialização encontradas.</summary>
    public List<AuditStartupEntry> Startup { get; } = new();
    /// <summary>Tarefas agendadas não-Windows ou ocultas.</summary>
    public List<AuditTaskEntry> Tasks { get; } = new();
    /// <summary>Serviços de terceiros (automáticos, em execução, órfãos ou drivers).</summary>
    public List<AuditServiceEntry> Services { get; } = new();
    /// <summary>Processos sem janela em execução fora de <c>C:\Windows</c>.</summary>
    public List<AuditHiddenProcess> HiddenProcesses { get; } = new();
    /// <summary>Vínculos de persistência WMI em <c>root\subscription</c>.</summary>
    public List<AuditWmiBinding> WmiBindings { get; } = new();
    /// <summary>Programas instalados avaliados.</summary>
    public List<AuditInstalledApp> InstalledApps { get; } = new();
    /// <summary>Ações candidatas à limpeza segura.</summary>
    public List<CleanupCandidate> Candidates { get; } = new();
    /// <summary>Notas de leitura parcial ou avisos.</summary>
    public List<string> Notes { get; } = new();
}
