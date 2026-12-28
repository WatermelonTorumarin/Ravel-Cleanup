using System.Collections.Concurrent;
using System.Text.Json;
using RavelCleanup.Reparos;
namespace RavelCleanup.Nucleo;

/// <summary>Uma linha de Reparos/solucoes.json. Quem: app (resolve), tecnico (falta conserto físico) ou info.
/// Tentar: soluções que o app encadeia sozinho, na ordem. Opcoes: só com escolha do técnico.</summary>
public record Solucao(string Caso, string Problema, string Quem, string[] Tentar, string[] Opcoes, string? Tecnico);
public record Acao(string Id, string Titulo, string Descricao, string Impacto, string Duracao, Nivel Nivel, bool Escolha, bool Irreversivel, bool ExigeBackup);
/// <summary>Estado: aberto, fila, rodando, resolvido, feito (não dá para confirmar agora) ou falhou.</summary>
public sealed record Problema(string Chave, string Componente, Estado Gravidade, string Titulo, string Detalhe, string Quem, string? Tecnico, Acao[] Acoes, int Tentar, bool Automatico, string? DiscoEmRisco, string Estado, string? Mensagem, bool SaudeIncerta = false);

/// <summary>Problemas da última leitura de cada componente, com a solução de cada um e o que já foi feito.</summary>
public sealed class Problemas
{
    public static readonly Solucao[] Tabela = JsonSerializer.Deserialize<Solucao[]>(typeof(Problemas).Assembly.GetManifestResourceStream("solucoes.json")!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    static readonly Reparo[] Testes =
    [
        new("teste-processador", Nivel.Consulta, "Testar o processador", "Usa todos os núcleos e confere os cálculos. Para sozinho perto do limite de temperatura.", "Uso máximo durante o teste", "25 s", null!, SemPonto: true),
        new("teste-memoria", Nivel.Consulta, "Testar a memória (rápido)", "Grava e relê padrões em parte da memória livre.", "Uso alto durante o teste", "até 60 s", null!, SemPonto: true),
    ];
    public static Reparo? Reparo(string id) => Catalogo.Todos.FirstOrDefault(r => r.Id == id) ?? Testes.FirstOrDefault(r => r.Id == id);
    public static bool EhTeste(string id) => Testes.Any(t => t.Id == id);

    readonly Lock _trava = new();
    readonly Dictionary<string, List<Achado>> _lidos = new();
    readonly Dictionary<string, (string Estado, string? Msg)> _estados = new();
    /// <summary>Letras de discos com defeito vistas nesta sessão. Só acumula: a segunda leitura não apaga o risco.</summary>
    readonly ConcurrentDictionary<string, string> _risco = new();
    bool _discosLidos, _leituraFalhou;
    static string ArqTratados => Path.Combine(Ambiente.PastaLogs, "tratados.json");
    static Dictionary<string, DateTime> Tratados() { try { return File.Exists(ArqTratados) ? JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(ArqTratados)) ?? [] : []; } catch (Exception e) when (e is JsonException or IOException) { return []; } }

    /// <summary>A última leitura trouxe os discos. Uma que falhou não prova que eles estão bons.</summary>
    public bool DiscosLidos => _discosLidos;
    public string? Risco(string? letras) => letras?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(l => _risco.ContainsKey(l[..1].ToUpperInvariant()));
    /// <summary>Achado de cada chave, para o reparo saber o volume e o componente.</summary>
    public Achado? Achar(string chave) { lock (_trava) return _lidos.Values.SelectMany(x => x).FirstOrDefault(a => a.Chave == chave); }

