using System.ServiceProcess;
using RavelCleanup.Nucleo;
using Microsoft.Win32;
namespace RavelCleanup.Coleta;

public record ItemInicializacao(string Id, string Nome, string Comando, string Origem, bool Ativo);

public static class Inicializacao
{
    // Mesmas chaves que o Gerenciador de Tarefas usa para ligar e desligar itens.
    const string Aprov = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    record Fonte(string Id, RegistryHive Colmeia, string Prefixo, string Chave, string Aprovacao);
    static IEnumerable<Fonte> Fontes()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        yield return new("maquina", RegistryHive.LocalMachine, "", run, "Run");
        if (Environment.Is64BitOperatingSystem) yield return new("maquina32", RegistryHive.LocalMachine, "", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32");
        if (Ambiente.SidUsuarioLogado() is { } sid) yield return new("usuario", RegistryHive.Users, sid + @"\", run, "Run");
    }
    static RegistryKey Base(RegistryHive h) => RegistryKey.OpenBaseKey(h, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32);
    public static List<ItemInicializacao> Listar()
    {
        var l = new List<ItemInicializacao>();
        foreach (var f in Fontes())
        {
            using var b = Base(f.Colmeia); using var k = b.OpenSubKey(f.Prefixo + f.Chave); using var a = b.OpenSubKey(f.Prefixo + Aprov + f.Aprovacao);
            foreach (var n in k?.GetValueNames() ?? [])
                if (n.Length > 0) l.Add(new($"{f.Id}|{n}", n, Convert.ToString(k!.GetValue(n)) ?? "", f.Id, a?.GetValue(n) is not byte[] { Length: > 0 } v || (v[0] & 1) == 0));
        }
        return l;
    }
    public static void Definir(string id, bool ativo)
    {
        var item = Listar().FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Item de inicialização não encontrado: " + id);
        var f = Fontes().First(x => x.Id == item.Origem);
        using var b = Base(f.Colmeia); using var a = b.CreateSubKey(f.Prefixo + Aprov + f.Aprovacao, true);
        var v = new byte[12]; v[0] = (byte)(ativo ? 2 : 3); if (!ativo) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(v, 4);
        a.SetValue(item.Nome, v, RegistryValueKind.Binary);
    }
}

public static class SaudeWindows
{
    /// <summary>Serviços essenciais que devem estar rodando. Outros automáticos parados são comuns e só são listados.</summary>
    public static readonly string[] Essenciais = ["EventLog", "Winmgmt", "RpcSs", "Dhcp", "Dnscache", "LanmanWorkstation", "ProfSvc", "Schedule", "BFE", "mpssvc", "CryptSvc", "Power", "PlugPlay", "Audiosrv", "nsi", "Spooler"];

