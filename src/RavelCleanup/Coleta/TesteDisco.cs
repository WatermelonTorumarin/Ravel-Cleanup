using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Coleta;

public sealed record DiscoFisico(string Numero, string Modelo, bool Nvme, bool Ssd, bool Usb, double Bytes, string[] Letras, double? VidaPct = null, string Saude = "Não informada", bool Hd = false);

/// <summary>
/// Velocidade, resposta e integridade, no método do DiskSpd: sem o cache do Windows, blocos de 1 MB em sequência e de 4 KB ao acaso.
/// Só grava num arquivo temporário, que o próprio Windows apaga ao fechar; o resto do disco é apenas lido.
/// </summary>
public static unsafe class TesteDisco
{
    const int MB = 1 << 20;
    const uint LER = 0x80000000, GRAVAR = 0x40000000, SEM_CACHE = 0x20000000, DIRETO = 0x80000000, APAGAR_AO_FECHAR = 0x04000000;
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint acesso, uint partilha, nint seg, uint criar, uint flags, nint modelo);
    [DllImport("kernel32", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, byte* b, uint n, out uint lido, NativeOverlapped* o);
    [DllImport("kernel32", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, byte* b, uint n, out uint gravado, NativeOverlapped* o);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetFilePointerEx(SafeFileHandle h, long d, nint novo, uint metodo);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetEndOfFile(SafeFileHandle h);

    /// <summary>0 quando leu tudo; senão, o código de erro do Windows.</summary>
    static int Ler(SafeFileHandle h, byte* b, int n, long pos) { var o = new NativeOverlapped { OffsetLow = (int)pos, OffsetHigh = (int)(pos >> 32) }; return ReadFile(h, b, (uint)n, out var l, &o) ? l == n ? 0 : 38 : Marshal.GetLastPInvokeError(); }
    static int Gravar(SafeFileHandle h, byte* b, int n, long pos) { var o = new NativeOverlapped { OffsetLow = (int)pos, OffsetHigh = (int)(pos >> 32) }; return WriteFile(h, b, (uint)n, out var l, &o) ? l == n ? 0 : 112 : Marshal.GetLastPInvokeError(); }
    /// <summary>Erro de CRC, de dispositivo ou de setor: o disco não conseguiu ler. Os demais são de acesso, não de defeito.</summary>
    static bool Defeito(int erro) => erro is 23 or 27 or 483 or 1117 or 1127;
    static string Msg(int e) => new Win32Exception(e).Message.Trim().TrimEnd('.');

    /// <summary>Conteúdo do bloco i: dados aleatórios deslocados, com o número do bloco no começo, para pegar bloco trocado.</summary>
    static void Montar(byte[] baseAl, byte* d, long i) { new Span<byte>(baseAl, (int)(i * 4093 % MB), MB).CopyTo(new(d, MB)); *(long*)d = i * 0x5851F42D4C957F2D + 1; }

    /// <summary>No disco do Windows, a raiz não aceita arquivo: usa o Temp da pessoa, se estiver nele, ou o do Windows.</summary>
    internal static string PastaDeTeste(string raiz, string temp) => !raiz.StartsWith(Ambiente.DiscoSistema[..2], StringComparison.OrdinalIgnoreCase) ? raiz : temp.StartsWith(raiz[..2], StringComparison.OrdinalIgnoreCase) ? temp : Path.Combine(Ambiente.PastaWindows, "Temp");
    /// <summary>Em RAID e máquina virtual o Windows não diz o tipo; quem responde em menos de 2 ms não é HD.</summary>
    internal static bool EhHd(DiscoFisico d, double? resp) => !d.Ssd && !d.Usb && !d.Nvme && (d.Hd ? !(resp < 2) : resp >= 2);
    /// <summary>Abaixo de 10 MB/s nem um pendrive comum está bem.</summary>
    static bool GravaDevagar(DiscoFisico d, double? g) => g < 10 || !d.Usb && d.Ssd && g < Esperado(d) / 5;
    internal static bool Lento(DiscoFisico d, double? leitura, double? gravacao, double? resp) => GravaDevagar(d, gravacao) || !d.Usb && (leitura < Esperado(d) || d.Ssd && resp > 2);
    public static double Esperado(DiscoFisico d) => d.Nvme ? 800 : d.Ssd ? 250 : 60;

    public static Resultado Testar(List<DiscoFisico> discos, Func<string, string?> risco, bool completo, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "teste-armazenamento" }; int lidos = 0; var lista = discos.Where(d => d.Letras.Length > 0 && d.Bytes > 30e9).OrderByDescending(d => d.Letras.Contains(Ambiente.DiscoSistema[..2], StringComparer.OrdinalIgnoreCase)).ThenBy(d => d.Usb).ToList();
        foreach (var d in discos.Except(lista)) r.Limitacoes.Add($"{(d.Letras.Length > 0 ? "Disco " + string.Join(" ", d.Letras) : d.Modelo)}: não testado ({(d.Letras.Length == 0 ? "sem partição com letra" : "pendrive ou disco pequeno")}).");
        for (int i = 0; i < lista.Count; i++) { ct.ThrowIfCancellationRequested(); if (Um(r, lista[i], risco, completo, p, x => 100 * (i + x) / lista.Count, ct)) lidos++; }
        r.Destaques["discosTestados"] = lidos;
        return r.Concluir(lista.Count > 0 && lidos == lista.Count, lidos == 1 ? "Leitura, gravação e velocidade dentro do esperado." : $"Leitura, gravação e velocidade dentro do esperado nos {lidos} discos.");
    }

    static bool Um(Resultado r, DiscoFisico d, Func<string, string?> risco, bool completo, IProgresso p, Func<double, double> pct, CancellationToken ct)
    {
        var letras = string.Join(" ", d.Letras); var quem = $"{d.Modelo} ({letras})"; var pre = $"disco{d.Numero}-"; var m = Testes.Medidas(r); string grupo = quem;
        p.Vivo("_cena", d.Ssd ? "ssd" : "hd"); p.Vivo("_quem", quem); p.Vivo("Leitura", "…"); p.Vivo("Gravação", "…"); p.Vivo("Resposta", "…");
        var bruto = (byte*)NativeMemory.AlignedAlloc(2 * MB, 4096); bool superficie = false, gravou = false; double? leitura = null, gravacao = null, resp = null; int ruins = 0, lentos = 0, pontos = 0; long errados = 0;
        try
        {
            // 1. Leitura de pontos espalhados pelo disco inteiro, sem gravar nada.
            using (var h = CreateFileW($@"\\.\PhysicalDrive{d.Numero}", LER, 3, 0, 3, SEM_CACHE, 0))
            {
                if (h.IsInvalid) r.Limitacoes.Add($"{quem}: superfície não lida ({Msg(Marshal.GetLastPInvokeError())}).");
                else
                {
                    int alvo = completo ? 6000 : 400; double seg = completo ? 60 : 7; long total = (long)d.Bytes / MB - 2; Ler(h, bruto, MB, 0); int ultimo = 0; var sw = Stopwatch.StartNew(); double pior = 0;
                    for (int i = 0; i < alvo; i++)
                    {
                        ct.ThrowIfCancellationRequested(); var fr = Math.Max((double)i / alvo, sw.Elapsed.TotalSeconds / seg); if (fr >= 1) break;
                        // Ordem espalhada: se o tempo acabar antes, o que foi lido ainda cobre o disco todo.
                        long pos = (long)((i * 0.6180339887498949 % 1) * total) * MB; double t0 = sw.Elapsed.TotalMilliseconds; int e = Ler(h, bruto, MB, pos); double ms = sw.Elapsed.TotalMilliseconds - t0;
                        if (Defeito(e)) { ruins++; ultimo = e; if (ruins >= 20) break; } else if (e != 0) { r.Limitacoes.Add($"{quem}: a leitura da superfície parou ({Msg(e)})."); break; }
                        pontos++; pior = Math.Max(pior, ms); if (ms > 700) lentos++; if (i % 8 == 0) p.Etapa("Lendo o disco inteiro por amostra", pct(0.35 * fr)); if (pontos % 25 == 0) p.Vivo("Pontos lidos", Testes.T(pontos));
                    }
                    superficie = pontos > 50;
                    if (ruins > 0) r.Achar(pre + "leitura", Estado.Critico, "Disco com partes ilegíveis", $"{quem}: {Texto.N(ruins, "ponto falhou", "pontos falharam")} na leitura de {Testes.T(pontos)} ({Msg(ultimo)}).", "Fazer backup agora e trocar o disco.", alvo: letras);
                    else if (lentos >= 3) r.Achar(pre + "lerdo", Estado.Atencao, "Disco demora para responder", $"{quem}: {Texto.N(lentos, "leitura levou", "leituras levaram")} mais de 0,7 s; a pior, {Testes.T(pior / 1000, 1)} s.", "Fazer backup e conferir o cabo; se continuar, trocar o disco.", alvo: letras);
                    m.Add(new("Pontos com erro", Testes.T(ruins), $"{Testes.T(pontos)} lidos no disco inteiro", ruins > 0, Grupo: grupo));
                }
            }
            // 2. Gravar, reler e comparar num arquivo temporário. Nunca num disco com sinal de defeito.
            int mb = completo ? 4096 : 1024; string? motivo = null, arq = null;
            if (ruins > 0 || risco(letras) != null) motivo = "o disco tem sinal de defeito";
            else
            {
                var v = d.Letras.Select(l => { try { return new DriveInfo(l); } catch (ArgumentException) { return null; } }).Where(x => x is { IsReady: true }).MaxBy(x => x!.AvailableFreeSpace);
                if (v == null) motivo = "nenhuma partição acessível"; else if (v.AvailableFreeSpace < mb * (long)MB + 6L * 1024 * MB) motivo = "pouco espaço livre";
                else arq = Path.Combine(PastaDeTeste(v.Name, Path.GetTempPath()), $"Ravel-Cleanup-teste-{Guid.NewGuid():N}.tmp");
            }
            if (arq != null)
            {
                using var h = CreateFileW(arq, LER | GRAVAR, 0, 0, 1, SEM_CACHE | DIRETO | APAGAR_AO_FECHAR, 0);
                if (h.IsInvalid) motivo = Msg(Marshal.GetLastPInvokeError());
                else
                {
                    SetFilePointerEx(h, mb * (long)MB, 0, 0); SetEndOfFile(h); SetFilePointerEx(h, 0, 0, 0);
                    var dados = new byte[2 * MB]; new Random(11).NextBytes(dados); double seg = completo ? 25 : 8; int n = 0, erro = 0; var sw = new Stopwatch(); var rel = Stopwatch.StartNew();
                    for (; n < mb && rel.Elapsed.TotalSeconds < seg; n++)
                    {
                        ct.ThrowIfCancellationRequested(); Montar(dados, bruto, n); sw.Start(); erro = Gravar(h, bruto, MB, n * (long)MB); sw.Stop(); if (erro != 0) break;
                        if (n % 32 == 31) { p.Etapa("Gravando", pct(0.35 + 0.25 * Math.Max((double)n / mb, rel.Elapsed.TotalSeconds / seg))); p.Vivo("Gravação", $"{Testes.T(n / sw.Elapsed.TotalSeconds)} MB/s"); }
                    }
                    if (erro != 0) { if (Defeito(erro)) r.Achar(pre + "dados", Estado.Critico, "Disco falhou ao gravar", $"{quem}: {Msg(erro)}.", "Fazer backup agora e trocar o disco.", alvo: letras); else motivo = Msg(erro); }
                    // Se o tempo acabou com poucos blocos, o disco é lento demais: a medida vale assim mesmo.
                    if (n > 0 && erro == 0)
                    {
                        gravacao = n / sw.Elapsed.TotalSeconds; sw.Reset(); int k = 0;
                        for (; k < n; k++)
                        {
                            ct.ThrowIfCancellationRequested(); sw.Start(); erro = Ler(h, bruto, MB, k * (long)MB); sw.Stop(); if (erro != 0) { errados++; break; }
                            Montar(dados, bruto + MB, k); if (!new Span<byte>(bruto, MB).SequenceEqual(new(bruto + MB, MB))) errados++;
                            if (k % 32 == 31) { p.Etapa("Relendo e comparando", pct(0.6 + 0.28 * k / n)); p.Vivo("Leitura", $"{Testes.T(k / sw.Elapsed.TotalSeconds)} MB/s"); }
                        }
                        if (k > 0) leitura = k / sw.Elapsed.TotalSeconds; gravou = true;
                        if (errados > 0) r.Achar(pre + "dados", Estado.Critico, "Disco devolveu dados diferentes dos gravados", $"{quem}: {Texto.N(errados, "bloco voltou errado", "blocos voltaram errados")} de {Testes.T(n)}.", "Fazer backup agora. Conferir o cabo e trocar o disco.", alvo: letras);
                        var rnd = new Random(3); int q = 0; double dur = completo ? 6 : 2.5; sw.Restart();
                        while (n >= 200 && sw.Elapsed.TotalSeconds < dur && errados == 0) { if ((q & 63) == 0) { ct.ThrowIfCancellationRequested(); p.Etapa("Medindo o tempo de resposta", pct(0.88 + 0.11 * sw.Elapsed.TotalSeconds / dur)); } if (Ler(h, bruto, 4096, rnd.NextInt64(n * 256L) * 4096) != 0) break; q++; }
                        if (q > 20) { resp = sw.Elapsed.TotalMilliseconds / q; p.Vivo("Resposta", $"{Testes.T(resp.Value, resp < 1 ? 2 : 1)} ms"); }
                    }
                }
            }
            if (motivo != null)
            {
                r.Limitacoes.Add($"{quem}: teste de gravação não feito ({motivo}).");
                // Sem arquivo, mede a leitura direto no disco.
                using var h = CreateFileW($@"\\.\PhysicalDrive{d.Numero}", LER, 3, 0, 3, SEM_CACHE, 0);
                if (!h.IsInvalid && ruins == 0) { var sw = Stopwatch.StartNew(); int n = 0; long ini = (long)(d.Bytes * 0.2) / MB; while (sw.Elapsed.TotalSeconds < 2.5) { ct.ThrowIfCancellationRequested(); if (Ler(h, bruto, MB, (ini + n) * MB) != 0) break; n++; if (n % 32 == 0) p.Etapa("Medindo a leitura", pct(0.35 + 0.6 * sw.Elapsed.TotalSeconds / 2.5)); } if (n > 32) { leitura = n / sw.Elapsed.TotalSeconds; p.Vivo("Leitura", $"{Testes.T(leitura.Value)} MB/s"); } }
            }
        }
        finally { NativeMemory.AlignedFree(bruto); }
        double esp = Esperado(d); bool lento = Lento(d, leitura, gravacao, resp);
        // A barra vai até quatro vezes o esperado, para o ponto de referência ficar sempre no mesmo lugar.
        if (leitura is { } l) m.Add(new("Leitura", $"{Testes.T(l)} MB/s", d.Usb ? "porta USB 3: acima de 100" : $"esperado: acima de {Testes.T(esp)}", l < (d.Usb ? 50 : esp), Math.Min(100, 25 * l / (d.Usb ? 100 : esp)), 25, grupo));
        if (gravacao is { } g) m.Add(new("Gravação", $"{Testes.T(g)} MB/s", null, GravaDevagar(d, g), Math.Min(100, 25 * g / (d.Usb ? 100 : esp)), Grupo: grupo));
        if (resp is { } q1) m.Add(new("Tempo de resposta", $"{Testes.T(q1, q1 < 1 ? 2 : 1)} ms", d.Usb || !d.Ssd ? null : "esperado: abaixo de 2 ms", !d.Usb && d.Ssd && q1 > 2, Grupo: grupo));
        if (gravou) m.Add(new("Dados conferidos", errados == 0 ? "Tudo igual" : Texto.N(errados, "bloco errado", "blocos errados"), "gravou, releu e comparou", errados > 0, Grupo: grupo));
        bool sistema = d.Letras.Contains(Ambiente.DiscoSistema[..2], StringComparer.OrdinalIgnoreCase); var letra = d.Letras[0][..1];
        if (sistema && EhHd(d, resp)) r.Achar("gargalo-disco-hd", Estado.Atencao, "O Windows está num HD", $"{quem}: {(resp is { } x ? $"cada acesso leva {Testes.T(x, 1)} ms; num SSD, menos de 0,2 ms" : "um HD responde muito mais devagar que um SSD")}.", "Trocar por um SSD: é o que mais acelera este computador.", alvo: letras);
        else if (d.Usb && leitura < 50 && ruins == 0 && errados == 0) r.Achar($"gargalo-usb-{letra}", Estado.Atencao, "Disco externo em porta USB lenta", $"{quem}: leu a {Testes.T(leitura.Value)} MB/s, o limite de uma porta USB 2.0.", "Ligar numa porta USB 3, em geral azul ou marcada com SS, e com cabo USB 3.", alvo: letras);
        else if (lento && ruins == 0 && errados == 0) r.Achar($"gargalo-disco-lento-{letra}", Estado.Atencao, "Disco abaixo da velocidade esperada", $"{quem}: {(!d.Usb && leitura < esp ? $"leu a {Testes.T(leitura!.Value)} MB/s; o normal é acima de {Testes.T(esp)}" : GravaDevagar(d, gravacao) ? $"gravou a {Testes.T(gravacao!.Value, gravacao < 10 ? 1 : 0)} MB/s" : $"cada acesso levou {Testes.T(resp!.Value, 1)} ms")}.", "Rodar o teste com os programas fechados. Se continuar, conferir cabo, espaço livre e a porta usada.", alvo: letras);
        r.Dados["disco" + d.Numero] = new { modelo = d.Modelo, letras = d.Letras, leituraMBs = leitura is { } a1 ? Math.Round(a1) : (double?)null, gravacaoMBs = gravacao is { } a2 ? Math.Round(a2) : (double?)null, respostaMs = resp is { } a3 ? Math.Round(a3, 3) : (double?)null, pontosLidos = pontos, pontosComErro = ruins, leiturasLentas = lentos, blocosErrados = errados };
        return superficie && leitura != null;
    }
}
