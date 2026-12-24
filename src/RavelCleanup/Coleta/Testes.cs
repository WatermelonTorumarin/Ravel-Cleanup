using System.Diagnostics;
using System.Security.Cryptography;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Coleta;

public static class Testes
{
    /// <summary>Um bloco com resultado determinístico: ponto flutuante + SHA-256. Qualquer diferença é erro de cálculo.</summary>
    static ulong Bloco(byte[] buf)
    {
        double x = 1.000001; for (int i = 1; i < 60_000; i++) x = Math.Sqrt(x * 1.0000003 + i) / 1.0000001;
        Span<byte> h = stackalloc byte[32]; SHA256.HashData(buf, h);
        for (int i = 0; i < 60; i++) SHA256.HashData(h, h);
        return BitConverter.ToUInt64(h) ^ BitConverter.DoubleToUInt64Bits(x);
    }

    public static async Task<Resultado> Cpu(int segundos, Sensores sensores, DriverTemporario drv, IProgresso p, CancellationToken ct)
    {
        segundos = Math.Clamp(segundos, 10, 60);
        var r = new Resultado { Componente = "teste-processador" }; var buf = new byte[64 * 1024]; new Random(42).NextBytes(buf);
        p.Etapa("Medindo um núcleo", 2);
        ulong certo = Bloco(buf); var l0 = sensores.Ler(); double? tj = Sensores.TjMax(l0), tIni = Sensores.TempCpu(l0); double limite = (tj ?? 98) - 3;
        var sw = Stopwatch.StartNew(); long um = 0, errosUm = 0; await Task.Run(() => { while (sw.ElapsedMilliseconds < 3000) { ct.ThrowIfCancellationRequested(); if (Bloco(buf) != certo) errosUm++; um++; } }, ct);
        double pts1 = um / sw.Elapsed.TotalSeconds;
        using var parar = CancellationTokenSource.CreateLinkedTokenSource(ct); long total = 0, erros = errosUm;
        sw.Restart();
        var th = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => { var t = new Thread(() => { while (!parar.IsCancellationRequested) { if (Bloco(buf) != certo) Interlocked.Increment(ref erros); Interlocked.Increment(ref total); } }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; t.Start(); return t; }).ToList();
        var serie = new List<(double S, double? T, double? Perf, double Taxa)>(); bool abortou = false; long ant = 0; double antS = 0;
        try
        {
            while (sw.Elapsed.TotalSeconds < segundos)
            {
                await Task.Delay(900, ct); var t = Sensores.TempCpu(sensores.Ler()); double? perf = null; try { perf = Processador.MedirDesempenho()?.PctDesempenho; } catch { }
                double s = sw.Elapsed.TotalSeconds; long n = Interlocked.Read(ref total); serie.Add((Math.Round(s, 1), t, perf, (n - ant) / (s - antS))); ant = n; antS = s;
                p.Etapa($"Testando todos os núcleos{(t is { } v ? $" — {v:0} °C" : "")}", 10 + 88 * s / segundos);
                if (t >= limite) { abortou = true; break; }
            }
        }
        finally { parar.Cancel(); foreach (var t in th) t.Join(3000); }
        double dur = sw.Elapsed.TotalSeconds, ptsN = total / dur; double? tMax = serie.Max(x => x.T);
        // Descarta a primeira amostra (aceleração) e compara início com fim.
        var uteis = serie.Skip(1).ToList(); double? ini = uteis.Count >= 6 ? uteis.Take(3).Average(x => x.Taxa) : null, fim = uteis.Count >= 6 ? uteis.TakeLast(3).Average(x => x.Taxa) : null, queda = ini > 0 ? Math.Round(100 * (1 - fim!.Value / ini.Value), 1) : null; var perfFim = uteis.TakeLast(3).Average(x => x.Perf);
        r.Dados["amostras"] = serie.Select(x => new { segundo = x.S, temperaturaC = x.T, desempenhoPct = x.Perf, blocosPorSegundo = Math.Round(x.Taxa) }).ToList();
        r.Destaques["pontosUmNucleo"] = Math.Round(pts1); r.Destaques["pontosTodosNucleos"] = Math.Round(ptsN); r.Destaques["ganhoMultinucleo"] = Math.Round(ptsN / pts1, 1); r.Destaques["temperaturaInicialC"] = tIni; r.Destaques["temperaturaMaximaC"] = tMax; r.Destaques["errosDeCalculo"] = erros; r.Destaques["quedaDeDesempenhoPct"] = queda; r.Destaques["interrompidoPorTemperatura"] = abortou;
        if (erros > 0) r.Achar("teste-cpu-erro", Estado.Critico, "Processador errou cálculos", Texto.N(erros, "resultado incorreto", "resultados incorretos") + " sob carga.", "Remover overclock, conferir temperatura; se persistir, processador, memória ou fonte com defeito.");
        if (abortou) r.Achar("teste-cpu-quente", Estado.Critico, "Superaquecimento sob carga", $"Chegou a {tMax:0} °C em {dur:0} s; o teste foi interrompido por segurança.", "Limpar o cooler e trocar a pasta térmica.");
        else if (tMax >= limite - 8) r.Achar("teste-cpu-morno", Estado.Atencao, "Temperatura alta sob carga", $"Máxima de {tMax:0} °C.", "Limpar o cooler e as entradas de ar.");
        if (queda > 20 || perfFim < 90) r.Achar("teste-cpu-queda", Estado.Atencao, "Desempenho caiu durante o teste", $"Queda de {queda:0}%; clock final em {perfFim:0}% do base.", "Aquecimento, limite de energia ou notebook fora da tomada.");
        if (tMax == null) r.Limitacoes.Add("Sem temperatura (driver: " + drv.Situacao + "): o teste não pôde vigiar superaquecimento, só cálculos e desempenho.");
        r.Limitacoes.Add("Pontuação própria do Ravel-Cleanup; não é comparável à do CPU-Z.");
        return r.Concluir(tMax != null, $"Passou: máxima de {tMax:0} °C, sem erros de cálculo.");
    }

