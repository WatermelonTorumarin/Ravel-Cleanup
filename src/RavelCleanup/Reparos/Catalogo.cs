using System.Management;
using System.ServiceProcess;
using System.Text.Json;
using RavelCleanup.Coleta;
using RavelCleanup.Nucleo;
using Microsoft.Win32;
namespace RavelCleanup.Reparos;

/// <summary>Automatico: seguro, roda no "faz uma geral". Confirmar: demora, interrompe algo ou muda configuração. Avancado: mexe com drivers, kernel ou disco; exige ponto de restauração.</summary>
public enum Nivel { Automatico, Confirmar, Avancado }
public record Saida(bool Sucesso, string Mensagem, bool PrecisaReiniciar = false, object? Dados = null);
public record Contexto(bool Simular, IProgresso P, CancellationToken Ct, Dictionary<string, JsonElement> Parametros)
{
    public string[] Lista(string n) => Parametros.TryGetValue(n, out var e) && e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : "").Where(x => x != "").ToArray() : [];
}
public record Reparo(string Id, Nivel Nivel, string Titulo, string Descricao, string Impacto, string Duracao, Func<Contexto, Task<Saida>> Executar);

public static class Catalogo
{
    static async Task<Saida> Cmd(Contexto c, string ok, string exe, string[] args, int minutos = 5, bool reiniciar = false, bool utf16 = false, int[]? codigosOk = null, bool pctReal = false)
    {
        if (c.Simular) return new(true, $"Simulação: executaria {exe} {string.Join(' ', args)}");
        var (cod, txt) = await Processo.Rodar(exe, args, c.Ct, c.P, v => c.P.Etapa($"{exe}: {v:0}%", pctReal ? Math.Min(v, 100) : null), TimeSpan.FromMinutes(minutos), utf16);
        bool bom = cod == 0 || cod == 3010 || (codigosOk?.Contains(cod) ?? false);
        return new(bom, bom ? ok : $"{exe} terminou com código {cod}. {Fim(txt)}", bom && (reiniciar || cod == 3010), new { codigo = cod, saida = Fim(txt) });
    }
    static string Fim(string s) => s.Length > 1500 ? s[^1500..] : s;

