using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
namespace RavelCleanup.Nucleo;

public static partial class Processo
{
    [GeneratedRegex(@"(\d{1,3}(?:[.,]\d+)?)\s?%")] private static partial Regex Pct();

    /// <summary>Executa uma ferramenta do Windows pelo caminho completo do System32, sem shell.</summary>
    public static async Task<(int Codigo, string Saida)> Rodar(string exe, IEnumerable<string> args, CancellationToken ct,
        IProgresso? p = null, Action<double>? aoProgredir = null, TimeSpan? limite = null, bool utf16 = false, string? entrada = null)
    {
        var caminho = Path.IsPathRooted(exe) ? exe : Path.Combine(Ambiente.Sistema32, exe);
        var enc = utf16 ? Encoding.Unicode : Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        var si = new ProcessStartInfo(caminho) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = Encoding.ASCII, StandardOutputEncoding = enc, StandardErrorEncoding = enc };
        foreach (var a in args) si.ArgumentList.Add(a);
        using var pr = Process.Start(si) ?? throw new InvalidOperationException("Não iniciou: " + exe);
        // Ninguém responde pela tela: a pergunta recebe a resposta combinada ou encontra a entrada fechada, em vez de esperar para sempre.
        try { if (entrada != null) pr.StandardInput.Write(entrada); pr.StandardInput.Close(); } catch (IOException) { }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (limite is { } l) cts.CancelAfter(l);
        var sb = new StringBuilder();
        async Task Ler(StreamReader r)
        {
            var linha = new StringBuilder(); var buf = new char[512]; int n;
            while ((n = await r.ReadAsync(buf.AsMemory(), cts.Token)) > 0)
                for (int i = 0; i < n; i++)
                {
                    if (buf[i] is not ('\r' or '\n' or '\b')) { linha.Append(buf[i]); continue; }
                    Emitir(linha);
                }
            Emitir(linha);
        }
        void Emitir(StringBuilder l)
        {
            var s = l.ToString().Trim(); l.Clear();
            if (s.Length == 0) return;
            if (aoProgredir != null && Pct().Match(s) is { Success: true } m && double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var v)) { aoProgredir(v); return; }
            lock (sb) if (sb.Length < 200_000) sb.AppendLine(s);
            p?.Detalhe(s);
        }
        try { await Task.WhenAll(Ler(pr.StandardOutput), Ler(pr.StandardError)); await pr.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { pr.Kill(true); } catch { }
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(exe)} passou do limite de {limite}.");
        }
        return (pr.ExitCode, sb.ToString());
    }
}
