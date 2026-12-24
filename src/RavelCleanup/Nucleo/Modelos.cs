namespace RavelCleanup.Nucleo;

/// <summary>Ordem importa: o pior estado vence ao agregar.</summary>
public enum Estado { Desconhecido = 0, Ok = 1, Atencao = 2, Critico = 3 }

public record Achado(string Id, string Componente, Estado Gravidade, string Titulo, string Detalhe,
    string? Recomendacao = null, string? ReparoId = null);

public class Resultado
{
    public required string Componente { get; init; }
    public Estado Estado { get; set; } = Estado.Desconhecido;
    public string Resumo { get; set; } = "";
    /// <summary>Valores curtos para cartões da interface.</summary>
    public Dictionary<string, object?> Destaques { get; } = new();
    public List<Achado> Achados { get; } = new();
    /// <summary>O que não pôde ser verificado, e por quê.</summary>
    public List<string> Limitacoes { get; } = new();
    /// <summary>Dados completos do componente.</summary>
    public Dictionary<string, object?> Dados { get; } = new();
    public double DuracaoSegundos { get; set; }

    public void Achar(string id, Estado g, string titulo, string detalhe, string? recomendacao = null, string? reparo = null)
        => Achados.Add(new(id, Componente, g, titulo, detalhe, recomendacao, reparo));

    /// <summary>verificado=false: faltou o dado essencial, então ausência de achados não vira "Ok".</summary>
    public Resultado Concluir(bool verificado, string fraseOk)
    {
        var pior = Achados.Count == 0 ? Estado.Desconhecido : Achados.Max(a => a.Gravidade);
        Estado = pior >= Estado.Atencao ? pior : verificado ? Estado.Ok : Estado.Desconhecido;
        Resumo = Estado switch
        {
            Estado.Ok => fraseOk,
            Estado.Desconhecido => "Não foi possível confirmar o estado: " + (Limitacoes.FirstOrDefault() ?? "dados insuficientes."),
            _ => string.Join("; ", Achados.Where(a => a.Gravidade == pior).Select(a => a.Titulo).Distinct().Take(3)) + "."
        };
        return this;
    }
}

public static class Texto
{
    /// <summary>N(1, "disco", "discos") → "1 disco".</summary>
    public static string N(long n, string um, string varios) => $"{n:N0} {(n == 1 ? um : varios)}";
}

public interface IProgresso
{
    void Etapa(string texto, double? percentual = null);
    void Detalhe(string linha);
    /// <summary>Andamento de um componente; estado só vem quando ele termina.</summary>
    void Passo(string id, double percentual, Estado? estado = null) { }
}
public sealed class ProgressoNulo : IProgresso
{
    public static readonly ProgressoNulo I = new();
    public void Etapa(string t, double? p = null) { }
    public void Detalhe(string l) { }
}