    public static readonly IReadOnlyList<Reparo> Todos =
    [
        new("limpar-temporarios", Nivel.Automatico, "Limpar arquivos temporários", "Apaga temporários com mais de 3 dias, relatórios de erro antigos e cache de otimização de entrega. Não toca em Lixeira, Downloads ou documentos.", "Nenhum", "até 2 min", LimparTemporarios),
        new("servicos-essenciais", Nivel.Automatico, "Iniciar serviços essenciais parados", "Inicia serviços do Windows que deveriam estar rodando.", "Nenhum", "até 30 s", IniciarServicos),
        new("dns-limpar", Nivel.Automatico, "Limpar cache de DNS", "Resolve sites que não abrem por endereço antigo.", "Nenhum", "segundos", c => Cmd(c, "Cache de DNS limpo.", "ipconfig.exe", ["/flushdns"])),
        new("trim", Nivel.Automatico, "Otimizar SSD (TRIM)", "Envia TRIM ao disco do Windows, se for SSD.", "Nenhum", "até 2 min", Trim),
        new("horario", Nivel.Automatico, "Sincronizar o relógio", "Relógio errado causa falhas de login e de certificado.", "Nenhum", "segundos", Horario),

        new("sfc", Nivel.Confirmar, "Reparar arquivos do sistema (SFC)", "Verifica e restaura arquivos protegidos do Windows.", "Lentidão durante a execução", "5 a 20 min", c => Cmd(c, "SFC concluído. Veja o resultado na saída.", "sfc.exe", ["/scannow"], 60, utf16: true, pctReal: true)),
        new("dism", Nivel.Confirmar, "Reparar a imagem do Windows (DISM)", "Corrige a base usada pelo SFC. Pode baixar arquivos da Microsoft.", "Usa internet; lentidão", "5 a 30 min", c => Cmd(c, "Imagem do Windows verificada e reparada.", "dism.exe", ["/Online", "/Cleanup-Image", "/RestoreHealth", "/NoRestart"], 90, pctReal: true)),
        new("componentes-limpar", Nivel.Confirmar, "Remover componentes antigos do Windows", "Libera espaço de atualizações substituídas.", "Lentidão durante a execução", "5 a 20 min", c => Cmd(c, "Componentes antigos removidos.", "dism.exe", ["/Online", "/Cleanup-Image", "/StartComponentCleanup", "/NoRestart"], 60, pctReal: true)),
        new("windows-update-redefinir", Nivel.Confirmar, "Redefinir o Windows Update", "Para os serviços, renomeia as pastas de cache e reinicia. O histórico exibido de atualizações recomeça.", "Atualizações em andamento recomeçam", "até 2 min", RedefinirUpdate),
        new("fila-impressao", Nivel.Confirmar, "Limpar a fila de impressão", "Apaga trabalhos presos e reinicia o spooler.", "Cancela impressões pendentes", "segundos", LimparFila),
        new("inicializacao-desativar", Nivel.Confirmar, "Desativar programas na inicialização", "Desliga os itens escolhidos, como no Gerenciador de Tarefas. Reversível. Parâmetro: itens.", "Os programas não abrem mais sozinhos", "segundos", c => Inicializar(c, false)),
        new("inicializacao-reativar", Nivel.Confirmar, "Reativar programas na inicialização", "Desfaz a desativação. Parâmetro: itens.", "Nenhum", "segundos", c => Inicializar(c, true)),
        new("plano-energia-equilibrado", Nivel.Confirmar, "Usar o plano de energia Equilibrado", "Remove limite de desempenho causado por plano de economia.", "Pode gastar mais bateria", "segundos", c => Cmd(c, "Plano Equilibrado ativado.", "powercfg.exe", ["/setactive", "381b4222-f694-41f0-9685-ff5bb260df2e"])),
        new("inicializacao-rapida-desligar", Nivel.Confirmar, "Desativar a Inicialização Rápida", "Faz o Desligar encerrar o Windows por completo.", "O computador liga um pouco mais devagar", "segundos", RapidaOff),
        new("memoria-diagnostico-agendar", Nivel.Confirmar, "Agendar teste completo de memória", "Diagnóstico de Memória do Windows no próximo reinício.", "Computador indisponível durante o teste", "10 a 40 min no reinício", c => Cmd(c, "Teste agendado para o próximo reinício.", "bcdedit.exe", ["/bootsequence", "{memdiag}"], reiniciar: true)),
        new("chkdsk-verificar", Nivel.Confirmar, "Verificar o disco do Windows (sem reiniciar)", "Procura erros no sistema de arquivos com o Windows aberto.", "Lentidão durante a execução", "2 a 20 min", c => Cmd(c, "Verificação concluída.", "chkdsk.exe", [Ambiente.DiscoSistema.TrimEnd('\\'), "/scan"], 60)),

        new("rede-redefinir", Nivel.Avancado, "Redefinir a rede (Winsock e TCP/IP)", "Restaura a pilha de rede. IP fixo e ajustes manuais podem se perder: anote antes.", "Pode derrubar a rede e apagar IP fixo", "segundos + reinício", async c =>
        {
            var a = await Cmd(c, "", "netsh.exe", ["winsock", "reset"]); var b = await Cmd(c, "", "netsh.exe", ["int", "ip", "reset"], codigosOk: [1]);
            return c.Simular ? new(true, "Simulação: executaria netsh winsock reset e netsh int ip reset") : new(a.Sucesso && b.Sucesso, a.Sucesso && b.Sucesso ? "Rede redefinida." : a.Mensagem + " " + b.Mensagem, true);
        }),
        new("chkdsk-agendar", Nivel.Avancado, "Reparar o disco no próximo reinício", "Marca o volume do Windows para reparo antes de iniciar. Com S.M.A.R.T. ruim, faça backup primeiro.", "Computador indisponível durante o reparo", "5 min a horas no reinício", c => Cmd(c, "Reparo agendado para o próximo reinício.", "fsutil.exe", ["dirty", "set", Ambiente.DiscoSistema.TrimEnd('\\')], reiniciar: true)),
        new("dispositivos-redetectar", Nivel.Avancado, "Redetectar e reiniciar dispositivos com erro", "Reinicia no kernel os dispositivos com código de erro e procura hardware de novo.", "O dispositivo some por alguns segundos", "até 1 min", Dispositivos),
        new("drivers-windows-update", Nivel.Avancado, "Instalar drivers pelo Windows Update", "Instala drivers da Microsoft somente para dispositivos que estão com erro. Os que funcionam não são trocados.", "Tela pode piscar, rede pode cair; reversível pelo ponto de restauração", "2 a 20 min", Drivers),
        new("wmi-reparar", Nivel.Avancado, "Reparar o repositório WMI", "Corrige o WMI quando inventário e monitoramento falham. Só age se houver inconsistência.", "Nenhum se estiver íntegro", "até 1 min", async c =>
        {
            if (c.Simular) return new(true, "Simulação: executaria winmgmt /verifyrepository e, se preciso, /salvagerepository");
            var wm = Path.Combine(Ambiente.Sistema32, "wbem", "winmgmt.exe"); var v = await Cmd(c, "Repositório WMI íntegro.", wm, ["/verifyrepository"]);
            return v.Sucesso ? v : await Cmd(c, "Repositório WMI reparado.", wm, ["/salvagerepository"]);
        }),
    ];

