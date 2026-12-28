using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Coleta;

/// <summary>
/// Teste da placa de vídeo com Direct3D 11, no método do memtest_vulkan: contas com resposta conhecida e padrões gravados e conferidos na memória de vídeo.
/// Roda num processo separado: se o driver travar, cai só o teste, e o app conta o que houve.
/// </summary>
public static partial class TesteVideo
{
    public sealed record Placa(string Nome, double DedicadaMB, double TestadaMB, long ErrosMemoria, long ErrosCalculo, double GBs, double GOps, int Rodadas, string? Falha, bool Parou);

    /* ---------- Quem chama ---------- */
    public static async Task<Resultado> Testar(bool completo, Sensores sensores, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "teste-video" }; var m = Testes.Medidas(r); int seg = completo ? 60 : 16; double? tMax = null; bool quente = false, travou = false; List<Placa>? placas = null; var erros = new StringBuilder();
        var exe = Environment.ProcessPath!; var a = new List<string>(); if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) a.Add(Path.Combine(AppContext.BaseDirectory, "Ravel-Cleanup.dll"));
        a.AddRange(["--teste-video", seg.ToString(), Environment.ProcessId.ToString()]);
        using var f = Process.Start(new ProcessStartInfo(exe, a) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 })!;
        f.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (erros) if (erros.Length < 2000) erros.AppendLine(e.Data); }; f.BeginErrorReadLine();
        long ultimo = Environment.TickCount64;
        var ler = Task.Run(async () =>
        {
            while (await f.StandardOutput.ReadLineAsync(CancellationToken.None) is { } s)
            {
                Interlocked.Exchange(ref ultimo, Environment.TickCount64); var x = s.Split('|', 3); if (x.Length < 3) continue;
                if (x[0] == "p") p.Etapa(x[2], double.Parse(x[1], System.Globalization.CultureInfo.InvariantCulture)); else if (x[0] == "v") p.Vivo(x[1], x[2]); else if (x[0] == "r") placas = JsonSerializer.Deserialize<List<Placa>>(x[2]);
            }
        }, CancellationToken.None);
        try
        {
            while (!f.HasExited)
            {
                await Task.Delay(700, ct); var t = sensores.Ler().Where(s => s.TipoHardware.StartsWith("Gpu") && s is { Tipo: "Temperature", Valor: not null } && !s.Nome.Contains("Hot Spot") && !s.Nome.Contains("Limit") && !s.Nome.Contains("Memory")).Max(s => s.Valor);
                if (t is { } v) { tMax = Math.Max(tMax ?? 0, v); p.Vivo("Temperatura", $"{v:0} °C"); if (v >= 95) { quente = true; break; } }
                if (Environment.TickCount64 - Interlocked.Read(ref ultimo) > 40_000) { travou = true; break; }
            }
            if (!quente && !travou) await ler.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
        finally { if (!f.HasExited) try { f.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
        r.Dados["placas"] = placas; r.Destaques["temperaturaMaximaC"] = tMax; if (tMax != null && placas == null) m.Add(new("Temperatura máxima", $"{tMax:0} °C", "atenção a partir de 88 °C", tMax >= 88, tMax, 88));
        if (quente) r.Achar("teste-video-quente", Estado.Critico, "Placa de vídeo superaquecendo", $"Chegou a {tMax:0} °C; o teste foi interrompido por segurança.", "Limpar o cooler da placa e as entradas de ar.");
        else if (travou || placas == null && f.ExitCode != 0) { r.Achar("teste-video-travou", Estado.Critico, "O driver de vídeo travou no teste", travou ? "A placa parou de responder." : $"O teste foi encerrado pelo Windows (código 0x{f.ExitCode:X8}).", "Reinstalar o driver de vídeo. Se travar de novo, a placa pode estar com defeito."); if (erros.Length > 0) r.Dados["saida"] = erros.ToString(); }
        foreach (var g in placas ?? [])
        {
            string? grupo = placas!.Count > 1 ? g.Nome : null; if (g.Falha != null) { if (g.Parou) r.Achar("teste-video-travou", Estado.Critico, "O driver de vídeo travou no teste", $"{g.Nome}: {g.Falha}", "Reinstalar o driver de vídeo. Se travar de novo, a placa pode estar com defeito."); else r.Limitacoes.Add($"{g.Nome}: {g.Falha}"); }
            if (g.Rodadas == 0 && g.ErrosCalculo + g.ErrosMemoria == 0) continue;
            m.Add(new("Contas erradas", Testes.T(g.ErrosCalculo), $"{Testes.T(g.GOps)} bilhões de contas por segundo", g.ErrosCalculo > 0, Grupo: grupo));
            m.Add(new("Memória de vídeo com erro", Testes.T(g.ErrosMemoria), g.DedicadaMB >= 512 ? $"{Testes.T(g.TestadaMB / 1024, 1)} GB testados de {Testes.T(g.DedicadaMB / 1024, 1)} GB" : $"{Testes.T(g.TestadaMB / 1024, 1)} GB testados; usa a memória do computador", g.ErrosMemoria > 0, Grupo: grupo));
            m.Add(new("Velocidade da memória", $"{Testes.T(g.GBs)} GB/s", Grupo: grupo));
            if (g.ErrosCalculo > 0) r.Achar("teste-video-calculo", Estado.Critico, "Placa de vídeo errou contas", $"{g.Nome}: {Texto.N(g.ErrosCalculo, "resultado errado", "resultados errados")}.", "Tirar o overclock e conferir a temperatura. Se continuar, trocar a placa.");
            if (g.ErrosMemoria > 0) r.Achar("teste-video-memoria", Estado.Critico, "Memória de vídeo com defeito", $"{g.Nome}: {Texto.N(g.ErrosMemoria, "posição devolveu", "posições devolveram")} valor errado.", g.DedicadaMB >= 512 ? "Trocar a placa de vídeo." : "Testar a memória do computador: este vídeo usa a mesma.");
        }
        if (tMax is { } q && placas != null) { m.Add(new("Temperatura máxima", $"{q:0} °C", "atenção a partir de 88 °C", q >= 88, Math.Min(100, q), 88)); if (q >= 88 && !quente) r.Achar("teste-video-quente", Estado.Atencao, "Placa de vídeo quente sob carga", $"Chegou a {q:0} °C.", "Limpar o cooler da placa e as entradas de ar."); }
        foreach (var (nome, atual, max) in LinksPcie()) m.Add(new("Conexão com a placa-mãe", $"x{atual}", atual < max ? $"{nome} aceita até x{max}; em notebook, é comum ser menos" : null));
        bool ok = placas is { Count: > 0 } && placas.All(x => x.Rodadas > 0); if (placas is { Count: 0 }) r.Limitacoes.Add("Nenhuma placa de vídeo com aceleração foi encontrada; confira o driver.");
        return r.Concluir(ok, "Contas e memória de vídeo sem erros.");
    }

}

public static unsafe partial class TesteVideo
{
    /* ---------- Largura da conexão PCI Express ---------- */
    [StructLayout(LayoutKind.Sequential)] struct Chave { public Guid F; public uint Pid; }
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint n, string id, uint f);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint n, in Chave k, out uint tipo, byte* b, ref uint tam, uint f);
    static uint? Prop(uint n, uint pid) { uint v = 0, tam = 4; return CM_Get_DevNode_PropertyW(n, new Chave { F = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62"), Pid = pid }, out _, (byte*)&v, ref tam, 0) == 0 && tam == 4 ? v : null; }
    static List<(string, uint, uint)> LinksPcie()
    {
        var l = new List<(string, uint, uint)>();
        try { foreach (var x in Wmi.Consultar("SELECT Name,PNPDeviceID FROM Win32_VideoController")) if (x.Texto("PNPDeviceID") is { } id && id.StartsWith("PCI") && CM_Locate_DevNodeW(out var n, id, 0) == 0 && Prop(n, 10) is > 0 and var a && Prop(n, 12) is > 1 and var mx) l.Add((x.Texto("Name")!, a, mx)); } catch (Exception e) when (e is System.Management.ManagementException or COMException) { }
        return l;
    }

    /* ---------- Processo do teste ---------- */
    const string Codigo = """
        cbuffer C : register(b0) { uint semente; uint inverter; uint voltas; uint folga; };
        RWByteAddressBuffer A : register(u0);
        RWByteAddressBuffer E : register(u1);
        uint H(uint x) { x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16; return x; }
        uint4 V(uint i) { return uint4(H(semente + i), H(semente + i + 1), H(semente + i + 2), H(semente + i + 3)) ^ inverter; }
        [numthreads(256,1,1)] void gravar(uint3 d : SV_DispatchThreadID) { A.Store4(d.x * 16, V(d.x * 4)); }
        [numthreads(256,1,1)] void conferir(uint3 d : SV_DispatchThreadID) { uint4 x = A.Load4(d.x * 16) ^ V(d.x * 4); uint n = dot(uint4(x != 0), uint4(1,1,1,1)); if (n != 0) E.InterlockedAdd(0, n); }
        [numthreads(256,1,1)] void calcular(uint3 d : SV_DispatchThreadID)
        {
            uint x = H(semente + d.x);
            for (uint i = 0; i < voltas; i++) { x = x * 1664525 + 1013904223; x ^= x >> 13; x = (x << 7) | (x >> 25); }
            if (x != A.Load(d.x * 4)) E.InterlockedAdd(0, 1);
        }
        """;
    static uint H(uint x) { x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16; return x; }
    internal static uint Conta(uint semente, uint i, int voltas) { uint x = H(semente + i); for (int k = 0; k < voltas; k++) { x = x * 1664525 + 1013904223; x ^= x >> 13; x = x << 7 | x >> 25; } return x; }

    [DllImport("dxgi")] static extern int CreateDXGIFactory1(in Guid i, out nint f);
    [DllImport("d3d11")] static extern int D3D11CreateDevice(nint adap, int tipo, nint sw, uint flags, uint* niveis, uint n, uint sdk, out nint dev, out uint nivel, out nint ctx);
    delegate int Compilar(byte* s, nuint n, nint nome, nint def, nint inc, [MarshalAs(UnmanagedType.LPStr)] string entrada, [MarshalAs(UnmanagedType.LPStr)] string alvo, uint f1, uint f2, out nint cod, out nint err);
    static nint V(nint o, int i) => (*(nint**)o)[i];
    static void Hr(int hr, string onde) { if (hr < 0) throw new COMException(onde, hr); }
    static void Soltar(nint o) { if (o != 0) Marshal.Release(o); }

    [StructLayout(LayoutKind.Sequential)] struct Desc { public fixed char Nome[128]; public uint Fab, Dev, Sub, Rev; public nuint Ded, DedSis, Comp; public long Luid; public uint Flags; }
    struct BufDesc { public uint Bytes, Uso, Liga, Cpu, Misc, Passo; }
    struct UavDesc { public uint Formato, Dim, Primeiro, Num, Flags; }
    struct Mapa { public void* P; public uint Linha, Prof; }

    static void Diz(string s) { Console.WriteLine(s); Console.Out.Flush(); }
    static string N(double v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
    public static int Filho(int segundos, int pai)
    {
        // Se o app fechar no meio, o teste não fica rodando sozinho.
        try { var q = Process.GetProcessById(pai); q.EnableRaisingEvents = true; q.Exited += (_, _) => Environment.Exit(3); if (q.HasExited) return 3; } catch (ArgumentException) { return 3; }
        Hr(CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), out var fab), "DXGI"); var ad = new List<(nint P, string Nome, double MB)>(); var vistas = new HashSet<(uint, uint, uint, uint)>();
        for (uint i = 0; ((delegate* unmanaged[Stdcall]<nint, uint, out nint, int>)V(fab, 12))(fab, i, out var a) >= 0; i++)
        {
            Desc d; ((delegate* unmanaged[Stdcall]<nint, Desc*, int>)V(a, 10))(a, &d); var nome = new string(d.Nome).Trim();
            // Telas virtuais aparecem como uma segunda cópia da mesma placa: testar uma vez basta.
            // Só placa física: Intel, NVIDIA e AMD. O vídeo por software da Microsoft e as telas virtuais ficam de fora.
            if ((d.Flags & 2) == 0 && d.Fab is 0x8086 or 0x10DE or 0x1002 or 0x1022 && !nome.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && vistas.Add((d.Fab, d.Dev, d.Sub, d.Rev))) ad.Add((a, nome, d.Ded / 1048576.0)); else Soltar(a);
        }
        var res = new List<Placa>();
        for (int i = 0; i < ad.Count; i++)
        {
            int k = i; Diz($"v|_quem|{ad[i].Nome}"); void Andar(double f, string s) => Diz($"p|{N(100 * (k + f) / ad.Count)}|{s}");
            res.Add(Um(ad[i].P, ad[i].Nome, ad[i].MB, segundos / (double)ad.Count, Andar));
        }
        Diz("r||" + JsonSerializer.Serialize(res)); return 0;
    }

    static Placa Um(nint adap, string nome, double dedMB, double seg, Action<double, string> andar)
    {
        nint dev = 0, ctx = 0; double testada = 0, gbs = 0, gops = 0; long eMem = 0, eCal = 0; int rodadas = 0;
        try
        {
            uint nivel = 0xb000; int hr = D3D11CreateDevice(adap, 0, 0, 0, &nivel, 1, 7, out dev, out _, out ctx);
            if (hr < 0) return new(nome, dedMB, 0, 0, 0, 0, 0, 0, "placa antiga demais para este teste (precisa de Direct3D 11).", false);
            nint Buf(uint bytes, uint uso, uint liga, uint cpu, uint misc, void* dados = null) { var d = new BufDesc { Bytes = bytes, Uso = uso, Liga = liga, Cpu = cpu, Misc = misc }; nint* ini = stackalloc nint[3]; ini[0] = (nint)dados; nint b; Hr(((delegate* unmanaged[Stdcall]<nint, BufDesc*, void*, nint*, int>)V(dev, 3))(dev, &d, dados == null ? null : ini, &b), "Buffer"); return b; }
            nint Uav(nint b, uint bytes) { var d = new UavDesc { Formato = 39, Dim = 1, Num = bytes / 4, Flags = 1 }; nint u; Hr(((delegate* unmanaged[Stdcall]<nint, nint, UavDesc*, nint*, int>)V(dev, 8))(dev, b, &d, &u), "Vista"); return u; }
            nint Shader(string e)
            {
                var f = Marshal.GetDelegateForFunctionPointer<Compilar>(NativeLibrary.GetExport(NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "d3dcompiler_47.dll")), "D3DCompile")); var s = Encoding.ASCII.GetBytes(Codigo); nint c, er; int h; fixed (byte* q = s) h = f(q, (nuint)s.Length, 0, 0, 0, e, "cs_5_0", 1 << 15, 0, out c, out er);
                if (h < 0) throw new COMException("Shader: " + (er != 0 ? Marshal.PtrToStringAnsi(((delegate* unmanaged[Stdcall]<nint, nint>)V(er, 3))(er)) : ""), h);
                nint cs; Hr(((delegate* unmanaged[Stdcall]<nint, nint, nuint, nint, nint*, int>)V(dev, 18))(dev, ((delegate* unmanaged[Stdcall]<nint, nint>)V(c, 3))(c), ((delegate* unmanaged[Stdcall]<nint, nuint>)V(c, 4))(c), 0, &cs), "Shader"); Soltar(c); return cs;
            }
            nint gravar = Shader("gravar"), conferir = Shader("conferir"), calcular = Shader("calcular"), consts = Buf(16, 0, 4, 0, 0), cont = Buf(16, 0, 0x80, 0, 0x20), contU = Uav(cont, 16), volta = Buf(16, 3, 0, 0x20000, 0);
            nint* pc = stackalloc nint[1]; pc[0] = consts; ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)V(ctx, 71))(ctx, 0, 1, pc);
            void Consts(uint a, uint b, uint c) { uint* v = stackalloc uint[4]; v[0] = a; v[1] = b; v[2] = c; ((delegate* unmanaged[Stdcall]<nint, nint, uint, void*, void*, uint, uint, void>)V(ctx, 48))(ctx, consts, 0, null, v, 0, 0); }
            void Rodar(nint cs, nint alvo, uint grupos) { nint* u = stackalloc nint[2]; u[0] = alvo; u[1] = contU; ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, uint*, void>)V(ctx, 68))(ctx, 0, 2, u, null); ((delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)V(ctx, 69))(ctx, cs, null, 0); ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void>)V(ctx, 41))(ctx, grupos, 1, 1); }
            // Ler o contador de volta também espera a placa terminar tudo o que foi pedido.
            uint Erros()
            {
                ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)V(ctx, 47))(ctx, volta, cont); Mapa mp; Hr(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, Mapa*, int>)V(ctx, 14))(ctx, volta, 0, 1, 0, &mp), "Leitura"); var v = *(uint*)mp.P; ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)V(ctx, 15))(ctx, volta, 0);
                uint* z = stackalloc uint[4]; ((delegate* unmanaged[Stdcall]<nint, nint, uint, void*, void*, uint, uint, void>)V(ctx, 48))(ctx, cont, 0, null, z, 0, 0); return v;
            }
            uint* zero = stackalloc uint[4]; ((delegate* unmanaged[Stdcall]<nint, nint, uint, void*, void*, uint, uint, void>)V(ctx, 48))(ctx, cont, 0, null, zero, 0, 0);

            // 1. Contas: o processador calcula a resposta certa uma vez, e a placa refaz sem parar.
            const int threads = 1 << 18, voltas = 1500; andar(0.01, "Preparando as contas"); var certo = new uint[threads]; Parallel.For(0, threads / 4096, b => { for (int i = b * 4096; i < (b + 1) * 4096; i++) certo[i] = Conta(99, (uint)i, voltas); });
            nint resp; fixed (uint* q = certo) resp = Buf(threads * 4, 0, 0x80, 0, 0x20, q); var respU = Uav(resp, threads * 4); Consts(99, 0, voltas);
            var sw = Stopwatch.StartNew(); long feitas = 0; int lote = 1; double dur = seg * 0.4;
            while (sw.Elapsed.TotalSeconds < dur)
            {
                var t0 = sw.Elapsed.TotalMilliseconds; for (int i = 0; i < lote; i++) Rodar(calcular, respU, threads / 256); eCal += Erros(); feitas += lote; var ms = sw.Elapsed.TotalMilliseconds - t0;
                // Lotes curtos: o Windows derruba o driver se a placa passar de 2 s sem responder.
                if (ms < 60 && lote < 4096) lote *= 2; else if (ms > 180 && lote > 1) lote /= 2; andar(0.4 * sw.Elapsed.TotalSeconds / dur, "Fazendo contas com resposta conhecida"); Diz($"v|Erros|{eCal}");
            }
            gops = feitas * (double)threads * voltas * 6 / sw.Elapsed.TotalSeconds / 1e9; Diz($"v|Contas|{gops.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} bi/s"); Soltar(respU); Soltar(resp);

            // 2. Memória de vídeo: grava um valor diferente em cada posição, confere, e repete com todos os bits virados.
            const uint bloco = 64u << 20; var livre = Memoria.Uso().Livre / 1048576.0; double alvo = dedMB >= 512 ? Math.Min(dedMB * (seg > 30 ? 0.85 : 0.6), seg > 30 ? 16384 : 4096) : Math.Min(seg > 30 ? 2048 : 1024, livre / 4); if (!Environment.Is64BitProcess) alvo = Math.Min(alvo, 768);
            var bs = new List<(nint B, nint U)>(); for (int i = 0; i < Math.Max(1, (int)(alvo / 64)); i++) try { var b = Buf(bloco, 0, 0x80, 0, 0x20); bs.Add((b, Uav(b, bloco))); } catch (COMException) when (bs.Count > 0) { break; }
            testada = bs.Count * 64.0; sw.Restart(); dur = seg * 0.6; double bytes = 0;
            while (sw.Elapsed.TotalSeconds < dur || rodadas == 0)
            {
                uint inv = rodadas % 2 == 0 ? 0 : uint.MaxValue; var sem = (uint)(rodadas / 2 * 7919 + 1);
                for (int fase = 0; fase < 2; fase++) for (int i = 0; i < bs.Count; i++)
                    {
                        Consts(sem + (uint)i * 104729, inv, 0); Rodar(fase == 0 ? gravar : conferir, bs[i].U, bloco / 16 / 256); bytes += bloco;
                        if (i % 8 == 7 || i == bs.Count - 1) { eMem += Erros(); andar(0.4 + 0.6 * Math.Min(0.99, sw.Elapsed.TotalSeconds / dur), fase == 0 ? "Gravando na memória de vídeo" : "Conferindo a memória de vídeo"); }
                    }
                rodadas++; gbs = bytes / sw.Elapsed.TotalSeconds / 1e9; Diz($"v|Memória|{gbs.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} GB/s"); Diz($"v|Erros|{eCal + eMem}"); if (eMem > 0 && rodadas >= 2) break;
            }
            hr = ((delegate* unmanaged[Stdcall]<nint, int>)V(dev, 39))(dev); if (hr < 0) throw new COMException("Driver", hr);
            foreach (var (b, u) in bs) { Soltar(u); Soltar(b); }
            return new(nome, dedMB, testada, eMem, eCal, gbs, gops, rodadas, null, false);
        }
        catch (COMException e)
        {
            int motivo = dev != 0 ? ((delegate* unmanaged[Stdcall]<nint, int>)V(dev, 39))(dev) : 0; bool parou = motivo < 0 || (uint)e.HResult is 0x887A0005 or 0x887A0006 or 0x887A0007 or 0x887A0020;
            return new(nome, dedMB, testada, eMem, eCal, gbs, gops, rodadas, parou ? $"o driver parou de responder (0x{(motivo < 0 ? motivo : e.HResult):X8})." : $"teste não concluído ({e.Message}, 0x{e.HResult:X8}).", parou);
        }
        finally { Soltar(ctx); Soltar(dev); }
    }
}