    public static async Task<Resultado> Ram(IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "teste-memoria" }; var livre = (long)Memoria.Uso().Livre;
        const int bloco = 32 << 20; int n = (int)Math.Clamp(livre / 3 / bloco, 1, Environment.Is64BitProcess ? 128 : 12);
        ulong[] padroes = [0, ulong.MaxValue, 0xAAAAAAAAAAAAAAAA, 0x5555555555555555]; long erros = 0; int feitos = 0, passadas = 0; var sw = Stopwatch.StartNew(); var limite = TimeSpan.FromSeconds(60);
        p.Etapa($"Reservando {n * 32} MB", 2);
        var blocos = new List<ulong[]>(); try { for (int i = 0; i < n; i++) blocos.Add(GC.AllocateUninitializedArray<ulong>(bloco / 8)); } catch (OutOfMemoryException) { if (blocos.Count == 0) throw; }
        await Task.Run(() =>
        {
            for (int k = 0; k <= padroes.Length && sw.Elapsed < limite; k++)
            {
                var kk = k; var op = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
                // A última passada grava um valor diferente por posição, para pegar erros de endereçamento.
                Parallel.For(0, blocos.Count, op, i => { var b = blocos[i]; if (kk < padroes.Length) Array.Fill(b, padroes[kk]); else for (int j = 0; j < b.Length; j++) b[j] = ((ulong)i << 40 | (uint)j) * 0x9E3779B97F4A7C15; });
                Parallel.For(0, blocos.Count, op, i =>
                {
                    var b = blocos[i]; long e = 0;
                    if (kk < padroes.Length) { var x = padroes[kk]; for (int j = 0; j < b.Length; j++) if (b[j] != x) e++; } else for (int j = 0; j < b.Length; j++) if (b[j] != ((ulong)i << 40 | (uint)j) * 0x9E3779B97F4A7C15) e++;
                    Interlocked.Add(ref erros, e); p.Etapa($"Testando {blocos.Count * 32} MB de memória", 5 + 93.0 * Interlocked.Increment(ref feitos) / (blocos.Count * (padroes.Length + 1)));
                });
                passadas++;
            }
        }, ct);
        var mb = blocos.Count * 32; blocos.Clear(); GC.Collect();
        r.Destaques["testadoMB"] = mb; r.Destaques["passadas"] = passadas; r.Destaques["erros"] = erros; r.Destaques["segundos"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
        if (erros > 0) r.Achar("teste-ram-erro", Estado.Critico, "Memória com defeito", Texto.N(erros, "posição devolveu", "posições devolveram") + " valor errado.", "Testar um módulo por vez e trocar o defeituoso.", "memoria-diagnostico-agendar");
        r.Limitacoes.Add($"Testou só {mb} MB da memória livre. Para testar tudo, agende o Diagnóstico de Memória do Windows.");
        return r.Concluir(passadas == padroes.Length + 1, $"Nenhum erro em {mb} MB testados.");
    }
}
