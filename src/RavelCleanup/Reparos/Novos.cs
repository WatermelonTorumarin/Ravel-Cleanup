using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using RavelCleanup.Coleta;
using RavelCleanup.Nucleo;
using Microsoft.Win32;
namespace RavelCleanup.Reparos;

/// <summary>Reparos do solucionador de problemas (0.4.0).</summary>
public static partial class Catalogo
{
    /// <summary>Divide a barra entre as etapas de um reparo que chama mais de uma ferramenta.</summary>
    sealed class Trecho(IProgresso pai, double b, double f) : IProgresso { public void Etapa(string s, double? p = null) => pai.Etapa(s, p is { } x ? b + f * x / 100 : null); public void Detalhe(string l) => pai.Detalhe(l); }
    static string Letra(string s) => s.Trim().ToUpperInvariant() is { Length: >= 2 } x && char.IsAsciiLetter(x[0]) && x[1] == ':' ? x[..2] : "";
    static string Sistema => Ambiente.DiscoSistema[..2].ToUpperInvariant();
    static string VolumeDoApp => (Path.GetPathRoot(Ambiente.Raiz) ?? "").TrimEnd('\\').ToUpperInvariant();

    /// <summary>Volume do reparo de disco: o do problema, o escolhido na lista ou o do Windows.</summary>
    public static string VolumeDe(string id, Contexto c) => id == "chkdsk-agendar" ? Sistema : Letra(c.Achado?.Alvo ?? c.Lista("itens").FirstOrDefault() ?? "") is { Length: 2 } v ? v : id == "disco-reparar" ? "" : Sistema;
    /// <summary>Só volumes de discos de verdade: unidades virtuais, como a do Google Drive, não aceitam chkdsk.</summary>
    static HashSet<string> LetrasFisicas() => Wmi.Consultar("SELECT DriveLetter FROM MSFT_Partition", @"root\Microsoft\Windows\Storage").Select(x => x["DriveLetter"] switch { char c => c, { } o => (char)Convert.ToUInt16(o), _ => '\0' }).Where(char.IsAsciiLetter).Select(c => char.ToUpperInvariant(c) + ":").ToHashSet();
    public static List<(string Letra, string Nome, double GB)> OutrosVolumes()
    {
        var fisicas = LetrasFisicas(); return Wmi.Consultar("SELECT DeviceID,VolumeName,FileSystem,Size FROM Win32_LogicalDisk WHERE DriveType=3 OR DriveType=2").Where(v => v.Texto("FileSystem") is "NTFS" or "exFAT" or "FAT32" && Letra(v.Texto("DeviceID") ?? "") is { Length: 2 } l && l != Sistema && l != VolumeDoApp && fisicas.Contains(l)).Select(v => (Letra(v.Texto("DeviceID")!), v.Texto("VolumeName") ?? "Sem nome", Math.Round((v.Num("Size") ?? 0) / 1e9))).ToList();
    }

    static double LivreGB() => new DriveInfo(Ambiente.DiscoSistema).AvailableFreeSpace / 1e9;
    static string Ganho(double antes) => $"Agora há {LivreGB():0.#} GB livres; antes, {antes:0.#} GB.";

    static async Task<Saida> WindowsOld(Contexto c)
    {
        var d = Path.Combine(Ambiente.DiscoSistema, "Windows.old"); if (!Directory.Exists(d)) return new(true, "Não há instalação anterior do Windows neste disco.", Fez: false);
        if (c.Simular) return new(true, "Simulação: apagaria " + d + " pela Limpeza de Disco do Windows");
        // A Limpeza de Disco cuida das permissões e dos atalhos que apontam para fora da pasta; apagar à mão poderia alcançar os perfis atuais.
        const string caixa = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Previous Installations", nome = "StateFlags0731"; var antes = LivreGB();
        using var k = Registry.LocalMachine.OpenSubKey(caixa, true); if (k == null) return new(false, "Este Windows não oferece a remoção da instalação anterior.");
        k.SetValue(nome, 2, RegistryValueKind.DWord);
        try { c.P.Etapa("Removendo a instalação anterior (abre a janela da Limpeza de Disco)"); var r = await Cmd(c, "", "cleanmgr.exe", ["/sagerun:731"], 30); if (Directory.Exists(d) && Directory.EnumerateFileSystemEntries(d).Any()) return new(false, "Sobrou parte da instalação anterior. " + (r.Sucesso ? "Reinicie e tente de novo." : r.Mensagem)); }
        finally { k.DeleteValue(nome, false); }
        return new(true, "Instalação anterior apagada. " + Ganho(antes));
    }

