using System.Diagnostics.Eventing.Reader;
using System.Security;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Coleta;

public record GrupoEvento(string Categoria, string Componente, Estado Gravidade, string Titulo, string Log, string Origem, int Codigo, int Quantidade, DateTime? Primeiro, DateTime? Ultimo, string Exemplo, string Recomendacao, string? ReparoId);

public static class Eventos
{
    record Regra(string Log, string Origem, int[] Ids, string Comp, Estado Grav, string Titulo, string Rec, string? Reparo = null, int Min = 1);
    const string Sys = "System", App = "Application", K = "Microsoft-Windows-";
    static readonly Regra[] Regras =
    [
        new(Sys, K + "WER-SystemErrorReporting", [1001], "windows", Estado.Critico, "Tela azul registrada", "Conferir o código no exemplo; os suspeitos usuais são driver, memória e disco.", "memoria-diagnostico-agendar"),
        new(Sys, K + "Kernel-Power", [41], "energia", Estado.Atencao, "Desligamento inesperado", "Conferir tomada, nobreak e fonte. Se o PC travou antes de desligar, rodar os testes de processador e memória.", null, 1),
        new(Sys, K + "WHEA-Logger", [18, 20, 46], "processador", Estado.Critico, "Erro fatal de hardware (WHEA)", "Rodar os testes de processador e memória. O defeito é físico: processador, memória ou placa-mãe."),
        new(Sys, K + "WHEA-Logger", [17, 19, 47], "processador", Estado.Atencao, "Erro de hardware corrigido (WHEA)", "Acompanhar: o hardware corrigiu sozinho. Se repetir muito, investigar memória, processador e PCIe.", null, 3),
        new(Sys, K + "Kernel-Processor-Power", [37], "processador", Estado.Atencao, "Processador limitado pelo firmware", "Conferir aquecimento, fonte e carregador."),
        new(Sys, "disk", [7], "armazenamento", Estado.Critico, "Bloco defeituoso no disco", "Fazer backup e conferir o S.M.A.R.T."),
        new(Sys, "disk", [11, 51, 52, 153, 154], "armazenamento", Estado.Atencao, "Falhas de comunicação com o disco", "Conferir cabo, conexão e S.M.A.R.T. Pode vir de um pendrive ou HD externo.", null, 2),
        new(Sys, "storahci", [129], "armazenamento", Estado.Atencao, "Disco parou de responder (reset)", "Conferir cabo, firmware do SSD e S.M.A.R.T.; costuma causar congelamentos."),
        new(Sys, "stornvme", [11, 129], "armazenamento", Estado.Atencao, "SSD NVMe parou de responder (reset)", "Atualizar o firmware do SSD e conferir a temperatura; costuma causar congelamentos."),
        new(Sys, "iaStorAC", [129], "armazenamento", Estado.Atencao, "Disco parou de responder (Intel RST)", "Conferir cabo, S.M.A.R.T. e driver Intel RST; costuma causar congelamentos."),
        new(Sys, K + "Ntfs", [55], "armazenamento", Estado.Critico, "Sistema de arquivos corrompido", "Fazer backup e verificar o disco.", "chkdsk-agendar"),
        new(Sys, "Ntfs", [55], "armazenamento", Estado.Critico, "Sistema de arquivos corrompido", "Fazer backup e verificar o disco.", "chkdsk-agendar"),
        new(Sys, "Display", [4101], "video", Estado.Atencao, "Driver de vídeo parou e foi recuperado", "Atualizar o driver de vídeo do fabricante."),
        new(Sys, K + "Resource-Exhaustion-Detector", [2004], "memoria", Estado.Atencao, "Windows ficou sem memória", "Ver os programas mais pesados; avaliar mais memória."),
        new(Sys, "Service Control Manager", [7031, 7034], "windows", Estado.Atencao, "Serviço encerrou inesperadamente", "Ver qual serviço aparece no exemplo.", null, 3),
        new(Sys, "Service Control Manager", [7000, 7009, 7011], "windows", Estado.Atencao, "Serviço não iniciou ou travou", "Ver qual serviço aparece no exemplo.", null, 5),
        new(Sys, K + "WindowsUpdateClient", [20], "windows", Estado.Atencao, "Falha ao instalar atualização", "Redefinir os componentes do Windows Update se persistir.", "windows-update-redefinir", 2),
        new(Sys, K + "MemoryDiagnostics-Results", [1102, 1202], "memoria", Estado.Critico, "Diagnóstico de memória encontrou erros", "Testar um módulo por vez e trocar o defeituoso."),
        new(App, "Application Error", [1000], "programas", Estado.Atencao, "Programa fechou com erro", "Reinstalar ou atualizar o programa citado; se forem vários, verificar os arquivos do sistema.", "sfc", 3),
        new(App, "Application Hang", [1002], "programas", Estado.Atencao, "Programa parou de responder", "Conferir disco e memória se forem vários programas.", null, 3),
        new(App, K + "User Profiles Service", [1511, 1515], "windows", Estado.Atencao, "Problema no perfil do usuário", "Conferir se o usuário entra com perfil temporário.", null, 2),
    ];

