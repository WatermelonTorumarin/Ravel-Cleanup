using System.Text.Json;
using RavelCleanup.Coleta;
using RavelCleanup.Reparos;
namespace RavelCleanup.Nucleo;

public record ItemSolucao(string? Chave, string? Acao = null);
public record PedidoSolucao(ItemSolucao[]? Itens, bool Simular = false, bool BackupFeito = false, bool AceitarSemPontoRestauracao = false, Dictionary<string, JsonElement>? Parametros = null);

/// <summary>Tenta as soluções de cada problema na ordem, confere se resolveu e só passa para a próxima se não bastou.</summary>
public sealed class Solucionador(Servico svc, Problemas pb, Sensores sensores, DriverTemporario drv, ILogger<Solucionador> log)
{
    // Trocados em testes/motor, que confere a sequência sem mexer no computador.
    internal Func<Reparo, Contexto, bool, string?, bool, Task<Saida>> RodarReparo = svc.Rodar;
    internal Func<string, IProgresso, CancellationToken, Task<Resultado>> Ler = (c, p, ct) => svc.Um(c, 7, p, ct);
    internal Func<(bool Ok, string Msg)> Ponto = Catalogo.PontoDeRestauracao;
    internal int EsperaMs = 8000;

    public record Passo(string Texto, string Estado, string? Mensagem = null);
    sealed class Item(Problema p, string[] cadeia)
    {
        public readonly Problema P = p; public readonly string[] Cadeia = cadeia; public readonly List<Passo> Passos = []; public string Estado = "fila", Etapa = "Na fila"; public string? Mensagem; public double Pct; public bool Reiniciar, FaltouPonto;
        public object Foto() => new { chave = P.Chave, titulo = P.Titulo, estado = Estado, etapa = Etapa, percentual = Math.Round(Pct), mensagem = Mensagem, precisaReiniciar = Reiniciar, faltouPontoRestauracao = FaltouPonto, passos = Passos.ToArray() };
    }
    sealed class Prog(Action<string, double?> f, IProgresso pai) : IProgresso { public void Etapa(string s, double? p = null) => f(s, p); public void Detalhe(string l) => pai.Detalhe(l); }

    static string[] Cadeia(Problema p, string? acao) => acao == null || p.Tentar > 0 && acao == p.Acoes[0].Id ? p.Acoes.Take(p.Tentar).Select(a => a.Id).ToArray() : [acao];
    public string? Validar(PedidoSolucao q)
    {
        if (q.Itens is not { Length: > 0 }) return "Informe ao menos um problema em itens."; var l = pb.Listar();
        foreach (var i in q.Itens)
        {
            if (l.FirstOrDefault(p => p.Chave == i?.Chave) is not { } p) return $"Problema desconhecido: {i?.Chave}. Verifique o computador de novo.";
            if (i!.Acao != null && p.Acoes.All(a => a.Id != i.Acao)) return $"A solução {i.Acao} não vale para este problema."; if (i.Acao == null && p.Tentar == 0) return $"Escolha uma solução para: {p.Titulo}.";
            if (q.Itens.Length > 1 && !(i.Acao == null && p.Automatico)) return $"Este problema precisa ser resolvido à parte: {p.Titulo}.";
        }
        return !q.Simular && !Ambiente.Admin ? "O solucionador exige execução como administrador." : null;
    }

