using System.Collections.Concurrent;
namespace RavelCleanup.Nucleo;

public enum EstadoTarefa { Executando, Concluida, Erro, Cancelada }

public sealed class Tarefa : IProgresso
{
    readonly Lock _trava = new();
    readonly CancellationTokenSource _cts = new();
    readonly List<string> _linhas = new();
    readonly Dictionary<string, (double Pct, Estado? Estado)> _passos = new();
    TaskCompletionSource _mudou = new(TaskCreationOptions.RunContinuationsAsynchronously);
    object? _itens; double _pct; string _etapa = "Iniciando"; long _versao;

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public required string Tipo { get; init; }
    public DateTimeOffset Inicio { get; } = DateTimeOffset.Now;
    public DateTimeOffset? Fim { get; private set; }
    public EstadoTarefa Situacao { get; private set; }
    public object? Resultado { get; private set; }
    public string? Erro { get; private set; }
    public CancellationToken Token => _cts.Token;
    public void Cancelar() => _cts.Cancel();

    public void Etapa(string texto, double? pct = null) => Mudar(() =>
    { _etapa = texto; if (pct is { } p) _pct = Math.Max(_pct, Math.Clamp(p, 0, 99)); });
    public void Passo(string id, double percentual, Estado? estado = null) => Mudar(() =>
    { var a = _passos.GetValueOrDefault(id); _passos[id] = (Math.Max(percentual, a.Pct), estado ?? a.Estado); }); // leitura abandonada por tempo não apaga o estado final
    public void Detalhe(string linha) => Mudar(() => { _linhas.Add(linha); if (_linhas.Count > 200) _linhas.RemoveAt(0); });
    /// <summary>Andamento próprio do solucionador: um item por problema, já copiado por quem publica.</summary>
    public void Publicar(object itens) => Mudar(() => _itens = itens);
    public void Finalizar(EstadoTarefa e, object? r = null, string? erro = null) => Mudar(() =>
    { Situacao = e; Resultado = r; Erro = erro; Fim = DateTimeOffset.Now; if (e == EstadoTarefa.Concluida) { _pct = 100; _etapa = "Concluído"; } });

    void Mudar(Action a)
    {
        TaskCompletionSource antigo;
        lock (_trava) { if (Fim != null) return; a(); _versao++; antigo = _mudou; _mudou = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        antigo.TrySetResult();
    }
    public (object Foto, long Versao, Task Mudou, bool Fim) Foto(bool comResultado)
    {
        lock (_trava)
            return (new
            {
                id = Id, tipo = Tipo, estado = Situacao, percentual = Math.Round(_pct, 1), etapa = _etapa,
                decorridoSegundos = Math.Round(((Fim ?? DateTimeOffset.Now) - Inicio).TotalSeconds, 1),
                ultimasLinhas = _linhas.TakeLast(5).ToArray(), passos = _passos.Select(p => new { id = p.Key, percentual = Math.Round(p.Value.Pct), estado = p.Value.Estado }).ToArray(), itens = _itens, erro = Erro,
                resultado = comResultado ? Resultado : null
            }, _versao, _mudou.Task, Fim != null);
    }
}

public sealed class GerenteTarefas(ILogger<GerenteTarefas> log)
{
    readonly ConcurrentDictionary<string, Tarefa> _todas = new();
    readonly SemaphoreSlim _exclusiva = new(1, 1);

    public Tarefa? Obter(string id) => _todas.GetValueOrDefault(id);
    public bool Ocupado => _exclusiva.CurrentCount == 0;
    public Tarefa? Atual => _todas.Values.FirstOrDefault(t => t.Fim == null);

    /// <summary>Uma tarefa por vez: teste de carga e reparo em paralelo distorceriam o diagnóstico. Retorna null se ocupado.</summary>
    public Tarefa? Iniciar(string tipo, Func<Tarefa, Task<object?>> corpo)
    {
        if (!_exclusiva.Wait(0)) return null;
        foreach (var velha in _todas.Values.Where(t => t.Fim != null).OrderByDescending(t => t.Fim).Skip(20)) _todas.TryRemove(velha.Id, out _);
        var t = new Tarefa { Tipo = tipo };
        _todas[t.Id] = t;
        _ = Task.Run(async () =>
        {
            object? r = null; string? erro = null; var fim = EstadoTarefa.Concluida;
            try { r = await corpo(t); }
            catch (OperationCanceledException) when (t.Token.IsCancellationRequested) { fim = EstadoTarefa.Cancelada; }
            catch (Exception e) { log.LogError(e, "Tarefa {Tipo} falhou", tipo); fim = EstadoTarefa.Erro; erro = e.Message; }
            _exclusiva.Release();
            t.Finalizar(fim, r, erro);
        });
        return t;
    }
}
