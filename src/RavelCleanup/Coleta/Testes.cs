using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Coleta;

/// <summary>Uma medida do teste, já em texto. Barra e Marca vão de 0 a 100: o valor e o ponto a partir do qual preocupa.</summary>
public record Medida(string Nome, string Valor, string? Referencia = null, bool Ruim = false, double? Barra = null, double? Marca = null, string? Grupo = null);

/// <summary>Testes de carga do processador e da memória. Os de disco, vídeo, placa-mãe e bateria ficam em arquivos próprios.</summary>
public static class Testes
{
    public static string T(double v, int casas = 0) => v.ToString("N" + casas, System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
    public static List<Medida> Medidas(Resultado r) { if (r.Dados.GetValueOrDefault("medidas") is List<Medida> l) return l; r.Dados["medidas"] = l = []; return l; }

    /// <summary>
    /// Conta com resposta conhecida, como no Prime95: ponto flutuante escalar, vetorial e SHA-256.
    /// Só usa operações IEEE exatas, então o resultado é o mesmo em qualquer processador; qualquer diferença é erro de cálculo.
    /// </summary>
    internal static ulong Bloco(byte[] buf)
    {
        double x = 1.000001; for (int i = 1; i < 30_000; i++) x = Math.Sqrt(x * 1.0000003 + i) / 1.0000001;
        Vector256<double> m = Vector256.Create(0.9999991), a = Vector256.Create(1.5, 2.25, 0.75, 3.125), v0 = a, v1 = a + a, v2 = a * m, v3 = m;
        for (int i = 0; i < 60_000; i++) { v0 = v0 * m + a; v1 = v1 * m + v0; v2 = v2 * m + a; v3 = v3 * m + v2; }
        var s = (v0 + v1 + v2 + v3).AsUInt64(); ulong f = s[0] ^ s[1] ^ s[2] ^ s[3];
        Span<byte> h = stackalloc byte[32]; SHA256.HashData(buf, h);
        for (int i = 0; i < 60; i++) SHA256.HashData(h, h);
        return BitConverter.ToUInt64(h) ^ BitConverter.DoubleToUInt64Bits(x) ^ f;
    }
    internal const ulong Certo = 0x1F561AEEEDBEE80EUL;
    internal static byte[] Entrada() { var b = new byte[64 * 1024]; new Random(42).NextBytes(b); return b; }

    [DllImport("kernel32")] static extern nint GetCurrentThread();
    [DllImport("kernel32")] static extern nuint SetThreadAffinityMask(nint t, nuint m);
    /// <summary>Uma thread presa em cada núcleo, com prioridade abaixo do normal para a janela continuar respondendo.</summary>
    internal static List<Thread> CargaTotal(CancellationToken ct, Action<int, bool> aoTerminarBloco)
    {
        var buf = Entrada(); int n = Environment.ProcessorCount; bool prender = n <= nint.Size * 8;
        return Enumerable.Range(0, n).Select(i => { var t = new Thread(() => { if (prender) SetThreadAffinityMask(GetCurrentThread(), (nuint)1 << i); while (!ct.IsCancellationRequested) aoTerminarBloco(i, Bloco(buf) == Certo); }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; t.Start(); return t; }).ToList();
    }

    public static async Task<Resultado> Cpu(int segundos, Sensores sensores, DriverTemporario drv, IProgresso p, CancellationToken ct)
    {
        segundos = Math.Clamp(segundos, 10, 300);
        var r = new Resultado { Componente = "teste-processador" }; var buf = Entrada();
        p.Etapa("Medindo um núcleo", 2);
        var l0 = sensores.Ler(); double? tj = Sensores.TjMax(l0), tIni = Sensores.TempCpu(l0); double limite = (tj ?? 98) - 3;
        var sw = Stopwatch.StartNew(); long um = 0, errosUm = 0; await Task.Run(() => { while (sw.ElapsedMilliseconds < 3000) { ct.ThrowIfCancellationRequested(); if (Bloco(buf) != Certo) errosUm++; um++; } }, ct);
        double pts1 = um / sw.Elapsed.TotalSeconds;
        using var parar = CancellationTokenSource.CreateLinkedTokenSource(ct); long total = 0, erros = errosUm; var porNucleo = new long[Environment.ProcessorCount];
        sw.Restart();
        var th = CargaTotal(parar.Token, (i, certo) => { if (!certo) { Interlocked.Increment(ref erros); Interlocked.Increment(ref porNucleo[i]); } Interlocked.Increment(ref total); });
        var serie = new List<(double S, double? T, double? Perf, double Taxa)>(); bool abortou = false; long ant = 0; double antS = 0; double? mhz = null;
        try
        {
            while (sw.Elapsed.TotalSeconds < segundos)
            {
                await Task.Delay(900, ct); var t = Sensores.TempCpu(sensores.Ler()); double? perf = null; try { var d = Processador.MedirDesempenho(); perf = d?.PctDesempenho; mhz = d?.Mhz ?? mhz; } catch { }
                double s = sw.Elapsed.TotalSeconds; long n = Interlocked.Read(ref total); serie.Add((Math.Round(s, 1), t, perf, (n - ant) / (s - antS))); ant = n; antS = s;
                p.Etapa("Todos os núcleos no máximo", 10 + 88 * s / segundos);
                if (t is { } v) p.Vivo("Temperatura", $"{v:0} °C"); if (mhz is { } c) p.Vivo("Velocidade", $"{T(c / 1000, 2)} GHz"); p.Vivo("Erros de cálculo", T(Interlocked.Read(ref erros)));
                if (t >= limite) { abortou = true; break; }
            }
        }
        finally { parar.Cancel(); foreach (var t in th) t.Join(3000); }
        double dur = sw.Elapsed.TotalSeconds, ptsN = total / dur; double? tMax = serie.Max(x => x.T);
        // Descarta a primeira amostra (aceleração) e compara início com fim.
        var uteis = serie.Skip(1).ToList(); double? ini = uteis.Count >= 6 ? uteis.Take(3).Average(x => x.Taxa) : null, fim = uteis.Count >= 6 ? uteis.TakeLast(3).Average(x => x.Taxa) : null, queda = ini > 0 ? Math.Round(Math.Max(0, 100 * (1 - fim!.Value / ini.Value)), 1) : null; var perfFim = uteis.TakeLast(3).Average(x => x.Perf);
        r.Dados["amostras"] = serie.Select(x => new { segundo = x.S, temperaturaC = x.T, desempenhoPct = x.Perf, blocosPorSegundo = Math.Round(x.Taxa) }).ToList();
        r.Destaques["pontosUmNucleo"] = Math.Round(pts1); r.Destaques["pontosTodosNucleos"] = Math.Round(ptsN); r.Destaques["ganhoMultinucleo"] = Math.Round(ptsN / pts1, 1); r.Destaques["temperaturaInicialC"] = tIni; r.Destaques["temperaturaMaximaC"] = tMax; r.Destaques["errosDeCalculo"] = erros; r.Destaques["quedaDeDesempenhoPct"] = queda; r.Destaques["interrompidoPorTemperatura"] = abortou;
        var m = Medidas(r);
        m.Add(new("Cálculos errados", T(erros), $"{T(total + um)} conferidos", erros > 0));
        if (tMax is { } mx) m.Add(new("Temperatura máxima", $"{mx:0} °C", $"limite de {tj ?? 98:0} °C", mx >= limite - 8, Math.Min(100, 100 * mx / (tj ?? 98)), 100 * (limite - 8) / (tj ?? 98)));
        if (mhz is { } fg) m.Add(new("Velocidade sob carga", $"{T(fg / 1000, 2)} GHz", perfFim is { } pf ? $"{T(pf)}% da velocidade base" : null, perfFim < 90));
        if (queda is { } q) m.Add(new("Queda durante o teste", $"{T(q)}%", "até 20% é normal", q > 20));
        if (erros > 0)
        {
            var maus = porNucleo.Select((n, i) => (n, i)).Where(x => x.n > 0).Select(x => (x.i + 1).ToString()).ToList();
            r.Achar("teste-cpu-erro", Estado.Critico, "Processador errou cálculos", Texto.N(erros, "resultado incorreto", "resultados incorretos") + " sob carga" + (maus.Count is > 0 and <= 4 ? $", no núcleo {string.Join(", ", maus)}" : "") + ".", "Remover overclock, conferir temperatura; se persistir, processador, memória ou fonte com defeito.");
        }
        if (abortou) r.Achar("teste-cpu-quente", Estado.Critico, "Superaquecimento sob carga", $"Chegou a {tMax:0} °C em {dur:0} s; o teste foi interrompido por segurança.", "Limpar o cooler e trocar a pasta térmica.");
        else if (tMax >= limite - 8) r.Achar("teste-cpu-morno", Estado.Atencao, "Temperatura alta sob carga", $"Máxima de {tMax:0} °C.", "Limpar o cooler e as entradas de ar.");
        if (queda > 20 || perfFim < 90) r.Achar("teste-cpu-queda", Estado.Atencao, "Desempenho caiu durante o teste", $"Queda de {queda:0}%; clock final em {perfFim:0}% do base.", "Aquecimento, limite de energia ou notebook fora da tomada.");
        var nucleos = Wmi.Tentar(r, "Núcleos", "SELECT NumberOfCores FROM Win32_Processor").Sum(x => x.Num("NumberOfCores") ?? 0); if (nucleos > 0) m.Add(new("Núcleos", T(nucleos), $"{T(ptsN / pts1, 1)}x mais rápido usando todos", nucleos <= 2));
        if (nucleos is 1 or 2) r.Achar("gargalo-cpu-nucleos", Estado.Atencao, "Processador com poucos núcleos", $"São só {T(nucleos)}: com vários programas abertos, um espera pelo outro.", "Deixar menos programas abertos ou planejar a troca do computador.");
        if (tMax == null) r.Limitacoes.Add("Sem temperatura (" + (drv.Disponivel ? "o processador não informa" : "o driver de leitura não carregou") + "): o teste não pôde vigiar superaquecimento, só cálculos e desempenho.");
        r.Limitacoes.Add("Pontuação própria do Ravel-Cleanup; não é comparável à do CPU-Z.");
        return r.Concluir(tMax != null, $"Passou: máxima de {tMax:0} °C, sem erros de cálculo.");
    }

    /* ---------- Memória ---------- */
    const int MB = 1 << 20; internal const int BlocoMem = 32 * MB; internal const long Itens = BlocoMem / 8;
    static ulong Mistura(ulong x) { x ^= x >> 30; x *= 0xBF58476D1CE4E5B9; x ^= x >> 27; x *= 0x94D049BB133111EB; return x ^ x >> 31; }

    internal static unsafe void Encher(ulong* b, ulong v) { var x = Vector256.Create(v); for (long i = 0; i < Itens; i += 4) x.Store(b + i); }
    /// <summary>Confere o valor antigo e grava o novo na mesma passada, subindo ou descendo os endereços ("moving inversions" do MemTest86).</summary>
    internal static unsafe long Trocar(ulong* b, ulong antigo, ulong? novo, bool descendo)
    {
        long e = 0; var a = Vector256.Create(antigo); var n = Vector256.Create(novo ?? 0);
        for (long k = 0; k < Itens; k += 4)
        {
            var q = b + (descendo ? Itens - 4 - k : k); if (!Vector256.EqualsAll(Vector256.Load(q), a)) for (int j = 0; j < 4; j++) if (q[j] != antigo) e++;
            if (novo != null) n.Store(q);
        }
        return e;
    }
    internal static unsafe long Unico(ulong* b, ulong semente, ulong inverter, bool gravar)
    {
        long e = 0; if (gravar) for (long i = 0; i < Itens; i++) b[i] = Mistura(semente + (ulong)i) ^ inverter; else for (long i = 0; i < Itens; i++) if (b[i] != (Mistura(semente + (ulong)i) ^ inverter)) e++; return e;
    }
    internal static unsafe void Copiar(ulong* b) => Buffer.MemoryCopy(b, b + Itens / 2, BlocoMem / 2, BlocoMem / 2);
    internal static unsafe long CopiaIgual(ulong* b, ulong semente) { long e = 0, h = Itens / 2; for (long i = 0; i < h; i++) if (b[h + i] != Mistura(semente + (ulong)i)) e++; return e; }
    /// <summary>Grava um padrão a cada 20 posições e o inverso no resto: não é afetado pelo cache ("modulo-20").</summary>
    internal static unsafe long Modulo20(ulong* b, ulong v, int desloc, bool gravar)
    {
        long e = 0; if (!gravar) { for (long i = desloc; i < Itens; i += 20) if (b[i] != v) e++; return e; }
        for (long i = desloc; i < Itens; i += 20) b[i] = v;
        for (int vez = 0; vez < 2; vez++) for (long i = 0; i < Itens; i++) if (i % 20 != desloc) b[i] = ~v;
        return 0;
    }
    static unsafe ulong Somar(ulong* b) { var s = Vector256<ulong>.Zero; for (long i = 0; i < Itens; i += 16) { s ^= Vector256.Load(b + i); s ^= Vector256.Load(b + i + 4); s ^= Vector256.Load(b + i + 8); s ^= Vector256.Load(b + i + 12); } return s[0] ^ s[1] ^ s[2] ^ s[3]; }
    /// <summary>Tempo de resposta: segue um caminho aleatório em que cada leitura depende da anterior.</summary>
    static unsafe double Latencia(ulong* b)
    {
        int n = BlocoMem / 64; var ordem = new int[n]; for (int i = 0; i < n; i++) ordem[i] = i; var rnd = new Random(7);
        for (int i = n - 1; i > 0; i--) { int j = rnd.Next(i); (ordem[i], ordem[j]) = (ordem[j], ordem[i]); }
        for (int i = 0; i < n; i++) b[(long)i * 8] = (ulong)ordem[i] * 8;
        ulong x = 0; for (int i = 0; i < 100_000; i++) x = b[x]; const int voltas = 1_500_000; var sw = Stopwatch.StartNew(); for (int i = 0; i < voltas; i++) x = b[x]; var ns = sw.Elapsed.TotalNanoseconds / voltas; GC.KeepAlive(x); return ns;
    }

    public static async Task<Resultado> Ram(IProgresso p, CancellationToken ct, bool completo = false)
    {
        var r = new Resultado { Componente = "teste-memoria" }; var u = Memoria.Uso(); double livre = u.Livre;
        // Sempre sobra memória para o Windows não precisar usar o disco no lugar dela.
        int n = (int)Math.Clamp(Math.Min(livre * (completo ? 0.8 : 0.5), livre - 1024.0 * MB) / BlocoMem, 1, !Environment.Is64BitProcess ? 12 : completo ? 4096 : 128);
        p.Etapa($"Reservando {T(n * 32 / 1024.0, 1)} GB", 1);
        long erros = 0; int rodadas = 0; var sw = Stopwatch.StartNew(); var limite = TimeSpan.FromSeconds(completo ? 180 : 60); double gbs = 0, ns = 0; bool inteira = false; var blocos = new List<nint>();
        try
        {
            await Task.Run(() =>
            {
                unsafe { for (int i = 0; i < n; i++) { try { blocos.Add((nint)NativeMemory.AlignedAlloc(BlocoMem, 4096)); } catch (OutOfMemoryException) { if (blocos.Count == 0) throw; break; } } }
                var op = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount * 3 / 4) };
                unsafe { Parallel.For(0, blocos.Count, op, i => Encher((ulong*)blocos[i], 0)); }
                p.Etapa("Medindo a velocidade", 4);
                unsafe
                {
                    int k = Math.Min(blocos.Count, 32); ulong lixo = 0; var todos = new ParallelOptions { CancellationToken = ct };
                    for (int v = 0; v < 10; v++) { var t = Stopwatch.StartNew(); Parallel.For(0, k, todos, i => Interlocked.And(ref lixo, Somar((ulong*)blocos[i]))); gbs = Math.Max(gbs, k * (double)BlocoMem / t.Elapsed.TotalSeconds / 1e9); }
                    ns = Latencia((ulong*)blocos[0]);
                }
                p.Vivo("Leitura", $"{T(gbs, 1)} GB/s"); p.Vivo("Erros", "0");
                do
                {
                    var rod = (ulong)rodadas; long antes = erros;
                    unsafe
                    {
                        var passos = new List<(string Nome, Func<int, long> F)>(); ulong S(int i) => Mistura(((ulong)i << 32) + rod * 977 + 1) | 1;
                        // Endereço: cada posição recebe um valor só dela, para pegar linhas de endereço trocadas.
                        passos.Add(("Conferindo os endereços", i => Unico((ulong*)blocos[i], S(i), 0, true))); passos.Add(("Conferindo os endereços", i => Unico((ulong*)blocos[i], S(i), 0, false)));
                        ulong anda = 0x0101010101010101UL << (int)(rod % 8);
                        foreach (var x in new[] { 0UL, 0x5555555555555555UL, anda })
                        {
                            passos.Add(("Virando todos os bits", i => { Encher((ulong*)blocos[i], x); return 0; })); passos.Add(("Virando todos os bits", i => Trocar((ulong*)blocos[i], x, ~x, false)));
                            passos.Add(("Virando todos os bits", i => Trocar((ulong*)blocos[i], ~x, x, true))); passos.Add(("Virando todos os bits", i => Trocar((ulong*)blocos[i], x, null, false)));
                        }
                        passos.Add(("Gravando dados aleatórios", i => Unico((ulong*)blocos[i], S(i) ^ 0x9E3779B9, ulong.MaxValue, true))); passos.Add(("Relendo dados aleatórios", i => Unico((ulong*)blocos[i], S(i) ^ 0x9E3779B9, ulong.MaxValue, false)));
                        passos.Add(("Copiando blocos", i => Unico((ulong*)blocos[i], S(i), 0, true))); passos.Add(("Copiando blocos", i => { Copiar((ulong*)blocos[i]); return 0; })); passos.Add(("Copiando blocos", i => CopiaIgual((ulong*)blocos[i], S(i))));
                        int d = (int)(rod * 7 % 20); passos.Add(("Testando posições vizinhas", i => Modulo20((ulong*)blocos[i], anda, d, true))); passos.Add(("Testando posições vizinhas", i => Modulo20((ulong*)blocos[i], anda, d, false)));
                        int feitos = 0, tudo = passos.Count * blocos.Count; bool parou = false;
                        foreach (var (nome, f) in passos)
                        {
                            // A primeira rodada tem o dobro do tempo: sem ela inteira, não há resultado.
                            if (sw.Elapsed > limite * (rod == 0 ? 2 : 1)) { parou = true; break; }
                            Parallel.For(0, blocos.Count, op, i => { var e = f(i); if (e > 0) p.Vivo("Erros", T(Interlocked.Add(ref erros, e))); var fr = Interlocked.Increment(ref feitos) / (double)tudo; p.Etapa(nome, 5 + 94 * (completo ? Math.Min(0.99, sw.Elapsed / limite) : fr)); });
                        }
                        inteira |= !parou; if (!parou) rodadas++;
                    }
                } while (completo && sw.Elapsed < limite && erros == 0);
            }, ct);
        }
        finally { unsafe { foreach (var b in blocos) NativeMemory.AlignedFree((void*)b); } }
        double mb = blocos.Count * 32; var mods = Wmi.Tentar(r, "Módulos", "SELECT Capacity,ConfiguredClockSpeed,SMBIOSMemoryType FROM Win32_PhysicalMemory"); var slots = Wmi.Tentar(r, "Slots", "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray WHERE Use=3").Sum(a => a.Num("MemoryDevices") ?? 0);
        double total = u.Total / 1073741824.0, inst = mods.Sum(x => x.Num("Capacity") ?? 0) / 1073741824.0, canal = (mods.FirstOrDefault()?.Num("ConfiguredClockSpeed") ?? 0) * 8 / 1000; bool soldada = mods.Any(x => x.Num("SMBIOSMemoryType") is 27 or 28 or 29 or 30 or 35);
        r.Destaques["testadoMB"] = mb; r.Destaques["passadas"] = rodadas; r.Destaques["erros"] = erros; r.Destaques["leituraGBs"] = Math.Round(gbs, 1); r.Destaques["respostaNs"] = Math.Round(ns); r.Destaques["segundos"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
        var m = Medidas(r); m.Add(new("Posições com erro", T(erros), $"{T(mb / 1024, 1)} GB testados de {T(total, 1)} GB", erros > 0));
        // Um canal de 64 bits entrega velocidade x 8 bytes; dois módulos em canal duplo passam disso.
        bool umCanal = canal > 0 && !soldada && slots >= 2 && (mods.Count == 1 || mods.Count >= 2 && Environment.ProcessorCount >= 8 && gbs < canal * 0.95);
        m.Add(new("Velocidade de leitura", $"{T(gbs, 1)} GB/s", canal > 0 && !soldada ? mods.Count > 1 ? $"um canal só daria até {T(canal, 1)} GB/s" : $"máximo de um módulo: {T(canal, 1)} GB/s" : null, umCanal, canal > 0 && !soldada ? Math.Min(100, 50 * gbs / canal) : null, canal > 0 && !soldada ? 50 : null)); m.Add(new("Tempo de resposta", $"{T(ns)} ns"));
        if (inst > 0) m.Add(new("Capacidade", $"{T(inst)} GB instalados", $"{T(total, 1)} GB úteis para o Windows", total < inst * 0.75));
        if (erros > 0) r.Achar("teste-ram-erro", Estado.Critico, "Memória com defeito", Texto.N(erros, "posição devolveu", "posições devolveram") + " valor errado.", "Testar um módulo por vez e trocar o defeituoso.", "memoria-diagnostico-agendar");
        if (inst > 0 && total < inst * 0.75) r.Achar("teste-ram-sobra", Estado.Atencao, "O Windows não usa toda a memória", $"Há {T(inst)} GB instalados, mas só {T(total, 1)} GB aproveitados.", "Reencaixar os módulos e conferir a memória na BIOS.");
        if (umCanal) r.Achar("gargalo-ram-canal", Estado.Atencao, "Memória trabalhando em um canal só", mods.Count == 1 ? "Há um módulo só. Com dois iguais, a velocidade quase dobra, e o vídeo integrado ganha junto." : $"Mediu {T(gbs, 1)} GB/s, o que um canal só entregaria.", mods.Count == 1 ? "Instalar um segundo módulo igual." : "Conferir no manual da placa quais slots formam o canal duplo.");
        r.Limitacoes.Add($"Testou {T(mb / 1024, 1)} GB, que estavam livres. Para testar tudo, agende o Diagnóstico de Memória do Windows.");
        return r.Concluir(inteira, $"Nenhum erro em {T(mb / 1024, 1)} GB testados.");
    }
}