    // Em 32 bits o Windows não deixa espaço entre os campos; em 64, deixa.
    [StructLayout(LayoutKind.Sequential, Pack = 8)] struct InfoLixeira { public int Tam; public long Bytes, Itens; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct InfoLixeira32 { public int Tam; public long Bytes, Itens; }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string raiz, ref InfoLixeira i);
    [DllImport("shell32", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] static extern int SHQueryRecycleBin32(string raiz, ref InfoLixeira32 i);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBinW(IntPtr j, string raiz, uint op);
    internal static (int Codigo, long Itens, long Bytes) ConsultarLixeira(string raiz) { if (IntPtr.Size == 4) { var x = new InfoLixeira32 { Tam = Marshal.SizeOf<InfoLixeira32>() }; return (SHQueryRecycleBin32(raiz, ref x), x.Itens, x.Bytes); } var i = new InfoLixeira { Tam = Marshal.SizeOf<InfoLixeira>() }; return (SHQueryRecycleBinW(raiz, ref i), i.Itens, i.Bytes); }
    static Task<Saida> Lixeira(Contexto c)
    {
        var dono = Ambiente.SidUsuarioLogado(); using var eu = WindowsIdentity.GetCurrent();
        if (dono != null && dono != eu.User?.Value) return Task.FromResult(new Saida(false, "O app foi aberto com outra conta. Esvazie a Lixeira na conta de quem usa o computador."));
        var i = ConsultarLixeira(Ambiente.DiscoSistema); if (i.Codigo != 0 || i.Itens == 0) return Task.FromResult(new Saida(true, "A Lixeira já está vazia.", Fez: false));
        var t = $"{Texto.N(i.Itens, "item", "itens")}, {i.Bytes / 1e9:0.##} GB"; if (c.Simular) return Task.FromResult(new Saida(true, "Simulação: apagaria " + t));
        var antes = LivreGB(); int h = SHEmptyRecycleBinW(IntPtr.Zero, Ambiente.DiscoSistema, 7);
        return Task.FromResult(h == 0 ? new Saida(true, $"Lixeira esvaziada ({t}). {Ganho(antes)}") : new Saida(false, $"O Windows não esvaziou a Lixeira (0x{h:X8})."));
    }
    static async Task<Saida> Hibernacao(Contexto c)
    {
        var f = new FileInfo(Path.Combine(Ambiente.DiscoSistema, "hiberfil.sys")); if (!f.Exists) return new(true, "A hibernação já está desligada.", Fez: false);
        var gb = $"{f.Length / 1e9:0.#} GB"; if (c.Simular) return new(true, "Simulação: desligaria a hibernação e liberaria " + gb); var antes = LivreGB();
        var r = await Cmd(c, "", "powercfg.exe", ["/hibernate", "off"]); return r.Sucesso ? new(true, $"Hibernação desligada. {Ganho(antes)} Para religar: powercfg /hibernate on.") : r;
    }
    static async Task<Saida> RepararWindows(Contexto c)
    {
        if (c.Simular) return new(true, "Simulação: executaria DISM /RestoreHealth e depois SFC /scannow");
        c.P.Etapa("Reparando a imagem do Windows"); var a = await Cmd(c with { P = new Trecho(c.P, 0, 60) }, "", "dism.exe", ["/Online", "/Cleanup-Image", "/RestoreHealth", "/NoRestart"], 90, pctReal: true);
        c.P.Etapa("Verificando os arquivos do sistema", 60); var b = await Cmd(c with { P = new Trecho(c.P, 60, 40) }, "", "sfc.exe", ["/scannow"], 60, utf16: true, pctReal: true);
        return new(a.Sucesso && b.Sucesso, a.Sucesso && b.Sucesso ? "DISM e SFC concluídos." : (a.Sucesso ? "" : "DISM: " + a.Mensagem + " ") + (b.Sucesso ? "O SFC terminou." : "SFC: " + b.Mensagem), a.PrecisaReiniciar || b.PrecisaReiniciar, new { dism = a.Dados, sfc = b.Dados });
    }

    /// <summary>Serviços essenciais parados e os que o log do Windows cita como caídos ou travados nos últimos 7 dias.</summary>
    static List<string> ServicosComFalha()
    {
        var nomes = SaudeWindows.EssenciaisParados(); var todos = ServiceController.GetServices();
        try
        {
            using var rd = new EventLogReader(new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Service Control Manager'] and (EventID=7031 or EventID=7034 or EventID=7000 or EventID=7009 or EventID=7011) and TimeCreated[timediff(@SystemTime) <= 604800000]]]") { ReverseDirection = true });
            for (int n = 0; n < 500 && rd.ReadEvent(TimeSpan.FromSeconds(5)) is { } e; n++) using (e)
                foreach (var t in e.Properties.Select(p => Convert.ToString(p.Value))) if (t is { Length: > 1 } && todos.FirstOrDefault(s => s.DisplayName == t || s.ServiceName == t) is { } s && !nomes.Contains(s.ServiceName)) { nomes.Add(s.ServiceName); break; }
        }
        finally { foreach (var s in todos) s.Dispose(); }
        return nomes;
    }
    static bool JaSeRecupera(string n)
    {
        // SERVICE_FAILURE_ACTIONS: quantidade no byte 12, ações de 8 bytes a partir do 20; tipo 1 = reiniciar.
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + n); if (k?.GetValue("FailureActions") is not byte[] { Length: >= 28 } b) return false;
        int q = BitConverter.ToInt32(b, 12); for (int i = 0; i < q && 20 + 8 * i + 4 <= b.Length; i++) if (BitConverter.ToInt32(b, 20 + 8 * i) == 1) return true; return false;
    }
    static async Task<Saida> RecuperarServicos(Contexto c)
    {
        var l = ServicosComFalha(); if (l.Count == 0) return new(true, "Nenhum serviço com falha nos últimos 7 dias.", Fez: false);
        if (c.Simular) return new(true, "Simulação: religaria e deixaria voltar sozinhos: " + string.Join(", ", l)); var bons = new List<string>(); var nao = new List<string>();
        foreach (var n in l)
        {
            c.Ct.ThrowIfCancellationRequested(); c.P.Etapa("Religando " + n);
            try
            {
                using var s = new ServiceController(n); if (s.StartType == ServiceStartMode.Disabled) { nao.Add(s.DisplayName + ": desativado de propósito"); continue; }
                // Quem já tem recuperação configurada fica como está.
                if (!JaSeRecupera(n)) { var r = await Cmd(c, "", "sc.exe", ["failure", n, "reset=", "86400", "actions=", "restart/60000/restart/60000/restart/120000"], 1); if (!r.Sucesso) { nao.Add(s.DisplayName + ": o Windows não deixou mudar a recuperação"); continue; } }
                if (s.StartType == ServiceStartMode.Automatic && s.Status == ServiceControllerStatus.Stopped) { s.Start(); await Task.Run(() => s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30)), c.Ct); }
                bons.Add(s.DisplayName);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ServiceProcess.TimeoutException) { nao.Add($"{n}: {(e.InnerException?.Message ?? e.Message).Trim()}"); }
        }
        return new(bons.Count > 0, ((bons.Count > 0 ? "Voltam sozinhos se caírem: " + string.Join(", ", bons) + ". " : "") + (nao.Count > 0 ? "Sem mudança: " + string.Join("; ", nao) + "." : "")).Trim());
    }

    static Task<Saida> MemoriaVirtual(Contexto c)
    {
        using var b = new ManagementObjectSearcher("SELECT * FROM Win32_ComputerSystem"); using var o = b.Get().Cast<ManagementObject>().First(); if (o["AutomaticManagedPagefile"] is true) return Task.FromResult(new Saida(true, "O Windows já ajusta a memória virtual sozinho.", Fez: false));
        if (c.Simular) return Task.FromResult(new Saida(true, "Simulação: deixaria o Windows ajustar a memória virtual"));
        o.Scope.Options.EnablePrivileges = true; o["AutomaticManagedPagefile"] = true; o.Put(); return Task.FromResult(new Saida(true, "O Windows vai ajustar a memória virtual. Vale depois de reiniciar.", true));
    }
    static Task<Saida> AjustarEnergia(Contexto c, Energia.Ajuste[] a, uint v, string ok, string igual)
    {
        var (mudou, existem) = Energia.Definir(a, v, c.Simular);
        return Task.FromResult(existem == 0 ? new Saida(false, "Este computador não oferece esse ajuste.") : mudou == 0 ? new Saida(true, igual, Fez: false) : new Saida(true, c.Simular ? $"Simulação: mudaria {Texto.N(mudou, "ajuste", "ajustes")} de energia" : ok + " Para voltar: Desfazer os ajustes de energia, em Todos os reparos."));
    }
    static Task<Saida> DesfazerEnergia(Contexto c) 
    {
        if (Energia.Guardados().Count == 0) return Task.FromResult(new Saida(true, "O app não mudou nenhum ajuste de energia neste computador.", Fez: false));
        var (n, faltam) = Energia.Desfazer(c.Simular); var t = (c.Simular ? "Simulação: devolveria " : "Devolvidos ") + Texto.N(n, "ajuste", "ajustes") + " ao valor anterior.";
        return Task.FromResult(faltam > 0 ? new Saida(false, $"{t} O Windows recusou {Texto.N(faltam, "ajuste", "ajustes")}; tente de novo.") : n == 0 ? new Saida(true, "Os planos de energia que o app mudou não existem mais.", Fez: false) : new Saida(true, t));
    }

    static async Task<Saida> RepararVolume(Contexto c)
    {
        var v = VolumeDe("disco-reparar", c); if (v == "") return new(false, "Nenhum disco foi escolhido."); if (v == Sistema) return new(false, "O disco do Windows só pode ser reparado no próximo reinício."); if (v == VolumeDoApp) return new(false, $"O app está rodando de {v}. Repare esse disco a partir de outro lugar.");
        if (!LetrasFisicas().Contains(v)) return new(false, $"{v} não é um disco físico deste computador.");
        if (!new DriveInfo(v).IsReady) return new(false, $"O disco {v} não está pronto.");
        // O Windows não solta um volume com memória virtual, e o chkdsk ficaria perguntando se deve agendar.
        if (Wmi.Consultar("SELECT Name FROM Win32_PageFileUsage").Any(x => x.Texto("Name")?.StartsWith(v, StringComparison.OrdinalIgnoreCase) == true)) return new(false, $"O Windows usa {v} para a memória virtual e não solta esse disco. Tire o arquivo de paginação de {v}, reinicie e tente de novo.");
        if (c.Simular) return new(true, $"Simulação: executaria chkdsk {v} /f /x");
        // Interromper o chkdsk no meio da gravação estragaria o volume: o cancelamento espera ele terminar.
        c.P.Etapa($"Reparando {v} (não desconecte o disco)"); return await Cmd(c with { Ct = CancellationToken.None }, $"Volume {v} verificado e reparado.", "chkdsk.exe", [v, "/f", "/x"], 24 * 60, codigosOk: [1, 2], entrada: "N\r\nN\r\n");
    }
    static async Task<Saida> ReinstalarVideo(Contexto c)
    {
        List<LinhaWmi> Placas() => Wmi.Consultar("SELECT Name,PNPDeviceID,ConfigManagerErrorCode FROM Win32_VideoController").Where(x => x.Texto("PNPDeviceID")?.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) == true && x.Num("ConfigManagerErrorCode") is not 22).ToList();
        var l = Placas(); if (l.Count == 0) return new(true, "Nenhuma placa de vídeo encontrada para reinstalar.", Fez: false); var nomes = string.Join(", ", l.Select(x => x.Texto("Name")));
        if (c.Simular) return new(true, "Simulação: removeria e instalaria de novo o driver de " + nomes); var livre = c with { Ct = CancellationToken.None };
        foreach (var x in l) { c.P.Etapa("Reinstalando " + x.Texto("Name") + " (a tela pode ficar preta)"); var r = await Cmd(livre, "", "pnputil.exe", ["/remove-device", x.Texto("PNPDeviceID")!], 3); if (!r.Sucesso) { await Cmd(livre, "", "pnputil.exe", ["/scan-devices"], 3); return new(false, "O Windows não removeu o driver de vídeo. " + r.Mensagem); } if (r.PrecisaReiniciar) return new(true, "Driver de vídeo reinstalado. Vale depois de reiniciar.", true); }
        await Cmd(livre, "", "pnputil.exe", ["/scan-devices"], 3); for (int i = 0; i < 20 && Placas().Count < l.Count; i++) await Task.Delay(1000);
        var ruim = Placas().Where(x => x.Num("ConfigManagerErrorCode") is > 0 and not 45).ToList(); return Placas().Count < l.Count ? new(false, "A placa de vídeo ainda não voltou. Reinicie o computador.", true) : ruim.Count > 0 ? new(false, "O driver voltou, mas ainda com erro: " + string.Join(", ", ruim.Select(x => $"{x.Texto("Name")} (código {x.Num("ConfigManagerErrorCode")})"))) : new(true, "Driver de vídeo reinstalado: " + nomes + ".");
    }

    static async Task<Saida> Reiniciar(Contexto c, bool bios)
    {
        if (c.Simular) return new(true, bios ? "Simulação: reiniciaria direto na BIOS" : "Simulação: reiniciaria o computador"); string[] a = bios ? ["/r", "/fw", "/t", "20"] : ["/r", "/t", "20"];
        var r = await Cmd(c, "", "shutdown.exe", a, 1); if (!r.Sucesso && bios) r = await Cmd(c, "", "shutdown.exe", a, 1); // a primeira chamada com /fw às vezes falha com o código 203
        return r.Sucesso ? new(true, "O computador reinicia em 20 segundos. Para desistir: shutdown /a.") : new(false, bios ? "Este computador não aceita reiniciar direto na BIOS. Use a tecla da BIOS ao ligar (F2, Del ou F10)." : r.Mensagem);
    }

    const string EscopoAv = @"root\Microsoft\Windows\Defender";
    static string? BloqueioDefender()
    {
        var outros = Wmi.Consultar("SELECT displayName FROM AntiVirusProduct", @"root\SecurityCenter2").Select(x => x.Texto("displayName") ?? "").Where(n => !n.Contains("Defender", StringComparison.OrdinalIgnoreCase)).ToList();
        if (outros.Count > 0) return $"Este computador usa {string.Join(", ", outros)}. Ligue ou atualize no painel dele.";
        foreach (var (ch, v) in new[] { ("", "DisableAntiSpyware"), ("", "DisableAntiVirus"), (@"\Real-Time Protection", "DisableRealtimeMonitoring") }) if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender" + ch, v, 0) is 1) return "Uma regra da empresa mantém o antivírus do Windows desligado. Fale com o responsável pela rede.";
        return null;
    }
    static async Task<Saida> AtualizarDefender(Contexto c)
    {
        if (BloqueioDefender() is { } b) return new(false, b); var e = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe");
        if (!File.Exists(e)) return new(false, "O antivírus do Windows não está instalado neste computador."); if (c.Simular) return new(true, "Simulação: executaria MpCmdRun -SignatureUpdate"); c.P.Etapa("Baixando as definições"); return await Cmd(c, "Definições atualizadas.", e, ["-SignatureUpdate"], 10);
    }
    static async Task<Saida> LigarDefender(Contexto c)
    {
        if (BloqueioDefender() is { } b) return new(false, b); static bool Ligado() => Wmi.Consultar("SELECT RealTimeProtectionEnabled FROM MSFT_MpComputerStatus", EscopoAv).FirstOrDefault()?["RealTimeProtectionEnabled"] is true;
        try { if (Ligado()) return new(true, "A proteção em tempo real já está ligada.", Fez: false); } catch (ManagementException) { }
        if (c.Simular) return new(true, "Simulação: ligaria a proteção em tempo real do Windows");
        try
        {
            using (var s = new ServiceController("WinDefend")) if (s.Status == ServiceControllerStatus.Stopped) { c.P.Etapa("Iniciando o serviço"); s.Start(); await Task.Run(() => s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30)), c.Ct); }
            c.P.Etapa("Ligando a proteção"); using var cl = new ManagementClass(new ManagementScope(EscopoAv), new ManagementPath("MSFT_MpPreference"), null); using var p = cl.GetMethodParameters("Set"); p["DisableRealtimeMonitoring"] = false; using var _ = cl.InvokeMethod("Set", p, null);
            for (int i = 0; i < 10 && !Ligado(); i++) await Task.Delay(1000, c.Ct); return Ligado() ? new(true, "Proteção em tempo real ligada.") : new(false, "O Windows aceitou o pedido, mas a proteção continua desligada. Abra a Segurança do Windows.");
        }
        catch (Exception e) when (e is InvalidOperationException or System.ServiceProcess.TimeoutException or ManagementException) { return new(false, "O antivírus do Windows não ligou: " + (e.InnerException?.Message ?? e.Message).Trim()); }
    }

    [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern int RegRenameKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle k, string de, string para);
    const string Perfis = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
    /// <summary>Só há o que corrigir se a conta não tem perfil em uso ou usa a pasta temporária do Windows (TEMP, TEMP.PC, TEMP.PC.000).</summary>
    internal static bool PerfilPreso(string? atual) => string.IsNullOrWhiteSpace(atual) || Path.GetFileName(atual.TrimEnd('\\')).Split('.')[0].Equals("TEMP", StringComparison.OrdinalIgnoreCase);
    /// <summary>O Windows guarda o perfil certo com o sufixo .bak e usa um temporário no lugar: a correção devolve o nome.</summary>
    static async Task<Saida> CorrigirPerfil(Contexto c)
    {
        using var k = Registry.LocalMachine.OpenSubKey(Perfis, true)!; var baks = k.GetSubKeyNames().Where(n => n.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)).ToList(); if (baks.Count == 0) return new(true, "Nenhuma conta está presa num perfil temporário.", Fez: false);
        var bons = new List<string>(); var nao = new List<string>(); string? copia = null; int normais = 0;
        foreach (var bak in baks)
        {
            var sid = bak[..^4]; string pasta; using (var s = k.OpenSubKey(bak)) pasta = Environment.ExpandEnvironmentVariables(s?.GetValue("ProfileImagePath") as string ?? ""); var nome = Path.GetFileName(pasta.TrimEnd('\\'));
            using (var s = k.OpenSubKey(sid)) if (!PerfilPreso(Environment.ExpandEnvironmentVariables(s?.GetValue("ProfileImagePath") as string ?? ""))) { normais++; nao.Add($"{(nome == "" ? sid : nome)}: a conta já usa um perfil normal, então nada foi trocado"); continue; }
            if (pasta == "" || !File.Exists(Path.Combine(pasta, "NTUSER.DAT"))) { nao.Add($"{(nome == "" ? sid : nome)}: a pasta do perfil não existe mais"); continue; }
            using (var ligado = Registry.Users.OpenSubKey(sid)) if (ligado != null) { nao.Add($"{nome}: a conta está aberta. Saia dela, entre com outro administrador e tente de novo"); continue; }
            if (c.Simular) { bons.Add(nome); continue; }
            if (copia == null) { var arq = Path.Combine(Ambiente.PastaLogs, $"perfis-antes-{DateTime.Now:yyyyMMdd-HHmmss}.reg"); var r = await Cmd(c, "", "reg.exe", ["export", @"HKLM\" + Perfis, arq, "/y"], 1); if (!r.Sucesso || !File.Exists(arq)) return new(false, "A cópia do registro não foi criada, então nada foi mudado. " + r.Mensagem); copia = arq; }
            using (var tmp = k.OpenSubKey(sid)) if (tmp != null) { var guardado = sid + ".ravel-temp"; k.DeleteSubKeyTree(guardado, false); int e1 = RegRenameKey(k.Handle, sid, guardado); if (e1 != 0) { nao.Add($"{nome}: {new System.ComponentModel.Win32Exception(e1).Message}"); continue; } }
            int e2 = RegRenameKey(k.Handle, bak, sid); if (e2 != 0) { RegRenameKey(k.Handle, sid + ".ravel-temp", sid); nao.Add($"{nome}: {new System.ComponentModel.Win32Exception(e2).Message}"); continue; }
            using (var s = k.OpenSubKey(sid, true)) { s!.SetValue("State", 0, RegistryValueKind.DWord); s.SetValue("RefCount", 0, RegistryValueKind.DWord); }
            k.DeleteSubKeyTree(sid + ".ravel-temp", false); bons.Add(nome);
        }
        return new(bons.Count > 0 || normais == baks.Count, ((bons.Count > 0 ? (c.Simular ? "Simulação: corrigiria " : "Perfil corrigido: ") + string.Join(", ", bons) + (c.Simular ? "" : $". Peça para a pessoa entrar de novo. Cópia do registro em {copia}") + ". " : "") + (nao.Count > 0 ? string.Join(". ", nao) + "." : "")).Trim(), Fez: bons.Count > 0);
    }
}
