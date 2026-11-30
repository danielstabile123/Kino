namespace Kino.app.Models;

// DTOs espelhando as respostas JSON da API (camelCase, enums como texto).

public record Usuario(int Id, string Nome, string Email, string Perfil);
public record LoginResponse(string Token, Usuario Usuario);
public record SaldoResp(decimal SaldoAtual);
public record Opcao(int Id, string Nome);
public record OpcoesDespesa(List<Opcao> Categorias, List<Opcao> Formas);

public record Lugar(string Cidade, string Uf)
{
    public override string ToString() => $"{Cidade}/{Uf}";
}

public record PagamentoViagem(int LancamentoId, string Status, DateOnly? DataPagamento, bool TemComprovante);

public class Viagem
{
    public int Id { get; set; }
    public int? VeiculoId { get; set; }
    public string Veiculo { get; set; } = "";
    public string Placa { get; set; } = "";
    public Lugar Origem { get; set; } = new("", "");
    public Lugar Destino { get; set; } = new("", "");
    public DateOnly Inicio { get; set; }
    public DateOnly PrevisaoChegada { get; set; }
    public string Status { get; set; } = "";
    public string? Local { get; set; }
    public int? MotoristaId { get; set; }
    public int? KmInicial { get; set; }
    public int? KmFinal { get; set; }
    public int? KmRodados { get; set; }
    public decimal Despesas { get; set; }
    // somente Admin
    public string? Cliente { get; set; }
    public string? Telefone { get; set; }
    public decimal? Valor { get; set; }
    public PagamentoViagem? Pagamento { get; set; }

    /// <summary>Preenchido no app quando há operação desta viagem aguardando sincronização.</summary>
    public bool AguardandoSync { get; set; }

    public string Rota => $"{Origem} → {Destino}";
    public string StatusTexto => Status switch
    {
        "EmAndamento" => "Em andamento",
        "Concluida" => "Concluída",
        _ => Status,
    };
}

public class Movimentacao
{
    public int Id { get; set; }
    public string Tipo { get; set; } = "";
    public decimal Valor { get; set; }
    public string Descricao { get; set; } = "";
    public int CategoriaId { get; set; }
    public string? Categoria { get; set; }
    public int FormaPagamentoId { get; set; }
    public string? FormaPagamento { get; set; }
    public DateOnly DataVencimento { get; set; }
    public string Status { get; set; } = "";
    public DateOnly? DataPagamento { get; set; }
    public int? DividaId { get; set; }
    public int? ViagemId { get; set; }
    public int? VeiculoId { get; set; }
    public bool AguardandoSync { get; set; }
}

public class Divida
{
    public int Id { get; set; }
    public string Descricao { get; set; } = "";
    public decimal ValorParcela { get; set; }
    public int QtdParcelas { get; set; }
    public DateOnly PrimeiroVencimento { get; set; }
    public decimal ValorQuitacaoAntecipada { get; set; }
    public decimal TotalParcelas { get; set; }
    public int? ParcelasPagas { get; set; }
    public int? ParcelasPendentes { get; set; }
}

public class Veiculo
{
    public int Id { get; set; }
    public string Placa { get; set; } = "";
    public string Modelo { get; set; } = "";
    public string Tipo { get; set; } = "";
    public int? Ano { get; set; }
    public int HodometroKm { get; set; }
    public int IntervaloRevisaoKm { get; set; }
    public bool Ativo { get; set; }
    public int ProximaRevisaoKm { get; set; }
    public bool RevisaoVencida { get; set; }
    public bool RevisaoEmBreve { get; set; }
    public decimal CustoTotal { get; set; }
    public int KmRodados { get; set; }
    public decimal? CustoPorKm { get; set; }
}

public class Manutencao
{
    public int Id { get; set; }
    public DateOnly Data { get; set; }
    public string Tipo { get; set; } = "";
    public string Descricao { get; set; } = "";
    public int Km { get; set; }
    public decimal Valor { get; set; }
}

public record Periodo(DateOnly De, DateOnly Ate);
public record CategoriaValor(string Categoria, decimal Valor, decimal Percentual);
public record VeiculoResumo(int VeiculoId, string Placa, string Modelo, int Km, decimal Receitas, decimal Despesas, decimal Lucro, decimal? CustoPorKm);
public record MesResumo(string Mes, string Rotulo, decimal Receitas, decimal Despesas, decimal Lucro);
public record PoteValor(int Id, string Nome, decimal Percentual, string Cor, decimal Valor);
public record PoteLivre(decimal Percentual, decimal Valor);

public class Dashboard
{
    public Periodo Periodo { get; set; } = new(default, default);
    public decimal Receitas { get; set; }
    public decimal Despesas { get; set; }
    public decimal Lucro { get; set; }
    public decimal? Margem { get; set; }
    public int KmRodados { get; set; }
    public int ViagensConcluidas { get; set; }
    public int ViagensEmAndamento { get; set; }
    public decimal? CustoPorKm { get; set; }
    public decimal? ReceitaPorKm { get; set; }
    public decimal? LucroPorKm { get; set; }
    public decimal SaldoAtual { get; set; }
    public decimal AReceber { get; set; }
    public decimal APagar { get; set; }
    public List<CategoriaValor> DespesasPorCategoria { get; set; } = new();
    public List<VeiculoResumo> PorVeiculo { get; set; } = new();
    public List<MesResumo> SerieMensal { get; set; } = new();
    public List<PoteValor> Potes { get; set; } = new();
    public PoteLivre PoteLivre { get; set; } = new(0, 0);
}
