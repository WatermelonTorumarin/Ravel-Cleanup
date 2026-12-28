using System.Diagnostics;
using System.Runtime.InteropServices;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Coleta;

/// <summary>Placa-mãe e bateria: não dá para testar o circuito, então mede tensões, ventoinhas e carga com o processador trabalhando.</summary>
public static class TestePecas
{
    [StructLayout(LayoutKind.Sequential)] struct Energia { public byte Tomada, Bateria, Pct, Economia; public int Segundos, Total; }
    [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out Energia e);
    /// <summary>128 = sem bateria; 255 = o Windows não sabe.</summary>
    public static bool TemBateria() => GetSystemPowerStatus(out var e) && (e.Bateria & 128) == 0;

    public static async Task<Resultado> PlacaMae(Sensores sensores, DriverTemporario drv, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "teste-placa-mae" }; var m = Testes.Medidas(r); var tens = new Dictionary<string, List<double>>(); var vent = new Dictionary<string, List<double>>();
        double? tj = Sensores.TjMax(sensores.Ler()), temp = null; using var parar = CancellationTokenSource.CreateLinkedTokenSource(ct); List<Thread> th = [];
        const int parado = 4, carga = 9;
        try
        {
            for (int i = 0; i < parado + carga; i++)
            {
                if (i == parado) th = Testes.CargaTotal(parar.Token, (_, _) => { });
                p.Etapa(i < parado ? "Lendo tensões em repouso" : "Lendo tensões com o processador trabalhando", 100.0 * i / (parado + carga)); await Task.Delay(900, ct); var l = sensores.Ler(); temp = Sensores.TempCpu(l);
                foreach (var s in l.Where(s => s.TipoHardware is "Motherboard" or "SuperIO" or "EmbeddedController" or "Cooler" && s.Valor != null))
                    if (s.Tipo == "Voltage") (tens.TryGetValue(s.Nome, out var a) ? a : tens[s.Nome] = []).Add(s.Valor!.Value); else if (s.Tipo == "Fan") (vent.TryGetValue(s.Nome, out var b) ? b : vent[s.Nome] = []).Add(s.Valor!.Value);
                if (Linha(tens, 12) is { } v) p.Vivo("12 V", $"{Testes.T(v[^1], 2)} V"); if (vent.Values.Select(x => x[^1]).DefaultIfEmpty(0).Max() is > 0 and var g) p.Vivo("Ventoinha", $"{Testes.T(g)} RPM"); if (temp is { } t) p.Vivo("Processador", $"{t:0} °C");
                if (Quente(r, temp, tj)) break;
            }
        }
        finally { parar.Cancel(); foreach (var t in th) t.Join(3000); }
        var fora = new List<string>();
        foreach (var (nome, nominal) in new[] { ("12 V", 12.0), ("5 V", 5.0), ("3,3 V", 3.3) })
            if (Linha(tens, nominal) is { } v)
            {
                // Longe demais do valor é leitura mal calibrada do chip, não fonte ruim: o computador nem ligaria.
                double lo = v.Min(), hi = v.Max(); if (lo < nominal * 0.85 || hi > nominal * 1.15) continue; bool ruim = lo < nominal * 0.95 || hi > nominal * 1.05; if (ruim) fora.Add($"{nome} entre {Testes.T(lo, 2)} e {Testes.T(hi, 2)} V");
                m.Add(new($"Linha de {nome}", lo == hi ? $"{Testes.T(lo, 2)} V" : $"{Testes.T(lo, 2)} a {Testes.T(hi, 2)} V", $"normal: {Testes.T(nominal * .95, 2)} a {Testes.T(nominal * 1.05, 2)} V", ruim));
            }
        if (fora.Count > 0) r.Achar("teste-placa-tensao", Estado.Atencao, "Fonte fora da faixa de tensão", string.Join("; ", fora) + ".", "Conferir a fonte com um multímetro ou testar com outra.");
        foreach (var (n, v) in vent.Where(x => x.Value.Max() > 0).Take(3)) m.Add(new(n.Replace("CPU Fan", "Ventoinha do processador").Replace("System Fan", "Ventoinha do gabinete"), $"{Testes.T(v.Max())} RPM"));
        if (vent.Count > 0 && vent.Values.All(v => v.Max() == 0) && vent.Keys.Any(k => k.Contains("CPU", StringComparison.OrdinalIgnoreCase)) && temp >= 60) r.Achar("teste-placa-ventoinha", Estado.Atencao, "Nenhuma ventoinha girando", $"O processador chegou a {temp:0} °C e a placa não registrou rotação.", "Abrir e conferir se a ventoinha do processador gira e está ligada na placa.");
        p.Etapa("Conferindo os dispositivos", 97);
        int antes = r.Limitacoes.Count; var disp = Wmi.Tentar(r, "Dispositivos", "SELECT Name,DeviceID,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0").Where(x => x.Num("ConfigManagerErrorCode") is not (22 or 45)).ToList();
        bool viu = r.Limitacoes.Count == antes; if (viu) m.Add(new("Dispositivos com erro", Testes.T(disp.Count), null, disp.Count > 0)); r.Dados["dispositivosComErro"] = disp.Select(x => new { nome = x.Texto("Name"), codigo = x.Num("ConfigManagerErrorCode") }).ToList();
        if (disp.Count > 0) r.Achados.Add(new("dispositivos-erro", "windows", Estado.Atencao, Texto.N(disp.Count, "dispositivo com erro de driver", "dispositivos com erro de driver"), string.Join("; ", disp.Take(4).Select(x => $"{x.Texto("Name") ?? x.Texto("DeviceID")} (código {x.Num("ConfigManagerErrorCode")})")), "Redetectar os dispositivos ou buscar o driver."));
        r.Dados["tensoes"] = tens.ToDictionary(x => x.Key, x => new { minimo = Math.Round(x.Value.Min(), 3), maximo = Math.Round(x.Value.Max(), 3) }); r.Dados["ventoinhas"] = vent.ToDictionary(x => x.Key, x => x.Value.Max());
        bool leu = m.Any(x => x.Nome.StartsWith("Linha")) || vent.Values.Any(v => v.Max() > 0);
        if (!leu) r.Limitacoes.Add("Tensões e ventoinhas: " + (drv.Disponivel ? "esta placa não informa." : "o driver de leitura não carregou."));
        // Muitas placas de marca não informam tensão. Dispositivos conferidos já contam como teste, e a falta aparece à parte.
        return ConcluirPlaca(r, viu, leu);
    }
    /// <summary>Perto do limite do processador, a carga para e o calor vira achado. O componente é o do teste do processador, que limpa o achado quando roda de novo.</summary>
    internal static bool Quente(Resultado r, double? temp, double? tj)
    {
        if (!(temp >= (tj ?? 98) - 3)) return false;
        r.Achados.Add(new("teste-cpu-quente", "teste-processador", Estado.Critico, "Superaquecimento sob carga", $"Chegou a {temp:0} °C; o teste foi interrompido por segurança.", "Limpar o cooler e trocar a pasta térmica.")); return true;
    }
    internal static Resultado ConcluirPlaca(Resultado r, bool viu, bool leu) => r.Concluir(viu, leu ? "Tensões, ventoinhas e dispositivos normais." : "Nenhum dispositivo com erro. Esta placa não informa tensões.");
    internal static Resultado ConcluirBateria(Resultado r, bool capacidade, bool mediu, string carga = "Carga normal.") => r.Concluir(mediu, capacidade ? carga : carga + " O computador não informa a capacidade.");
    static List<double>? Linha(Dictionary<string, List<double>> t, double v) { var n = v switch { 12 => new[] { "+12V", "12V", "+12 V" }, 5 => ["+5V", "5V", "+5 V"], _ => ["+3.3V", "3.3V", "+3.3 V", "3VCC", "+3V"] }; return t.FirstOrDefault(x => n.Contains(x.Key, StringComparer.OrdinalIgnoreCase)).Value; }

    record Estado0(bool Tomada, bool Carregando, double? CargaMw, double? GastoMw, double? Resta, double? Volts);
    static Estado0? LerBateria()
    {
        var l = Wmi.Consultar("SELECT PowerOnline,Charging,ChargeRate,DischargeRate,RemainingCapacity,Voltage FROM BatteryStatus WHERE Voltage > 0", @"root\wmi", 8); if (l.Count == 0) return null;
        // 0x80000000 é o "não sei" dos fabricantes.
        double? S(string n) { var v = l.Select(x => x.Num(n)).Where(x => x is >= 0 and < 1_000_000).ToList(); return v.Count == 0 ? null : v.Sum(); }
        return new(l.Any(x => x["PowerOnline"] is true), l.Any(x => x["Charging"] is true), S("ChargeRate"), S("DischargeRate"), S("RemainingCapacity"), l[0].Num("Voltage") / 1000);
    }
    public static async Task<Resultado> Bateria(bool completo, Resultado leitura, Sensores sensores, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "teste-bateria" }; var m = Testes.Medidas(r); int seg = completo ? 40 : 15; var l = new List<(Estado0 E, byte Pct)>(); List<Thread> th = []; using var parar = CancellationTokenSource.CreateLinkedTokenSource(ct); var sw = Stopwatch.StartNew(); string? erro = null; double? tj = Sensores.TjMax(sensores.Ler());
        try
        {
            while (sw.Elapsed.TotalSeconds < seg)
            {
                try { if (LerBateria() is { } e) { GetSystemPowerStatus(out var g); l.Add((e, g.Pct)); } else { erro ??= "o Windows não informa os dados da bateria"; break; } } catch (Exception e) when (e is not OperationCanceledException) { erro = e.Message.Trim(); break; }
                var u = l[^1]; bool naBateria = !u.E.Tomada;
                // Na bateria, põe carga: célula ruim mostra queda brusca quando o consumo sobe.
                if (naBateria && th.Count == 0 && sw.Elapsed.TotalSeconds > 3) th = Testes.CargaTotal(parar.Token, (_, _) => { });
                p.Etapa(naBateria ? "Medindo o consumo na bateria" : "Medindo a carga na tomada", 100 * sw.Elapsed.TotalSeconds / seg); if (u.Pct <= 100) p.Vivo("Carga", $"{u.Pct}%"); if ((naBateria ? u.E.GastoMw : u.E.CargaMw) is > 0 and var w) p.Vivo(naBateria ? "Consumo" : "Recebendo", $"{Testes.T(w / 1000, 1)} W"); if (u.E.Volts is { } v) p.Vivo("Tensão", $"{Testes.T(v, 1)} V");
                if (naBateria && u.Pct < 8 || th.Count > 0 && Quente(r, Sensores.TempCpu(sensores.Ler()), tj)) break; await Task.Delay(th.Count > 0 ? 900 : 1500, ct);
            }
        }
        finally { parar.Cancel(); foreach (var t in th) t.Join(3000); }
        double? saude = leitura.Destaques.GetValueOrDefault("saudePct") as double?;
        if (saude is { } s) m.Add(new("Capacidade", $"{Testes.T(s)}% da original", "troca recomendada abaixo de 40%", s < 65, s, 40)); if (leitura.Destaques.GetValueOrDefault("ciclos") is double c and > 0) m.Add(new("Ciclos de carga", Testes.T(c)));
        if (erro != null) r.Limitacoes.Add($"Carga e consumo: {erro}.");
        if (l.Count > 0)
        {
            var a = l[0]; var z = l[^1]; if (z.Pct <= 100) m.Add(new("Carga agora", $"{z.Pct}%", z.E.Tomada ? "na tomada" : "fora da tomada", Barra: z.Pct));
            if (z.E.Tomada && l.All(x => x.E.Tomada && !x.E.Carregando && x.E.CargaMw is null or 0) && z.Pct < 55) r.Achar("teste-bateria-nao-carrega", Estado.Atencao, "Bateria não está carregando", $"Na tomada, parada em {z.Pct}%.", "Conferir o carregador e o conector. Alguns notebooks têm um limite de carga no programa do fabricante.");
            if (!z.E.Tomada && a.Pct <= 100 && a.Pct - z.Pct >= 5) r.Achar("teste-bateria-cai", Estado.Atencao, "Carga da bateria cai de repente", $"Caiu de {a.Pct}% para {z.Pct}% em {sw.Elapsed.TotalSeconds:0} segundos de uso.", "Trocar a bateria.");
            if (l.Max(x => x.E.GastoMw) is > 0 and var g) { m.Add(new("Consumo com o processador no máximo", $"{Testes.T(g / 1000, 1)} W")); if (l.Take(2).Average(x => x.E.GastoMw) is > 0 and var rep && z.E.Resta is { } resta) m.Add(new("Duração estimada", $"{Testes.T(resta / rep, 1)} h", "no consumo do início do teste")); }
            if (l.Max(x => x.E.CargaMw) is > 0 and var k) m.Add(new("Recebendo da tomada", $"{Testes.T(k / 1000, 1)} W"));
        }
        // Na tomada e parada, só dá para dizer que está bem se já estiver carregada.
        bool entrega = l.Any(x => x.E.GastoMw > 0), recebe = l.Any(x => x.E.CargaMw > 0), cheia = l.Count > 0 && l[^1] is { E.Tomada: true, Pct: >= 55 and <= 100 };
        if (!entrega && !recebe && !cheia && erro == null) r.Limitacoes.Add("Carga e consumo: o Windows não informa quanto a bateria recebe ou entrega.");
        return ConcluirBateria(r, saude != null, entrega || recebe || cheia, (saude >= 65 ? "Capacidade boa. " : "") + (entrega ? "Entrega energia normalmente." : recebe ? "Recebe carga normalmente." : $"Carregada em {(l.Count > 0 ? l[^1].Pct : 0)}%."));
    }
}
