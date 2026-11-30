using Microsoft.EntityFrameworkCore;

namespace Kino.Api;

public enum Perfil { Admin, Motorista }
public enum Tipo { Entrada, Saida }
public enum StatusMov { Pendente, Pago }
public enum StatusViagem { Agendada, EmAndamento, Concluida, Cancelada }

public class Usuario
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public string Email { get; set; } = "";
    public string SenhaHash { get; set; } = "";
    public Perfil Perfil { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public class Categoria
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public Tipo Tipo { get; set; }
    public bool Ativo { get; set; } = true;
}

public class FormaPagamento
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public bool Ativo { get; set; } = true;
}

public class Divida
{
    public int Id { get; set; }
    public string Descricao { get; set; } = "";
    public int CategoriaId { get; set; }
    public int FormaPagamentoId { get; set; }
    public long ValorParcelaCents { get; set; }
    public int QtdParcelas { get; set; }
    public DateOnly PrimeiroVencimento { get; set; }
    public long ValorQuitacaoCents { get; set; }
    public int CriadoPorId { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public enum TipoManutencao { Preventiva, Corretiva }

/// <summary>Veículo da frota. O hodômetro é atualizado ao encerrar viagens e ao registrar manutenções.</summary>
public class Veiculo
{
    public int Id { get; set; }
    public string Placa { get; set; } = "";
    public string Modelo { get; set; } = "";
    public string Tipo { get; set; } = "Caminhão";
    public int? Ano { get; set; }
    public int HodometroKm { get; set; }
    /// <summary>Intervalo de revisão preventiva (km). Usado para alertar "revisão próxima".</summary>
    public int IntervaloRevisaoKm { get; set; } = 20000;
    public bool Ativo { get; set; } = true;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public class Manutencao
{
    public int Id { get; set; }
    public int VeiculoId { get; set; }
    public DateOnly Data { get; set; }
    public TipoManutencao Tipo { get; set; }
    public string Descricao { get; set; } = "";
    public int Km { get; set; }
    public long ValorCents { get; set; }
    public int? MovimentacaoId { get; set; }
    public int CriadoPorId { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

/// <summary>"Pote" (envelope): percentual do lucro reservado para um destino (ex.: reserva de manutenção).</summary>
public class Pote
{
    public int Id { get; set; }
    public string Nome { get; set; } = "";
    public decimal Percentual { get; set; }
    public string Cor { get; set; } = "#1A5FD9";
}

public class Viagem
{
    public int Id { get; set; }
    public int? VeiculoId { get; set; }
    public int? KmInicial { get; set; }
    public int? KmFinal { get; set; }
    public DateTime? IniciadaEm { get; set; }
    public DateTime? ConcluidaEm { get; set; }
    public string Veiculo { get; set; } = "Caminhão";
    public string Placa { get; set; } = "";
    public string OrigemCidade { get; set; } = "";
    public string OrigemUf { get; set; } = "";
    public string DestinoCidade { get; set; } = "";
    public string DestinoUf { get; set; } = "";
    public DateOnly Inicio { get; set; }
    public DateOnly PrevisaoChegada { get; set; }
    public StatusViagem Status { get; set; } = StatusViagem.Agendada;
    public string? Cliente { get; set; }
    public string? Telefone { get; set; }
    public string? Local { get; set; }
    public long? ValorCents { get; set; }
    public int? MotoristaId { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public class Movimentacao
{
    public int Id { get; set; }
    public Tipo Tipo { get; set; }
    public long ValorCents { get; set; }
    public string Descricao { get; set; } = "";
    public int CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }
    public int FormaPagamentoId { get; set; }
    public FormaPagamento? FormaPagamento { get; set; }
    public DateOnly DataVencimento { get; set; }
    public StatusMov Status { get; set; } = StatusMov.Pendente;
    public DateOnly? DataPagamento { get; set; }
    public string? ComprovanteArquivo { get; set; }
    public string? ComprovanteMime { get; set; }
    public int? DividaId { get; set; }
    public Divida? Divida { get; set; }
    public int? ParcelaNumero { get; set; }
    public int? ViagemId { get; set; }
    public Viagem? Viagem { get; set; }
    public int? VeiculoId { get; set; }
    /// <summary>Identificador gerado no celular (GUID) para lançamentos feitos offline: evita duplicar na sincronização.</summary>
    public string? ClientRef { get; set; }
    public int CriadoPorId { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

public class KinoDb : DbContext
{
    public KinoDb(DbContextOptions<KinoDb> options) : base(options) { }

    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<FormaPagamento> FormasPagamento => Set<FormaPagamento>();
    public DbSet<Divida> Dividas => Set<Divida>();
    public DbSet<Viagem> Viagens => Set<Viagem>();
    public DbSet<Movimentacao> Movimentacoes => Set<Movimentacao>();
    public DbSet<Veiculo> Veiculos => Set<Veiculo>();
    public DbSet<Manutencao> Manutencoes => Set<Manutencao>();
    public DbSet<Pote> Potes => Set<Pote>();

    // Enums gravados como texto no banco (legível ao mostrar o banco no vídeo)
    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        c.Properties<TipoManutencao>().HaveConversion<string>();
        c.Properties<Perfil>().HaveConversion<string>();
        c.Properties<Tipo>().HaveConversion<string>();
        c.Properties<StatusMov>().HaveConversion<string>();
        c.Properties<StatusViagem>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Usuario>().HasIndex(x => x.Email).IsUnique();
        b.Entity<Categoria>().HasIndex(x => x.Nome).IsUnique();
        b.Entity<FormaPagamento>().HasIndex(x => x.Nome).IsUnique();

        b.Entity<Divida>(e =>
        {
            e.HasOne<Categoria>().WithMany().HasForeignKey(x => x.CategoriaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FormaPagamento>().WithMany().HasForeignKey(x => x.FormaPagamentoId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Divida_Parcela", "\"ValorParcelaCents\" > 0");
                t.HasCheckConstraint("CK_Divida_Qtd", "\"QtdParcelas\" > 0");
                t.HasCheckConstraint("CK_Divida_Quitacao", "\"ValorQuitacaoCents\" >= 0");
            });
        });

        b.Entity<Viagem>(e =>
        {
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => x.MotoristaId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Veiculo>().WithMany().HasForeignKey(x => x.VeiculoId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("CK_Viagem_Km",
                "\"KmFinal\" IS NULL OR (\"KmInicial\" IS NOT NULL AND \"KmFinal\" >= \"KmInicial\")"));
        });

        b.Entity<Veiculo>(e =>
        {
            e.HasIndex(x => x.Placa).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("CK_Veiculo_Hodometro", "\"HodometroKm\" >= 0"));
        });

        b.Entity<Manutencao>(e =>
        {
            e.HasOne<Veiculo>().WithMany().HasForeignKey(x => x.VeiculoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Movimentacao>().WithMany().HasForeignKey(x => x.MovimentacaoId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Pote>().HasIndex(x => x.Nome).IsUnique();

        b.Entity<Movimentacao>(e =>
        {
            e.HasOne(x => x.Categoria).WithMany().HasForeignKey(x => x.CategoriaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.FormaPagamento).WithMany().HasForeignKey(x => x.FormaPagamentoId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Divida).WithMany().HasForeignKey(x => x.DividaId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Viagem).WithMany().HasForeignKey(x => x.ViagemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Veiculo>().WithMany().HasForeignKey(x => x.VeiculoId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.Status, x.DataVencimento });
            e.HasIndex(x => x.ClientRef).IsUnique(); // SQLite permite vários NULL em índice único
            // Regras também garantidas no banco: valor > 0; Pago exige data; Pendente não pode ter data
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Mov_Valor", "\"ValorCents\" > 0");
                t.HasCheckConstraint("CK_Mov_StatusData",
                    "(\"Status\" = 'Pago' AND \"DataPagamento\" IS NOT NULL) OR (\"Status\" = 'Pendente' AND \"DataPagamento\" IS NULL)");
            });
        });
    }
}