    public async Task<object?> Resolver(PedidoSolucao q, Tarefa t)
    {
        var lista = pb.Listar(); var itens = q.Itens!.DistinctBy(i => i.Chave).Select(i => { var p = lista.First(x => x.Chave == i.Chave); return new Item(p, Cadeia(p, i.Acao)); }).ToList(); var ct = t.Token; bool cancelado = false;
        string? ponto = null; bool pOk = true;
        void Mostrar() => t.Publicar(itens.Select(i => i.Foto()).ToArray()); Mostrar();
        for (int n = 0; n < itens.Count; n++)
        {
            var i = itens[n]; if (ct.IsCancellationRequested) { cancelado = true; i.Estado = "aberto"; i.Etapa = ""; continue; }
            i.Estado = "rodando"; int feitos = 0; double total = i.Cadeia.Length * 2 + 1;
            void Andar(string s, double? pct) { i.Etapa = s; if (pct is { } x) i.Pct = Math.Max(i.Pct, Math.Min(99, 100 * (feitos + Math.Clamp(x, 0, 100) / 100) / total)); t.Etapa($"{i.P.Titulo}: {s}", (n * 100 + i.Pct) / itens.Count); Mostrar(); }
            void Abrir(string s) { i.Passos.Add(new(s, "fazendo")); Andar(s, 0); }
            void Fechar(string estado, string? msg = null) { i.Passos[^1] = i.Passos[^1] with { Estado = estado, Mensagem = msg }; feitos++; Andar(i.Etapa, 0); }
            var reparos = i.Cadeia.Select(a => Problemas.Reparo(a)!).ToList();
            if (!q.Simular && ponto == null && reparos.Any(r => r.ExigePonto)) { Abrir("Criando ponto de restauração"); (pOk, ponto) = await Task.Run(Ponto, CancellationToken.None); t.Detalhe(ponto); Fechar(pOk ? "feito" : "falhou", ponto); }
            string? ultima = null, fim = null; bool nadaAntes = true, conferiu = false, semMudanca = false;
            foreach (var r in reparos)
            {
                if (ct.IsCancellationRequested) { cancelado = true; break; }
                Abrir((nadaAntes ? "" : "Não bastou. ") + r.Titulo); nadaAntes = false; Saida s;
                try { s = Problemas.EhTeste(r.Id) ? await Testar(r.Id, q.Simular, new Prog(Andar, t), ct) : await RodarReparo(r, new(q.Simular, new Prog(Andar, t), ct, q.Parametros ?? [], pb.Achar(i.P.Chave)), pOk || q.AceitarSemPontoRestauracao, ponto, q.BackupFeito); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { Fechar("falhou", "Cancelado."); cancelado = true; break; }
                log.LogInformation("Solucionador {Chave} {Id} simular={S} sucesso={Ok} fez={F}: {M}", i.P.Chave, r.Id, q.Simular, s.Sucesso, s.Fez, s.Mensagem);
                ultima = s.Mensagem; i.Reiniciar |= s.PrecisaReiniciar; i.FaltouPonto |= s.Mensagem.StartsWith("Não executado: sem ponto"); Fechar(q.Simular ? (s.Sucesso ? "simulado" : "falhou") : !s.Sucesso ? "falhou" : s.Fez ? "feito" : "nada", s.Mensagem);
                if (q.Simular) continue; semMudanca |= s.Sucesso && !s.Fez; if (!s.Sucesso || !s.Fez) continue;
                // Abrir um site, o GR BKP ou rodar um teste ajuda, mas não resolve: o problema continua na lista.
                if (r.Nivel == Nivel.Consulta) { fim = "aberto"; break; }
                if (r.Id is "reiniciar" or "reiniciar-bios" || s.PrecisaReiniciar || !DaParaConferir(i.P)) { fim = "feito"; break; }
                conferiu = true; Abrir("Conferindo se resolveu"); var sumiu = await Conferir(i.P, new Prog(Andar, t), ct); if (sumiu == null && ct.IsCancellationRequested) { Fechar("falhou", "Cancelado."); cancelado = true; break; }
                Fechar(sumiu == true ? "feito" : sumiu == false ? "continua" : "falhou", sumiu == true ? "O problema não aparece mais." : sumiu == false ? "O problema continua." : "Não foi possível conferir."); if (sumiu == true) { fim = i.P.Quem == "tecnico" ? "feito" : "resolvido"; break; }
                if (sumiu == null) { fim = "feito"; break; }
            }
            // Nada para mudar pode querer dizer que já foi corrigido, por exemplo em "Fazer uma geral".
            if (!q.Simular && !cancelado && fim == null && semMudanca && !conferiu && DaParaConferir(i.P)) { Abrir("Conferindo se resolveu"); var sumiu = await Conferir(i.P, new Prog(Andar, t), ct); Fechar(sumiu == true ? "feito" : sumiu == false ? "continua" : "falhou", sumiu == true ? "O problema não aparece mais." : sumiu == false ? "O problema continua." : "Não foi possível conferir."); if (sumiu == true) fim = i.P.Quem == "tecnico" ? "feito" : "resolvido"; }
            i.Pct = 100; i.Etapa = "";
            if (q.Simular) { i.Estado = "aberto"; i.Mensagem = "Simulação: nada foi alterado."; }
            else if (fim == null && cancelado) { i.Estado = "aberto"; i.Mensagem = "Cancelado. O que já tinha sido feito continua valendo."; pb.Marcar(i.P.Chave, "aberto", i.Mensagem); }
            else { i.Estado = fim ?? "falhou"; i.Mensagem = fim != null ? ultima : reparos.Count > 1 ? "As soluções automáticas não bastaram. " + ultima : ultima; pb.Marcar(i.P.Chave, i.Estado, i.Mensagem); }
            Mostrar();
        }
        var o = new { simulacao = q.Simular, cancelado, pontoDeRestauracao = ponto, precisaReiniciar = itens.Any(x => x.Reiniciar), problemas = itens.Select(x => x.Foto()).ToList() };
        return new { o.simulacao, o.cancelado, o.pontoDeRestauracao, o.precisaReiniciar, o.problemas, relatorio = Relatorios.Salvar(q.Simular ? "solucao-simulada" : "solucao", o) };
    }

    /// <summary>Eventos do log e resultados de teste não somem na hora: só dá para saber mais tarde.</summary>
    static bool DaParaConferir(Problema p) => !p.Chave.StartsWith("evt-") && !p.Componente.StartsWith("teste-");
    /// <summary>Repete a leitura do componente. null: não foi possível ler.</summary>
    async Task<bool?> Conferir(Problema p, IProgresso pr, CancellationToken ct)
    {
        try
        {
            if (p.Componente is "processador" or "memoria" or "video") for (int s = 0; s < 8; s++) { pr.Etapa("Esperando o computador assentar", s * 4); await Task.Delay(EsperaMs / 8, ct); }
            var r = await Ler(p.Componente, new Prog((s, x) => pr.Etapa("Conferindo: " + s, x), pr), ct); return r.Achados.Any(a => a.Chave == p.Chave || Irmaos(a.Chave, p.Chave)) ? false : r.Estado == Estado.Desconhecido ? null : true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
    }
    /// <summary>Um crítico que virou atenção melhorou, mas não acabou: "quase cheio" que virou "pouco espaço", por exemplo.</summary>
    static bool Irmaos(string a, string b) { string[][] g = [["espaco-critico", "espaco-baixo"], ["mem-esgotada", "mem-alta"], ["cpu-temp-critica", "cpu-temp-alta"], ["antivirus-ausente", "antivirus-inativo"]]; return g.Any(x => x.Contains(a) && x.Contains(b)); }

    async Task<Saida> Testar(string id, bool simular, IProgresso p, CancellationToken ct)
    {
        if (simular) return new(true, "Simulação: rodaria o teste"); var r = id == "teste-processador" ? await Testes.Cpu(25, sensores, drv, p, ct) : await Testes.Ram(p, ct); pb.Guardar(r); Relatorios.Salvar(id, r); return new(true, r.Resumo, Dados: r.Destaques);
    }
}