    public void Guardar(Resultado r)
    {
        lock (_trava)
        {
            foreach (var a in _lidos.GetValueOrDefault(r.Componente) ?? []) _estados.Remove(a.Chave);
            // A leitura nova de um componente vale mais que a cópia que um teste guardou antes.
            if (r.Estado != Estado.Desconhecido) foreach (var (outro, l) in _lidos) if (outro != r.Componente) foreach (var a in l.Where(a => a.Componente == r.Componente).ToList()) { l.Remove(a); _estados.Remove(a.Chave); }
            foreach (var a in r.Achados) _estados.Remove(a.Chave);
            _lidos[r.Componente] = r.Achados.ToList(); if (r.Componente == "armazenamento") { _discosLidos = r.Discos.Count > 0; _leituraFalhou = !_discosLidos; }
            foreach (var a in r.Achados) if (a.Alvo != null && EhDefeito(a)) foreach (var l in a.Alvo.Split(' ', StringSplitOptions.RemoveEmptyEntries)) _risco[l[..1].ToUpperInvariant()] = a.Titulo;
            if (r.Componente != "logs") return;
            // O log guarda o evento por dias mesmo depois de corrigido: só volta a ser problema se acontecer de novo.
            var t = Tratados(); foreach (var a in r.Achados) if (t.TryGetValue(a.Chave, out var q) && a.Quando is { } u && u <= q) _estados[a.Chave] = ("feito", $"Tratado em {q:dd/MM/yyyy HH:mm}. Não aconteceu de novo desde então.");
        }
    }
    static bool EhDefeito(Achado a) => a.Id.StartsWith("disco") && (a.Id.EndsWith("-ruim") || a.Id.EndsWith("-alerta") || a.Id.EndsWith("-setores") || a.Id.EndsWith("-midia") || a.Id.EndsWith("-piora") || a.Id.EndsWith("-windows") || a.Id.EndsWith("-leitura") || a.Id.EndsWith("-dados") || a.Id.EndsWith("-lerdo")) || a.Chave.StartsWith("evt-bloco-defeituoso");
    public void Marcar(string chave, string estado, string? msg)
    {
        lock (_trava) _estados[chave] = (estado, msg); if (estado != "feito" || !chave.StartsWith("evt-")) return;
        try { var t = Tratados(); t[chave] = DateTime.Now; File.WriteAllText(ArqTratados, JsonSerializer.Serialize(t)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static bool Casa(string caso, string chave) => caso.IndexOf('*') is var i && i < 0 ? caso == chave : chave.Length >= caso.Length - 1 && chave.StartsWith(caso[..i]) && chave.EndsWith(caso[(i + 1)..]);
    public static Solucao Para(Achado a) => Tabela.FirstOrDefault(s => Casa(s.Caso, a.Chave)) ?? new(a.Chave, a.Titulo, a.Gravidade == Estado.Ok ? "info" : "tecnico", [], a.ReparoId is { } r ? [r] : [], a.Recomendacao);

    public List<Problema> Listar()
    {
        lock (_trava) return _lidos.Values.SelectMany(x => x).GroupBy(a => a.Chave).Select(g => Montar(g.ToList())).OrderBy(p => p.Quem == "info").ThenByDescending(p => p.Gravidade).ToList();
    }
    Problema Montar(List<Achado> l)
    {
        var a = l[0]; var s = Para(a); var tentar = s.Tentar.ToList(); var opcoes = s.Opcoes.ToList(); var tec = s.Tecnico;
        // Disco do Windows só se repara no reinício; os outros, na hora. O disco de onde o app roda, nenhum dos dois.
        if (tentar.Concat(opcoes).Contains("disco-reparar"))
        {
            bool win = Ambiente.DiscoSistema.StartsWith(a.Alvo ?? "?", StringComparison.OrdinalIgnoreCase), doApp = Ambiente.Raiz.StartsWith(a.Alvo ?? "?", StringComparison.OrdinalIgnoreCase);
            if (win || doApp || a.Alvo == null) opcoes.Remove("disco-reparar"); if (!win) { tentar.Remove("chkdsk-agendar"); opcoes.Remove("chkdsk-agendar"); }
            if (doApp && !win) tec = $"O app está rodando de {a.Alvo}. Para reparar esse disco, use o chkdsk em outro computador.";
        }
        var acoes = tentar.Concat(opcoes).Select(i => Reparo(i)!).Select(r => new Acao(r.Id, r.Titulo, r.Descricao, r.Impacto, r.Duracao, r.Nivel, r.Escolha && r.Id != "disco-reparar", r.Irreversivel, UsaDisco(r.Id))).ToArray();
        var disco = acoes.Any(x => x.ExigeBackup) ? a.Alvo ?? (acoes.Any(x => x.Id == "chkdsk-verificar") ? Ambiente.DiscoSistema : null) : null; var risco = Risco(disco); bool incerta = risco == null && disco != null && _leituraFalhou; if (incerta) risco = disco!.Split(' ')[0].TrimEnd('\\'); var (est, msg) = _estados.GetValueOrDefault(a.Chave, ("aberto", null));
        var det = string.Join(" ", l.Select(x => x.Detalhe).Distinct()); var titulo = Texto.SemContagem(a.Titulo); if (titulo != a.Titulo) det = a.Titulo[(titulo.Length + 2)..^1] + ". " + det;
        return new(a.Chave, a.Componente, l.Max(x => x.Gravidade), titulo, det, s.Quem, tec, acoes, tentar.Count, s.Quem == "app" && tentar.Count > 0 && risco == null, risco, est, msg, incerta);
    }
    public static bool UsaDisco(string id) => id is "chkdsk-verificar" or "chkdsk-agendar" or "disco-reparar";
}
