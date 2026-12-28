using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using RavelCleanup.Coleta;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Reparos;

public record Programa(string Id, string Nome, long MemoriaMB, double CpuPct);

/// <summary>Programas do usuário que podem ser fechados ou atualizados. Nunca lista o Windows, o antivírus, o Edge (esta janela usa ele), o GR BKP nem o próprio app.</summary>
public static class Programas
{
    static readonly HashSet<string> Fora = new(StringComparer.OrdinalIgnoreCase) { "explorer", "msedge", "msedgewebview2", "Ravel-Cleanup", "GRBKP" };
    static List<string> PastasProtegidas()
    {
        var l = new List<string> { Ambiente.PastaWindows, Ambiente.Raiz };
        try { foreach (var a in Wmi.Consultar("SELECT pathToSignedProductExe,pathToSignedReportingExe FROM AntiVirusProduct", @"root\SecurityCenter2")) foreach (var c in new[] { "pathToSignedProductExe", "pathToSignedReportingExe" }) if (a.Texto(c) is { } x && Path.IsPathRooted(x) && Path.GetDirectoryName(x) is { Length: > 3 } d) l.Add(d); } catch (System.Management.ManagementException) { }
        return l;
    }
    static List<(Process P, string Caminho)> Abertos()
    {
        var protegidas = PastasProtegidas(); using var eu = Process.GetCurrentProcess(); var l = new List<(Process, string)>();
        foreach (var p in Process.GetProcesses())
        {
            string? c = null; try { if (p.SessionId == eu.SessionId && p.Id != eu.Id && !Fora.Contains(p.ProcessName)) c = p.MainModule?.FileName; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            // Sem o caminho não dá para saber se é do sistema ou do antivírus: fica de fora.
            if (c == null || protegidas.Any(d => c.StartsWith(d.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) p.Dispose(); else l.Add((p, c));
        }
        return l;
    }
    static string Descricao(string caminho) { try { var i = FileVersionInfo.GetVersionInfo(caminho); return (i.FileDescription is { Length: > 1 } d ? d : i.ProductName is { Length: > 1 } n ? n : Path.GetFileNameWithoutExtension(caminho)).Trim(); } catch (IOException) { return Path.GetFileNameWithoutExtension(caminho); } }

    public static async Task<List<Programa>> Listar(bool porCpu, CancellationToken ct)
    {
        static double Ms(Process p) { try { return p.TotalProcessorTime.TotalMilliseconds; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return 0; } }
        static long Mem(Process p) { try { return p.WorkingSet64; } catch (InvalidOperationException) { return 0; } }
        var ab = Abertos();
        try
        {
            var a = ab.ToDictionary(x => x.P.Id, x => Ms(x.P)); var sw = Stopwatch.StartNew(); await Task.Delay(900, ct); double total = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
            var l = ab.GroupBy(x => x.P.ProcessName).Select(g => { foreach (var x in g) x.P.Refresh(); return new Programa(g.Key, Descricao(g.First().Caminho), g.Sum(x => Mem(x.P)) >> 20, Math.Round(g.Sum(x => Math.Max(0, Ms(x.P) - a[x.P.Id])) / total * 100, 1)); }).Where(x => x.MemoriaMB >= 20 || x.CpuPct >= 1);
            return (porCpu ? l.OrderByDescending(x => x.CpuPct).ThenByDescending(x => x.MemoriaMB) : l.OrderByDescending(x => x.MemoriaMB)).Take(12).ToList();
        }
        finally { foreach (var (p, _) in ab) p.Dispose(); }
    }
    /// <summary>Pede para fechar, espera e só então encerra o que não respondeu.</summary>
    public static async Task<Saida> Fechar(Contexto c)
    {
        var nomes = c.Lista("itens"); if (nomes.Length == 0) return new(false, "Nenhum programa foi escolhido.");
        var ab = Abertos();
        try
        {
            var alvo = ab.Where(x => nomes.Contains(x.P.ProcessName, StringComparer.OrdinalIgnoreCase)).ToList(); var faltam = nomes.Where(n => alvo.All(x => !x.P.ProcessName.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
            if (alvo.Count == 0) return new(false, "Já não estão abertos, ou são protegidos: " + string.Join(", ", faltam) + ".");
            var lista = string.Join(", ", alvo.Select(x => Descricao(x.Caminho)).Distinct());
            if (c.Simular) return new(true, "Simulação: fecharia " + lista + ".");
            c.P.Etapa("Pedindo para fechar", 10); foreach (var (p, _) in alvo) try { p.CloseMainWindow(); } catch (InvalidOperationException) { }
            static bool Vivo(Process p) { try { return !p.HasExited; } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; } }
            for (int i = 0; i < 16 && alvo.Any(x => Vivo(x.P)); i++) { c.P.Etapa("Esperando fechar", 10 + i * 5); await Task.Delay(500, c.Ct); }
            foreach (var (p, _) in alvo.Where(x => Vivo(x.P))) try { p.Kill(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            await Task.Delay(1000, c.Ct); var resto = alvo.Where(x => Vivo(x.P)).Select(x => Descricao(x.Caminho)).Distinct().ToList();
            return resto.Count == 0 ? new(true, "Fechados: " + lista + ".") : new(false, "Não fecharam: " + string.Join(", ", resto) + ".");
        }
        finally { foreach (var (p, _) in ab) p.Dispose(); }
    }

    /// <summary>Executáveis que mais falharam nos últimos 7 dias, pelo log do Windows.</summary>
    static List<(string Nome, string? Caminho, int N)> QueFalharam()
    {
        var d = new Dictionary<string, (string? C, int N)>(StringComparer.OrdinalIgnoreCase);
        const string x = "*[System[((Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002)) and TimeCreated[timediff(@SystemTime) <= 604800000]]]";
        using var rd = new EventLogReader(new EventLogQuery("Application", PathType.LogName, x) { ReverseDirection = true });
        for (int n = 0; n < 500 && rd.ReadEvent(TimeSpan.FromSeconds(5)) is { } e; n++) using (e)
        {
            var v = e.Properties.Select(p => Convert.ToString(p.Value) ?? "").ToList(); if (v.Count == 0 || v[0] == "") continue;
            var c = v.FirstOrDefault(s => s.EndsWith("\\" + v[0], StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(s)); var a = d.GetValueOrDefault(v[0]); d[v[0]] = (a.C ?? c, a.N + 1);
        }
        return d.OrderByDescending(p => p.Value.N).Take(3).Select(p => (p.Key, p.Value.C, p.Value.N)).ToList();
    }
    static string? Winget()
    {
        var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"); if (File.Exists(alias)) return alias;
        // Elevado com outra conta, o atalho do usuário não existe; o programa em si fica na pasta dos aplicativos.
        try { return Directory.GetDirectories(Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"), "Microsoft.DesktopAppInstaller_*__8wekyb3d8bbwe").Select(d => Path.Combine(d, "winget.exe")).LastOrDefault(File.Exists); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    public static async Task<Saida> Atualizar(Contexto c)
    {
        var l = QueFalharam(); if (l.Count == 0) return new(true, "Nenhum programa falhou nos últimos 7 dias.", Fez: false);
        var feitos = new List<string>(); var nao = new List<string>(); var saidas = new List<object>(); var wg = Winget();
        foreach (var (nome, caminho, _) in l)
        {
            c.Ct.ThrowIfCancellationRequested();
            if (caminho == null || !File.Exists(caminho)) { nao.Add($"{nome}: não está mais instalado neste caminho"); continue; }
            if (caminho.StartsWith(Ambiente.PastaWindows, StringComparison.OrdinalIgnoreCase)) { nao.Add($"{nome}: faz parte do Windows; use Reparar o Windows"); continue; }
            var info = FileVersionInfo.GetVersionInfo(caminho); var prod = (info.ProductName ?? "").Trim(); if (prod.Length < 3) { nao.Add($"{nome}: sem nome de produto para procurar"); continue; }
            if (wg == null) { nao.Add($"{prod}: o instalador do Windows (winget) não existe neste computador"); continue; }
            if (c.Simular) { feitos.Add(prod); continue; }
            c.P.Etapa("Procurando atualização de " + prod);
            var (cod, txt) = await Processo.Rodar(wg, ["upgrade", "--name", prod, "--silent", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity"], c.Ct, c.P, _ => { }, TimeSpan.FromMinutes(15));
            saidas.Add(new { programa = prod, codigo = $"0x{cod:X8}", saida = txt.Length > 600 ? txt[^600..] : txt });
            if (cod == 0) feitos.Add(prod); else nao.Add(prod + (unchecked((uint)cod) switch { 0x8A15002B => ": já está na versão mais nova", 0x8A150014 => ": não está no catálogo do Windows; atualize pelo próprio programa", _ => $": não atualizou (código 0x{cod:X8})" }));
        }
        var msg = (feitos.Count > 0 ? (c.Simular ? "Simulação: procuraria atualização de " : "Atualizado: ") + string.Join(", ", feitos) + ". " : "") + (nao.Count > 0 ? string.Join(". ", nao) + "." : "");
        return new(feitos.Count > 0 || c.Simular, msg.Trim(), Dados: saidas.Count > 0 ? saidas : null, Fez: feitos.Count > 0);
    }
}