    public static List<string> EssenciaisParados()
    {
        var l = new List<string>();
        foreach (var n in Essenciais) try { using var s = new ServiceController(n); if (s.StartType == ServiceStartMode.Automatic && s.Status == ServiceControllerStatus.Stopped) l.Add(n); } catch (InvalidOperationException) { }
        return l;
    }
    public static List<string> MotivosReinicio()
    {
        var m = new List<string>();
        bool Ex(string c) { using var k = Registry.LocalMachine.OpenSubKey(c); return k != null; }
        if (Ex(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) m.Add("instalação de componentes");
        if (Ex(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) m.Add("Windows Update");
        return m;
    }

    public static Resultado Diagnosticar(IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "windows" };
        p.Etapa("Lendo a versão do Windows", 10);
        var so = Wmi.Tentar(r, "Windows", "SELECT Caption,Version,BuildNumber,OSArchitecture,InstallDate,LastBootUpTime FROM Win32_OperatingSystem").FirstOrDefault();
        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            r.Dados["sistema"] = new { nome = so?.Texto("Caption"), versao = k?.GetValue("DisplayVersion"), build = $"{so?.Texto("BuildNumber")}.{k?.GetValue("UBR")}", arquitetura = so?.Texto("OSArchitecture"), instaladoEm = so?.Data("InstallDate"), ligadoDesde = so?.Data("LastBootUpTime") };
        var dias = so?.Data("LastBootUpTime") is { } bt ? (DateTime.Now - bt).TotalDays : (double?)null;
        if (dias > 14) r.Achar("sem-reiniciar", Estado.Atencao, "Muito tempo sem reiniciar", $"Ligado há {dias:0} dias.", "Reiniciar (Desligar não basta com a Inicialização Rápida ativa).");
        var mot = MotivosReinicio(); r.Dados["reinicioPendente"] = mot;
        if (mot.Count > 0) r.Achar("reinicio-pendente", Estado.Atencao, "Reinício pendente", "Motivo: " + string.Join(", ", mot) + ".", "Reiniciar o computador antes de outros reparos.");
        p.Etapa("Procurando dispositivos com erro", 30);
        int semDisp = r.Limitacoes.Count; var disp = Wmi.Tentar(r, "Dispositivos", "SELECT Name,DeviceID,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode<>0").Where(d => d.Num("ConfigManagerErrorCode") is not (22 or 45)).ToList(); bool verificado = so != null && r.Limitacoes.Count == semDisp;
        r.Dados["dispositivosComErro"] = disp.Select(d => new { nome = d.Texto("Name"), id = d.Texto("DeviceID"), codigo = d.Num("ConfigManagerErrorCode") }).ToList();
        if (disp.Count > 0) r.Achar("dispositivos-erro", Estado.Atencao, Texto.N(disp.Count, "dispositivo", "dispositivos") + " com erro de driver", string.Join("; ", disp.Take(4).Select(d => $"{d.Texto("Name") ?? d.Texto("DeviceID")} (código {d.Num("ConfigManagerErrorCode")})")), "Redetectar os dispositivos ou buscar o driver.", disp.Any(d => d.Num("ConfigManagerErrorCode") == 28) ? "drivers-windows-update" : "dispositivos-redetectar");
        p.Etapa("Conferindo serviços", 50);
        var par = EssenciaisParados(); r.Dados["servicosEssenciaisParados"] = par;
        if (par.Count > 0) r.Achar("servicos-parados", Estado.Atencao, "Serviços essenciais parados", string.Join(", ", par), "Reiniciar os serviços.", "servicos-essenciais");
        p.Etapa("Conferindo inicialização e antivírus", 65);
        try
        {
            var ini = Inicializacao.Listar(); r.Dados["inicializacao"] = ini; var at = ini.Count(x => x.Ativo); r.Destaques["programasNaInicializacao"] = at;
            if (at > 12) r.Achar("muita-inicializacao", Estado.Atencao, "Muitos programas iniciando com o Windows", $"{at} ativos.", "Escolher quais desativar.", "inicializacao-desativar");
        }
        catch (Exception e) { r.Limitacoes.Add("Inicialização: " + e.Message); }
        int semAv = r.Limitacoes.Count; var av = Wmi.Tentar(r, "Antivírus", "SELECT displayName,productState FROM AntiVirusProduct", @"root\SecurityCenter2");
        bool Ligado(LinhaWmi a) => ((int)(a.Num("productState") ?? 0) >> 12 & 15) == 1; bool Velho(LinhaWmi a) => ((int)(a.Num("productState") ?? 0) >> 4 & 15) != 0;
        r.Dados["antivirus"] = av.Select(a => new { nome = a.Texto("displayName"), ativo = Ligado(a), atualizado = !Velho(a) }).ToList();
        if (r.Limitacoes.Count > semAv) verificado = false;
        else if (av.Count == 0) r.Achar("antivirus-ausente", Estado.Atencao, "Nenhum antivírus registrado no Windows", "A Central de Segurança não lista nenhum antivírus.", "Conferir se o antivírus da empresa está instalado e ativo.");
        if (av.Count > 0 && !av.Any(Ligado)) r.Achar("antivirus-inativo", Estado.Critico, "Nenhum antivírus ativo", string.Join(", ", av.Select(a => a.Texto("displayName"))), "Reativar o antivírus.");
        else if (av.Any(a => Ligado(a) && Velho(a))) r.Achar("antivirus-velho", Estado.Atencao, "Antivírus desatualizado", "As definições estão vencidas.", "Atualizar o antivírus.");
        p.Etapa("Conferindo atualizações e energia", 85);
        var qfe = Wmi.Tentar(r, "Atualizações", "SELECT HotFixID,InstalledOn FROM Win32_QuickFixEngineering", segundos: 25);
        r.Dados["atualizacoes"] = qfe.Select(q => new { id = q.Texto("HotFixID"), data = q.Texto("InstalledOn") }).ToList();
        var plano = Wmi.Tentar(r, "Plano de energia", "SELECT ElementName FROM Win32_PowerPlan WHERE IsActive=TRUE", @"root\cimv2\power").FirstOrDefault()?.Texto("ElementName");
        r.Dados["planoEnergia"] = plano; r.Destaques["versao"] = so?.Texto("Caption"); r.Destaques["ligadoHaDias"] = dias is { } dd ? Math.Round(dd, dd < 1 ? 3 : 1) : null; r.Destaques["reinicioPendente"] = mot.Count > 0; r.Destaques["planoEnergia"] = plano;
        return r.Concluir(verificado, "Windows sem pendências detectadas.");
    }
}