    public static Resultado Diagnosticar(int dias, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "logs" }; dias = Math.Clamp(dias, 1, 90);
        var grupos = new List<GrupoEvento>(); long janela = dias * 86_400_000L; int lidos = 0, consultas = 0;
        var i = 0;
        foreach (var g in Regras)
        {
            ct.ThrowIfCancellationRequested(); p.Etapa("Procurando: " + g.Titulo.ToLowerInvariant(), 5 + 70.0 * i++ / Regras.Length);
            var x = $"*[System[Provider[@Name='{g.Origem}'] and ({string.Join(" or ", g.Ids.Select(n => "EventID=" + n))}) and TimeCreated[timediff(@SystemTime) <= {janela}]]]";
            try { var gs = Ler(g.Log, x, g, ct, ref lidos); grupos.AddRange(gs); consultas++; }
            catch (EventLogNotFoundException) { consultas++; }
            catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { if (!e.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)) r.Limitacoes.Add($"{g.Origem}: {e.Message.Trim()}"); }
        }
        Avaliar(r, grupos, dias);
        p.Etapa("Contando outros erros", 80);
        r.Dados["outrosErros"] = Outros(janela, grupos, r, ct);
        p.Etapa("Procurando despejos de tela azul", 95);
        try { var d = new DirectoryInfo(Path.Combine(Ambiente.PastaWindows, "Minidump")); r.Dados["minidumps"] = d.Exists ? d.GetFiles("*.dmp").OrderByDescending(f => f.LastWriteTime).Take(20).Select(f => new { nome = f.Name, data = f.LastWriteTime, kb = f.Length / 1024 }).ToList() : []; }
        catch (UnauthorizedAccessException) { r.Limitacoes.Add("Pasta Minidump exige administrador."); }
        r.Dados["periodoDias"] = dias; r.Dados["eventos"] = grupos.OrderByDescending(g => g.Gravidade).ThenByDescending(g => g.Ultimo).ToList();
        r.Destaques["periodoDias"] = dias; r.Destaques["telasAzuis"] = grupos.Where(g => g.Codigo == 1001).Sum(g => g.Quantidade); r.Destaques["desligamentosInesperados"] = grupos.Where(g => g.Codigo == 41).Sum(g => g.Quantidade); r.Destaques["errosDeHardware"] = grupos.Where(g => g.Origem.Contains("WHEA")).Sum(g => g.Quantidade); r.Destaques["ocorrenciasRelevantes"] = lidos;
        return r.Concluir(consultas >= Regras.Length / 2, $"Nenhuma anormalidade relevante nos últimos {dias} dias.");
    }

    /// <summary>Um achado por título; corrupção do NTFS traz o volume no título, então cada disco tem o seu.</summary>
    public static void Avaliar(Resultado r, List<GrupoEvento> grupos, int dias)
    {
        foreach (var g in grupos)
        {
            var regra = Regras.First(x => g.Titulo.StartsWith(x.Titulo) && x.Origem == g.Origem);
            var total = grupos.Where(x => x.Titulo == g.Titulo).Sum(x => x.Quantidade);
            if (total < regra.Min || r.Achados.Any(a => a.Titulo.StartsWith(g.Titulo + " ("))) continue;
            var grav = g.Gravidade == Estado.Atencao && regra.Ids.Contains(41) && total >= 4 ? Estado.Critico : g.Gravidade;
            r.Achar("evt-" + g.Categoria, grav, $"{g.Titulo} ({total}x em {dias} dias)", $"Último em {grupos.Where(x => x.Titulo == g.Titulo).Max(x => x.Ultimo):dd/MM/yyyy HH:mm}. {g.Exemplo}", g.Recomendacao, g.ReparoId, regra.Ids.Contains(55) || regra.Ids.Contains(7) ? string.Join(" ", grupos.Where(x => x.Titulo == g.Titulo && x.Origem == g.Origem).SelectMany(x => Unidades(x)?.Split(' ') ?? []).Distinct().Order()) is { Length: > 0 } un ? un : null : null, grupos.Where(x => x.Titulo == g.Titulo).Max(x => x.Ultimo));
        }
    }

    static List<GrupoEvento> Ler(string log, string xpath, Regra g, CancellationToken ct, ref int lidos)
    {
        var acc = new Dictionary<string, (int Id, int N, DateTime? Pri, DateTime? Ult, string Ex)>();
        using var rd = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true });
        for (int n = 0; n < 2000 && rd.ReadEvent(TimeSpan.FromSeconds(5)) is { } e; n++)
            using (e)
            {
                ct.ThrowIfCancellationRequested(); lidos++;
                // Para programas, agrupa pelo executável; o restante, pelo código.
                bool ntfs = g.Ids.Contains(55), bloco = g.Ids.Contains(7); string? txt = ntfs || bloco ? Texto(e) : null;
                // Corrupção do NTFS separa por volume, porque o reparo só age no disco do Windows; bloco defeituoso, por disco, para nenhum ficar sem a trava.
                var alvo = ntfs ? Volume(txt!) : bloco ? Disco(txt!) : g.Log == App && e.Properties.Count > 0 ? Convert.ToString(e.Properties[0].Value) ?? "" : ""; var ch = e.Id + "|" + alvo;
                if (acc.TryGetValue(ch, out var a)) acc[ch] = (a.Id, a.N + 1, e.TimeCreated, a.Ult, a.Ex);
                else acc[ch] = (e.Id, 1, e.TimeCreated, e.TimeCreated, txt ?? Texto(e));
            }
        return acc.Values.Select(a => { var vol = g.Ids.Contains(55) ? Volume(a.Ex) : ""; return new GrupoEvento(g.Comp + "-" + a.Id + vol.TrimEnd(':') + (g.Ids.Contains(7) && Disco(a.Ex) is { Length: > 0 } nd ? "-" + nd : ""), g.Comp, g.Grav, g.Titulo + (vol == "" ? "" : " no volume " + vol), log, g.Origem, a.Id, a.N, a.Pri, a.Ult, a.Ex, g.Rec, g.Ids.Contains(55) && vol != Ambiente.DiscoSistema[..2] ? null : g.Reparo); }).ToList();
    }
    /// <summary>NTFS cita o volume; o driver de disco cita \Device\Harddisk1, que vira as letras daquele disco.</summary>
    internal static Func<string, DateTime?, string> LetrasDoDisco = Armazenamento.LetrasEm;
    static string? Unidades(GrupoEvento g)
    {
        if (Volume(g.Exemplo) is { Length: > 0 } v) return v;
        return Disco(g.Exemplo) is { Length: > 0 } n && LetrasDoDisco(n, g.Ultimo) is { Length: > 0 } l ? l : null;
    }
    static string Disco(string t) => System.Text.RegularExpressions.Regex.Match(t, @"Harddisk(\d+)").Groups[1].Value;
    static string Volume(string t) => System.Text.RegularExpressions.Regex.Match(t, @"\b[A-Za-z]:(?!\w)").Value.ToUpperInvariant();
    static string Texto(EventRecord e)
    {
        string? t = null; try { t = e.FormatDescription(); } catch (EventLogException) { }
        t ??= string.Join(" | ", e.Properties.Take(6).Select(p => p.Value is byte[]? "" : Convert.ToString(p.Value)));
        t = System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim(); return t.Length > 400 ? t[..400] + "…" : t;
    }
    static List<object> Outros(long janela, List<GrupoEvento> ja, Resultado r, CancellationToken ct)
    {
        var vistos = ja.Select(g => (g.Origem, g.Codigo)).ToHashSet(); var c = new Dictionary<(string, string, int), (int N, DateTime? U, string Ex)>();
        foreach (var log in new[] { Sys, App })
            try
            {
                using var rd = new EventLogReader(new EventLogQuery(log, PathType.LogName, $"*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= {janela}]]]") { ReverseDirection = true });
                for (int n = 0; n < 5000 && rd.ReadEvent(TimeSpan.FromSeconds(5)) is { } e; n++)
                    using (e) { ct.ThrowIfCancellationRequested(); if (vistos.Contains((e.ProviderName, e.Id))) continue; var k = (log, e.ProviderName ?? "?", e.Id); c[k] = c.TryGetValue(k, out var a) ? (a.N + 1, a.U, a.Ex) : (1, e.TimeCreated, Texto(e)); }
            }
            catch (EventLogException e) { r.Limitacoes.Add($"Log {log}: {e.Message.Trim()}"); }
        return c.OrderByDescending(x => x.Value.N).Take(25).Select(x => (object)new { log = x.Key.Item1, origem = x.Key.Item2, codigo = x.Key.Item3, quantidade = x.Value.N, ultimo = x.Value.U, exemplo = x.Value.Ex }).ToList();
    }
}
