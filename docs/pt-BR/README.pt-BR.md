<p align="center">
  <img src="../assets/logo.png" alt="Logo do WinDiag" width="96">
</p>

<h1 align="center">WinDiag</h1>

<p align="center">
  Inventário de hardware, diagnóstico baseado em evidências, ferramentas de reparo com comandos fixos e otimizações reversíveis<br>
  para PCs Windows 10/11 de jogos e trabalho. Offline por projeto. Zero telemetria.
</p>

<p align="center">
  <a href="../../README.md">English</a> | <b>Português (Brasil)</b>
</p>

<p align="center">
  <a href="https://github.com/dougllascda/WinDiag/releases/latest"><img alt="Última versão" src="https://img.shields.io/github/v/release/dougllascda/WinDiag"></a>
  <a href="https://github.com/dougllascda/WinDiag/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/dougllascda/WinDiag/total"></a>
  <a href="https://github.com/dougllascda/WinDiag/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/dougllascda/WinDiag/ci.yml?label=CI"></a>
  <a href="../../LICENSE"><img alt="Licença" src="https://img.shields.io/badge/licen%C3%A7a-source--available-orange"></a>
  <a href="https://windiag.dougllascda.workers.dev/"><img alt="Site" src="https://img.shields.io/badge/site-windiag-18181b"></a>
  <a href="https://dougllascda.github.io/WinDiag/"><img alt="Documentação" src="https://img.shields.io/badge/docs-online-1f6feb"></a>
</p>

<p align="center">
  Site: <a href="https://windiag.dougllascda.workers.dev/">windiag.dougllascda.workers.dev</a> ·
  Docs: <a href="https://dougllascda.github.io/WinDiag/">dougllascda.github.io/WinDiag</a>
</p>

<p align="center">
  <img src="../assets/overview-dark.png" alt="Aba Visão geral do WinDiag com medidor de nota e cartões de hardware" width="860">
</p>

<table>
  <tr>
    <td align="center"><img src="../assets/tools.png" alt="Aba Ferramentas" width="420"><br><sub>Ferramentas</sub></td>
    <td align="center"><img src="../assets/optimizations.png" alt="Aba Otimizações" width="420"><br><sub>Otimizações</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="../assets/analysis.png" alt="Análise da plataforma" width="420"><br><sub>Análise da plataforma</sub></td>
    <td align="center"><img src="../assets/sensors.png" alt="Aba Sensores" width="420"><br><sub>Sensores</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="../assets/overview-work.png" alt="Visão geral no perfil Trabalho" width="420"><br><sub>Perfil Trabalho: visão geral</sub></td>
    <td align="center"><img src="../assets/work.png" alt="Aba Trabalho com impressoras e apps de fábrica" width="420"><br><sub>Perfil Trabalho: impressoras e apps de fábrica</sub></td>
  </tr>
  <tr>
    <td align="center" colspan="2"><img src="../assets/overview-light.png" alt="Visão geral, tema claro" width="420"><br><sub>Visão geral, tema claro</sub></td>
  </tr>
</table>

O WinDiag faz a leitura automática ao abrir — CPU, placa-mãe, RAM, GPU, monitores, discos (S.M.A.R.T.), virtualização, antivírus, inicialização e logs de eventos. Cada achado explica **o que significa** e **o que fazer**, apontando direto para o interruptor ou ferramenta correspondente.

## Capacidades

- **Inventário e telemetria ao vivo:** coleta paralela no estilo CPU-Z/GPU-Z com leituras a 1 Hz (clock por thread, carga, RAM, clocks da GPU, link PCIe) e sensores via HWiNFO/LibreHardwareMonitor (atual/mín./máx./média, alertas de temperatura/ventoinha/VRM/disco e margem estimada de fonte).
- **Análise da plataforma e diagnóstico:** separa gargalos medidos de suposições não verificadas, com contadores OK/INFO/AVISO/ATENÇÃO, orientação de upgrade de RAM e plano de ação priorizado com indicadores de confiança e risco.
- **Perfis de uso (`Jogos | Trabalho`):**
  - *Jogos:* ranking de gargalos, **Sessão de jogo** para encerrar apps pesados selecionados e captura ao vivo (CPU, GPU, DPC, disco, paginação, RAM e percentis P50/P95/P99).
  - *Trabalho:* impressoras e spooler, remoção de apps de fábrica (somente pelo desinstalador oficial interativo), bateria/energia de notebook, Windows Update, tempo de boot e captura de lentidão de 5/10 min com marcações (`Travou agora` / `-5 s`), janelas de ±15 s e comparação Antes/Depois. As abas de jogos ficam ocultas.