    static async Task<Saida> LimparTemporarios(Contexto c)
    {
        var alvos = new List<string> { Path.Combine(Ambiente.PastaWindows, "Temp"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER\ReportArchive"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER\ReportQueue"), Path.Combine(Ambiente.PastaWindows, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") };
        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
            foreach (var sid in (k?.GetSubKeyNames() ?? []).Where(s => s.StartsWith("S-1-5-21") || s.StartsWith("S-1-12-1")))
            { using var s = k!.OpenSubKey(sid); if (s?.GetValue("ProfileImagePath") is string d) alvos.Add(Path.Combine(Environment.ExpandEnvironmentVariables(d), @"AppData\Local\Temp")); }
        // Não atravessa links: um usuário comum poderia apontar o Temp para uma pasta do sistema.
        var op = new System.IO.EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var corte = DateTime.UtcNow.AddDays(-3); long bytes = 0; int n = 0, presos = 0; var porPasta = new List<object>();
        await Task.Run(() =>
        {
            int i = 0;
            foreach (var a in alvos)
            {
                c.P.Etapa("Limpando " + a, 90.0 * i++ / alvos.Count); if (!Directory.Exists(a) || TemLink(a)) continue; long ini = bytes;
                foreach (var f in new DirectoryInfo(a).EnumerateFiles("*", op))
                {
                    c.Ct.ThrowIfCancellationRequested();
                    try { if (f.LastWriteTimeUtc > corte || f.CreationTimeUtc > corte) continue; var t = f.Length; if (!c.Simular) { if (TemLink(f.DirectoryName!)) continue; if (f.IsReadOnly) f.IsReadOnly = false; f.Delete(); } bytes += t; n++; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { presos++; }
                }
                porPasta.Add(new { pasta = a, mb = (bytes - ini) >> 20 });
            }
        }, c.Ct);
        return new(true, $"{(c.Simular ? "Simulação: liberaria" : "Liberados")} {bytes / 1048576.0:N0} MB em {n} arquivos ({presos} em uso, mantidos).", false, porPasta);
    }
    static bool TemLink(string pasta) { for (var d = new DirectoryInfo(pasta); d?.Parent != null; d = d.Parent) if (d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true; return false; }

    static async Task<Saida> IniciarServicos(Contexto c)
    {
        var par = SaudeWindows.EssenciaisParados(); if (par.Count == 0) return new(true, "Todos os serviços essenciais já estão rodando.");
        if (c.Simular) return new(true, "Simulação: iniciaria " + string.Join(", ", par));
        var falhas = new List<string>();
        foreach (var n in par) try { c.P.Etapa("Iniciando " + n); using var s = new ServiceController(n); s.Start(); await Task.Run(() => s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15)), c.Ct); } catch (Exception e) when (e is InvalidOperationException or System.ServiceProcess.TimeoutException) { falhas.Add($"{n} ({e.InnerException?.Message ?? e.Message})"); }
        return new(falhas.Count == 0, falhas.Count == 0 ? "Iniciados: " + string.Join(", ", par) : "Não iniciaram: " + string.Join("; ", falhas));
    }
    static async Task<Saida> Trim(Contexto c)
    {
        var letra = Ambiente.DiscoSistema.TrimEnd('\\');
        // Confere pelo número do disco que hospeda o volume do Windows, para não mandar TRIM a um HD.
        var part = Wmi.Consultar($"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter='{letra[0]}'", @"root\Microsoft\Windows\Storage").FirstOrDefault()?.Num("DiskNumber");
        var tipo = part == null ? null : Wmi.Consultar($"SELECT MediaType FROM MSFT_PhysicalDisk WHERE DeviceId='{part}'", @"root\Microsoft\Windows\Storage").FirstOrDefault()?.Num("MediaType");
        return tipo == 4 ? await Cmd(c, "TRIM concluído.", "defrag.exe", [letra, "/L"], 10) : new(true, "Ignorado: o disco do Windows não foi identificado como SSD.");
    }
    static async Task<Saida> Horario(Contexto c)
    {
        if (c.Simular) return new(true, "Simulação: executaria w32tm /resync");
        try { using var s = new ServiceController("W32Time"); if (s.Status == ServiceControllerStatus.Stopped) { s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10)); } } catch (Exception e) when (e is InvalidOperationException or System.ServiceProcess.TimeoutException) { return new(false, "Serviço de horário não iniciou: " + e.Message); }
        return await Cmd(c, "Relógio sincronizado.", "w32tm.exe", ["/resync"], 1);
    }
    static async Task ComServicosParados(string[] nomes, Contexto c, Func<Task> corpo)
    {
        var religar = new List<string>();
        try
        {
            foreach (var n in nomes) try { using var s = new ServiceController(n); if (s.Status != ServiceControllerStatus.Stopped) { c.P.Etapa("Parando " + n); religar.Add(n); s.Stop(); await Task.Run(() => s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(40))); } } catch (InvalidOperationException e) when (e.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 or 1062 }) { }
            await corpo();
        }
        finally { foreach (var n in Enumerable.Reverse(religar)) try { using var s = new ServiceController(n); s.Refresh(); if (s.Status == ServiceControllerStatus.Stopped) s.Start(); } catch (InvalidOperationException) { c.P.Detalhe("Não religou: " + n); } }
    }
    static async Task<Saida> RedefinirUpdate(Contexto c)
    {
        if (c.Simular) return new(true, "Simulação: pararia wuauserv, bits e cryptsvc e renomearia SoftwareDistribution e catroot2");
        if (SaudeWindows.MotivosReinicio().Count > 0) return new(false, "Há atualização esperando reinício. Reinicie antes de redefinir.", true);
        await ComServicosParados(["wuauserv", "bits", "UsoSvc", "cryptsvc"], c, () =>
        {
            foreach (var d in new[] { Path.Combine(Ambiente.PastaWindows, "SoftwareDistribution"), Path.Combine(Ambiente.Sistema32, "catroot2") })
            { if (!Directory.Exists(d)) continue; var v = d + ".ravel-antigo"; if (Directory.Exists(v)) Directory.Delete(v, true); Directory.Move(d, v); }
            return Task.CompletedTask;
        });
        return new(true, "Windows Update redefinido. As pastas antigas ficaram com o sufixo .ravel-antigo.");
    }
    static async Task<Saida> LimparFila(Contexto c)
    {
        var d = Path.Combine(Ambiente.Sistema32, @"spool\PRINTERS"); var q = Directory.Exists(d) ? Directory.GetFiles(d) : [];
        if (c.Simular) return new(true, $"Simulação: apagaria {Texto.N(q.Length, "arquivo", "arquivos")} da fila");
        await ComServicosParados(["Spooler"], c, () => { foreach (var f in Directory.GetFiles(d)) File.Delete(f); return Task.CompletedTask; });
        return new(true, $"Fila limpa ({Texto.N(q.Length, "arquivo", "arquivos")}).");
    }
    static Task<Saida> Inicializar(Contexto c, bool ativo)
    {
        var ids = c.Lista("itens"); if (ids.Length == 0) return Task.FromResult(new Saida(false, "Nenhum programa foi escolhido."));
        // Confere todos antes de mexer no primeiro, inclusive na simulação.
        var existem = Inicializacao.Listar().Select(x => x.Id).ToHashSet(); var faltam = ids.Where(i => !existem.Contains(i)).ToList();
        if (faltam.Count > 0) return Task.FromResult(new Saida(false, "Não está mais na inicialização: " + string.Join(", ", faltam.Select(i => i[(i.IndexOf('|') + 1)..])) + ". Verifique o Windows de novo."));
        if (!c.Simular) foreach (var i in ids) Inicializacao.Definir(i, ativo);
        return Task.FromResult(new Saida(true, (c.Simular ? "Simulação: mudaria " : "Feito: ") + Texto.N(ids.Length, "programa", "programas") + (c.Simular ? "." : ativo ? (ids.Length == 1 ? " reativado." : " reativados.") : ids.Length == 1 ? " desativado." : " desativados.")));
    }
    static Task<Saida> RapidaOff(Contexto c)
    {
        if (!c.Simular) Registry.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, RegistryValueKind.DWord);
        return Task.FromResult(new Saida(true, c.Simular ? "Simulação: gravaria HiberbootEnabled=0" : "Inicialização Rápida desativada."));
    }
    static async Task<Saida> Dispositivos(Contexto c)
    {
        var l = Wmi.Consultar("SELECT Name,DeviceID,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode<>0").Where(d => d.Num("ConfigManagerErrorCode") is not (22 or 45)).ToList();
        if (c.Simular) return new(true, $"Simulação: reiniciaria {Texto.N(l.Count, "dispositivo", "dispositivos")} e procuraria hardware novo");
        // /restart-device só existe a partir do Windows 10 2004; em versões antigas a redetecção ainda roda.
        foreach (var d in l) { c.P.Etapa("Reiniciando " + (d.Texto("Name") ?? d.Texto("DeviceID"))); await Cmd(c, "", "pnputil.exe", ["/restart-device", d.Texto("DeviceID")!], 1); }
        await Cmd(c, "", "pnputil.exe", ["/scan-devices"], 2); await Task.Delay(3000, c.Ct);
        var resto = Wmi.Consultar("SELECT DeviceID,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode<>0").Count(d => d.Num("ConfigManagerErrorCode") is not (22 or 45));
        return new(resto == 0, $"{Texto.N(l.Count, "dispositivo", "dispositivos")} com erro antes, {resto} depois.");
    }
    static Task<Saida> Drivers(Contexto c) => Task.Run(() =>
    {
        // O Windows Update costuma oferecer dezenas de drivers opcionais, muitos mais antigos que os instalados: só interessam os de dispositivos com erro.
        var hw = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in Wmi.Consultar("SELECT HardwareID,CompatibleID,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode<>0")) if (d.Num("ConfigManagerErrorCode") is not (22 or 45)) foreach (var x in ((d["HardwareID"] as string[]) ?? []).Concat((d["CompatibleID"] as string[]) ?? [])) hw.Add(x);
        if (hw.Count == 0) return new Saida(true, "Nenhum dispositivo com erro de driver; nada a instalar.");
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", true)!)!;
        c.P.Etapa("Procurando drivers no Windows Update", 10); dynamic res = s.CreateUpdateSearcher().Search("IsInstalled=0 and Type='Driver' and IsHidden=0"); dynamic lista = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl", true)!)!; var nomes = new List<string>();
        for (int i = 0; i < (int)res.Updates.Count; i++) { dynamic u = res.Updates.Item(i); if (hw.Contains((string)u.DriverHardwareID)) { lista.Add(u); nomes.Add((string)u.Title); } }
        int n = nomes.Count;
        if (n == 0) return new Saida(true, "O Windows Update não tem driver para os dispositivos com erro; procure no site do fabricante."); if (c.Simular) return new Saida(true, $"Simulação: instalaria {Texto.N(n, "driver", "drivers")}", false, nomes);
        c.Ct.ThrowIfCancellationRequested(); for (int i = 0; i < n; i++) if (!lista.Item(i).EulaAccepted) lista.Item(i).AcceptEula();
        c.P.Etapa($"Baixando {Texto.N(n, "driver", "drivers")}", 30); dynamic dl = s.CreateUpdateDownloader(); dl.Updates = lista; dl.Download();
        c.Ct.ThrowIfCancellationRequested(); c.P.Etapa("Instalando (não desligue)", 60); dynamic ins = s.CreateUpdateInstaller(); ins.Updates = lista; dynamic rr = ins.Install(); int cod = (int)rr.ResultCode;
        return new Saida(cod is 2 or 3, cod == 2 ? Texto.N(n, "driver instalado", "drivers instalados") + "." : cod == 3 ? "Instalado em parte; confira a lista." : $"Falhou (resultado {cod}).", (bool)rr.RebootRequired, nomes);
    }, c.Ct);

    public static (bool Ok, string Msg) PontoDeRestauracao()
    {
        try
        {
            using var cl = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null); using var e = cl.GetMethodParameters("CreateRestorePoint");
            e["Description"] = "Ravel-Cleanup - antes dos reparos"; e["RestorePointType"] = 12; e["EventType"] = 100;
            var antes = Ultimo(); using var o = cl.InvokeMethod("CreateRestorePoint", e, new InvokeMethodOptions { Timeout = TimeSpan.FromMinutes(3) }); var cod = Convert.ToInt32(o["ReturnValue"]);
            if (cod != 0) return (false, "O Windows recusou o ponto de restauração (código " + cod + "); a Proteção do Sistema pode estar desligada.");
            // O Windows devolve sucesso sem criar nada se já houver um ponto nas últimas 24 h.
            return Ultimo() is { } d && (d != antes || d.Quando > DateTime.Now.AddDays(-1)) ? (true, d != antes ? "Ponto de restauração criado." : $"Já existe ponto de restauração de {d.Quando:dd/MM HH:mm}.") : (false, "O ponto de restauração não apareceu na lista do Windows.");
        }
        catch (Exception e) { return (false, "Ponto de restauração não criado: " + e.Message.Trim()); }
    }
    record Ponto(double Seq, DateTime Quando);
    static Ponto? Ultimo() => Wmi.Consultar("SELECT SequenceNumber,CreationTime FROM SystemRestore", @"root\default").Select(x => new Ponto(x.Num("SequenceNumber") ?? 0, x.Data("CreationTime") ?? DateTime.MinValue)).OrderByDescending(x => x.Seq).FirstOrDefault();
}