- **Estabilidade e triagem de hardware:** linha do tempo de BSOD/travamentos por ciclo de boot (decodificação de `0x000001CA`, atalho seguro para a pasta de dumps sem ler o conteúdo), série histórica de realocação S.M.A.R.T. e diagnóstico de USB Código 43 / disco de 0 bytes (sem sugerir formatação).
- **Otimizações reversíveis:** um interruptor por item; salva snapshot do estado anterior em `%ProgramData%\WinDiagMaint\snapshots\` antes de aplicar, permite desfazer item a item ou restaurar o snapshot inteiro e trava ajustes feitos fora do app (ex.: AtlasOS). Itens de risco alto exigem digitar `CONFIRMO`.
- **Ferramentas de reparo e auditoria segura:** impressão, rede, limpeza e reparo do sistema com comandos fixos exibidos antes de confirmar, saída ao vivo, botão Cancelar e oferta de ponto de restauração em ações de risco não baixo. Inclui auditoria de persistência somente leitura (inicialização, tarefas, serviços de terceiros/órfãos, processos ocultos via Authenticode offline, assinaturas WMI e apps redundantes) com limpeza protegida em 3 níveis e prévia Simples/Detalhada.
- **Relatórios e contrato Business (`B01`):** exportação HTML/TXT autocontida com usuário e seriais mascarados, mais **Resumo empresarial JSON** por contrato `net8.0` com allowlist estrita, prévia modal e zero dados pessoais ou brutos.
- **UX, temas e atualizações:** temas neutros Claro/Escuro **Carbon & Alabaster** (contraste testado WCAG 2.1), modos Simples/Detalhado, localização PT-BR/EN, retenção configurável de sessões (`10/30/60/100`) e botão de limpar sessões em Configurações, além de autoatualização com verificação SHA-256 na frequência escolhida (inclusive Manualmente).

## Download

Baixe a versão mais recente em [Releases](https://github.com/dougllascda/WinDiag/releases/latest):

| Arquivo | Notas |
|---|---|
| `WinDiag-Setup-<versão>.exe` (**recomendado**) | Instalador: Menu Iniciar, atalho opcional na Área de Trabalho e desinstalação padrão |
| `WinDiag-Portable-<versão>.exe` | Arquivo único portátil (runtime embutido) |
| `WinDiag-<versão>-fx.exe` | Download leve; exige [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) |

Verifique a integridade (`SHA256SUMS.txt`) e a procedência do build ([`docs/SIGNING.md`](../SIGNING.md), em inglês):

```powershell
Get-FileHash .\WinDiag-Setup-<versão>.exe -Algorithm SHA256
gh attestation verify .\WinDiag-Setup-<versão>.exe --repo dougllascda/WinDiag
```

## WinDiag Free vs WinDiag Business

| Aspecto | WinDiag Free (este repositório) | WinDiag Business (comercial) |
|---|---|---|
| Escopo | Um PC por vez, app desktop interativo | Gestão multiunidade / frota |
| Operação | 100% offline, zero telemetria | Painel central com envio HTTPS agendado |
| Coletor e segurança | Execução local sob demanda | Agente de privilégio mínimo, DPAPI e TLS |
| Governança | Relatórios locais, retenção de sessões, auditoria | Motor de alertas, RBAC, trilha de auditoria |
| Relatórios | HTML / TXT / JSON por allowlist (`B01`) | Relatórios de frota em PDF e Excel |

O WinDiag Business é uma edição comercial separada; este repositório permanece como o aplicativo desktop Free independente, sem telemetria nem dependência de nuvem. Saiba mais em [windiag.dougllascda.workers.dev](https://windiag.dougllascda.workers.dev/).

## Visão geral das ferramentas

Os comandos são fixos no código — o WinDiag nunca grava arquivos `.bat`, baixa executáveis de terceiros ou gera scripts, e nunca reinicia o PC.

| Categoria | Ferramentas | Admin | Reinício |
|---|---|---|---|
| Impressão | Destravar fila, reiniciar spooler / página de teste | Sim / Não | Não |
| Rede | Teste de rede (gateway, 1.1.1.1, 8.8.8.8, DNS), limpar DNS, renovar IP, sincronizar hora | Não / Sim | Não |
| Rede | Redefinir pilha de rede (`winsock` / `int ip`; lista IPs fixos para confirmar) | Sim | Sim |
| Limpeza | Limpeza de disco (temp >24 h, caches WU/DO, miniaturas, WER, lixeira), cache de shaders | Parcial / Não | Não |
| Reparo | SFC, DISM, CHKDSK (`/scan`), redefinir Windows Update, ponto de restauração | Sim | Não |
| Reparo | Reiniciar Explorer, Diagnóstico de Memória do Windows | Não | Não |
| Relatórios e atalhos | Relatório de bateria, Gerenciador de Dispositivos, impressoras, apps, WU, Discos, Confiabilidade | Não | Não |

*Auditoria e limpeza segura:* nível 1 grava snapshot reversível; nível 2 exporta backups `.reg`/`.xml` antes de remover serviços ou tarefas órfãos; nível 3 delega aplicativos ao desinstalador oficial interativo. Detalhes em [`docs/modules/tools.md`](../modules/tools.md) (em inglês).

## Segurança e privacidade

- **Somente leitura por padrão:** coleta via WMI/CIM, registro, contadores de desempenho, `nvidia-smi --query`, `powercfg /query`, `bcdedit /enum`, `fltmc filters`, `fsutil behavior query` e logs de eventos.
- **Escritas controladas:** otimizações só alteram configurações após confirmação, registram histórico em `%ProgramData%\WinDiagMaint\changes.log` e mantêm snapshots reversíveis. Ferramentas gravam log em `tools-history.json` e oferecem ponto de restauração antes de comandos de risco não baixo.
- **Superfície de rede mínima:** restrita à consulta da release oficial no GitHub (configurável, pode ser Manualmente), ao download após clique em **Atualizar agora** (validado via `SHA256SUMS.txt`) e às ferramentas de rede / DISM acionadas por você.
- **Outras proteções:** ajustes e limpezas por usuário ficam desativados quando aberto sob outra conta de administrador; sem ofuscação, empacotadores ou geração de código em runtime; executáveis ainda sem assinatura de código (aviso do SmartScreen esperado até a ativação). Veja [SECURITY.pt-BR.md](SECURITY.pt-BR.md).

## Referência rápida da CLI

`app\WinDiag.Cli` oferece inspeção sem interface, simulações (dry-run) e validação de contrato:

```text
--dump                    Inventário completo e achados
--live                    Telemetria ao vivo a 1 Hz
--replay-session <path>   Reproduz uma sessão de captura salva
--fixes                   Lista otimizações e estado atual
--dry-enable <id>         Simula ativar uma otimização
--dry-disable <id>        Simula desativar uma otimização
--tools                   Lista ferramentas de reparo disponíveis
--dry-tool <id>           Exibe os comandos exatos sem executar
--audit                   Executa auditoria de persistência somente leitura
--dry-cleanup             Prévia do plano de limpeza segura em 3 níveis
--business-json           Emite JSON B01 por allowlist
--validate-business-json  Valida um JSON B01 contra o contrato
--check-update            Consulta a versão mais recente nas releases oficiais
--download-update         Baixa e valida SHA-256 sem instalar
```

## Compilar do código-fonte

Exige [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). A compilação é permitida apenas para avaliação e contribuições (veja [LICENSE](../../LICENSE)); binários gerados não podem ser redistribuídos.

```powershell
dotnet build app\WinDiag.sln -c Release
dotnet test app\WinDiag.sln -c Release
pwsh -File tools\publish.ps1 -Scan   # gera dist\ e varre com Kaspersky se instalado
```

Estrutura: `WinDiag.Core` (coletores, regras, otimizações, relatórios), `WinDiag.App` (interface WPF), `WinDiag.Business.Contracts` (contrato B01 `net8.0`), `WinDiag.Cli` (CLI headless), `WinDiag.Tests` (xUnit). Veja [`docs/ARCHITECTURE.md`](../ARCHITECTURE.md) (em inglês).

## Perguntas frequentes

- **Aviso do SmartScreen:** os executáveis não são assinados; clique em *Mais informações > Executar assim mesmo* após validar `SHA256SUMS.txt` e `gh attestation verify`.
- **Por que pede administrador?** S.M.A.R.T., BCD, minifiltros, otimizações e a maioria das ferramentas exigem elevação; sem ela, o app abre marcando leituras afetadas como parciais.
- **Temperatura da CPU ausente:** o Windows não expõe driver de temperatura do núcleo por padrão. Ative *Shared Memory Support* no HWiNFO ou instale o PawnIO pelo site oficial para o LibreHardwareMonitor (o WinDiag não inclui nem baixa esse driver).
- **Fonte não detectada:** a maioria das fontes não é legível via software (exceto Corsair/NZXT digitais via USB). Informe a potência em **Configurações**.
- **Falso positivo de antivírus:** executável sem assinatura que aplica ajustes/comandos pode acionar heurística; abra uma issue com o nome da detecção e a versão.
- **Tempo de quadro / driver de DPC:** fora de escopo; use PresentMon/CapFrameX e LatencyMon.

## Suporte, contato e contribuições

- Site e consultas comerciais (Business): [windiag.dougllascda.workers.dev](https://windiag.dougllascda.workers.dev/) · `dougllasdca@gmail.com`
- Issues e PRs (PT-BR/EN): PRs exigem o CLA descrito em [CONTRIBUTING.pt-BR.md](CONTRIBUTING.pt-BR.md) ([versão em inglês](../../.github/CONTRIBUTING.md)). Segurança: [SECURITY.pt-BR.md](SECURITY.pt-BR.md).

## Licença

Código visível (*source-available*), não é código aberto. As versões oficiais são gratuitas para uso em computadores próprios ou que você esteja autorizado a administrar (incluindo suporte técnico a terceiros), desde que não redistribua, revenda nem cobre pelo software em si. Copiar, modificar, redistribuir ou vender código/binários exige autorização por escrito. © 2026 dougllascda. Veja [LICENSE](../../LICENSE) ([tradução informativa](LICENSE.pt-BR.md)) e [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md).
