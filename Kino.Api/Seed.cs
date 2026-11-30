using Microsoft.EntityFrameworkCore;

namespace Kino.Api;

/// Dados de demonstração (contas e valores FICTÍCIOS). Idempotente: só cria o que ainda não existe.
public static class Seed
{
    public static void Run(KinoDb db, IConfiguration cfg)
    {
        var adminPass = cfg["Seed:AdminPassword"] ?? "admin123";
        var driverPass = cfg["Seed:DriverPassword"] ?? "motorista123";

        if (!db.Usuarios.Any())
        {
            db.Usuarios.AddRange(
                new Usuario { Nome = "Gabriel (Financeiro)", Email = "admin@kino.com", Perfil = Perfil.Admin, SenhaHash = BCrypt.Net.BCrypt.HashPassword(adminPass) },
                new Usuario { Nome = "Carlos (Motorista)", Email = "motorista@kino.com", Perfil = Perfil.Motorista, SenhaHash = BCrypt.Net.BCrypt.HashPassword(driverPass) });
            db.SaveChanges();
        }

        if (!db.Categorias.Any())
        {
            db.Categorias.AddRange(
                new Categoria { Nome = "Frete", Tipo = Tipo.Entrada },
                new Categoria { Nome = "Outras receitas", Tipo = Tipo.Entrada },
                new Categoria { Nome = "Combustível", Tipo = Tipo.Saida },
                new Categoria { Nome = "Manutenção", Tipo = Tipo.Saida },
                new Categoria { Nome = "Pedágio", Tipo = Tipo.Saida },
                new Categoria { Nome = "Salários", Tipo = Tipo.Saida },
                new Categoria { Nome = "Financiamento", Tipo = Tipo.Saida },
                new Categoria { Nome = "Alimentação/Estadia", Tipo = Tipo.Saida },
                new Categoria { Nome = "Outras despesas", Tipo = Tipo.Saida });
            db.SaveChanges();
        }

        if (!db.FormasPagamento.Any())
        {
            db.FormasPagamento.AddRange(
                new FormaPagamento { Nome = "Dinheiro" },
                new FormaPagamento { Nome = "PIX" },
                new FormaPagamento { Nome = "Cartão de crédito" },
                new FormaPagamento { Nome = "Cartão de débito" },
                new FormaPagamento { Nome = "Boleto" },
                new FormaPagamento { Nome = "Transferência" });
            db.SaveChanges();
        }

        if (!db.Potes.Any())
        {
            db.Potes.AddRange(
                new Pote { Nome = "Pró-labore", Percentual = 35, Cor = "#1A5FD9" },
                new Pote { Nome = "Reinvestimento na frota", Percentual = 20, Cor = "#10B981" },
                new Pote { Nome = "Reserva de manutenção", Percentual = 15, Cor = "#F59E0B" },
                new Pote { Nome = "Impostos", Percentual = 12, Cor = "#EF4444" },
                new Pote { Nome = "Reserva de emergência", Percentual = 10, Cor = "#8B5CF6" });
            db.SaveChanges();
        }

        if (cfg.GetValue("Seed:DemoData", true) && !db.Viagens.Any() && !db.Veiculos.Any()) DemoOperacao(db);
    }

    private record Rota(string O, string Ouf, string D, string Duf, int Km, long FreteCents);

    /// Histórico de ~6 meses de operação para os dashboards terem o que mostrar (valores fictícios).
    private static void DemoOperacao(KinoDb db)
    {
        int Cat(string n) => db.Categorias.First(c => c.Nome == n).Id;
        int Forma(string n) => db.FormasPagamento.First(f => f.Nome == n).Id;
        var admin = db.Usuarios.First(u => u.Perfil == Perfil.Admin).Id;
        var driver = db.Usuarios.First(u => u.Perfil == Perfil.Motorista).Id;
        var hoje = Rules.Today();
        var mesAtual = new DateOnly(hoje.Year, hoje.Month, 1);

        var frota = new[]
        {
            new Veiculo { Placa = "RMS34A0", Modelo = "Volvo FH 540", Tipo = "Caminhão", Ano = 2021, HodometroKm = 112_000, IntervaloRevisaoKm = 20_000 },
            new Veiculo { Placa = "RMS72B1", Modelo = "Scania R 450", Tipo = "Caminhão", Ano = 2019, HodometroKm = 78_500, IntervaloRevisaoKm = 20_000 },
            new Veiculo { Placa = "QWE4F56", Modelo = "Mercedes Accelo 1016", Tipo = "Caminhão 3/4", Ano = 2022, HodometroKm = 41_300, IntervaloRevisaoKm = 15_000 },
        };
        db.Veiculos.AddRange(frota);
        db.SaveChanges();

        var rotas = new[]
        {
            new Rota("Belo Horizonte", "MG", "São Paulo", "SP", 590, 450_000),
            new Rota("Uberlândia", "MG", "Campinas", "SP", 520, 320_000),
            new Rota("Contagem", "MG", "Rio de Janeiro", "RJ", 440, 360_000),
            new Rota("Betim", "MG", "Vitória", "ES", 520, 390_000),
            new Rota("Juiz de Fora", "MG", "Curitiba", "PR", 1050, 720_000),
            new Rota("Montes Claros", "MG", "Salvador", "BA", 960, 680_000),
        };
        var clientes = new[] { "RL Distribuidora", "Transp. Alfa", "Mineração Serra Azul", "Atacadão Central", "Agro Vale" };

        Movimentacao Mov(Tipo t, long cents, string desc, string cat, string forma, DateOnly data, bool pago,
                         Viagem? v = null, int? veiculoId = null) => new()
        {
            Tipo = t, ValorCents = cents, Descricao = desc, CategoriaId = Cat(cat), FormaPagamentoId = Forma(forma),
            DataVencimento = data, Status = pago ? StatusMov.Pago : StatusMov.Pendente, DataPagamento = pago ? data : null,
            Viagem = v, VeiculoId = veiculoId ?? v?.VeiculoId, CriadoPorId = admin,
        };

        int n = 0;
        // Últimos meses: viagens concluídas, combustível, pedágio e salário
        for (int back = 5; back >= 0; back--)
        {
            var mes = mesAtual.AddMonths(-back);
            int viagensNoMes = back == 0 ? 3 : 4;
            for (int i = 0; i < viagensNoMes; i++, n++)
            {
                var r = rotas[n % rotas.Length];
                var vei = frota[n % frota.Length];
                var ini = mes.AddDays(2 + i * 7);
                if (ini > hoje.AddDays(-3)) ini = hoje.AddDays(-3 - i);
                var fimV = ini.AddDays(r.Km > 800 ? 2 : 1);
                var kmReal = r.Km + (n * 37 % 60); // pequena variação determinística
                var v = new Viagem
                {
                    VeiculoId = vei.Id, Veiculo = vei.Tipo, Placa = vei.Placa,
                    OrigemCidade = r.O, OrigemUf = r.Ouf, DestinoCidade = r.D, DestinoUf = r.Duf,
                    Inicio = ini, PrevisaoChegada = fimV, Status = StatusViagem.Concluida,
                    Cliente = clientes[n % clientes.Length], ValorCents = r.FreteCents, MotoristaId = driver,
                    KmInicial = vei.HodometroKm, KmFinal = vei.HodometroKm + kmReal,
                    IniciadaEm = ini.ToDateTime(new TimeOnly(6, 0)).ToUniversalTime(),
                    ConcluidaEm = fimV.ToDateTime(new TimeOnly(18, 0)).ToUniversalTime(),
                };
                vei.HodometroKm += kmReal;
                db.Viagens.Add(v);
                db.Movimentacoes.Add(Mov(Tipo.Entrada, r.FreteCents, $"Frete {r.O} → {r.D} ({vei.Placa})", "Frete", "PIX", fimV, true, v));
                // diesel ~ R$ 6,10/L a ~2,6 km/L => ~R$ 2,35/km; pedágio ~R$ 0,28/km
                db.Movimentacoes.Add(Mov(Tipo.Saida, kmReal * 235L, $"Combustível - {r.O} → {r.D} ({vei.Placa})", "Combustível", "Cartão de débito", ini, true, v));
                db.Movimentacoes.Add(Mov(Tipo.Saida, kmReal * 28L, $"Pedágio - {r.O} → {r.D} ({vei.Placa})", "Pedágio", "Cartão de crédito", ini, true, v));
            }
            var diaSalario = mes.AddDays(4);
            if (diaSalario <= hoje)
                db.Movimentacoes.Add(Mov(Tipo.Saida, 420_000, $"Salário motorista {mes:MM/yyyy}", "Salários", "Transferência", diaSalario, true));
        }
        db.SaveChanges();

        // Manutenções (geram saída "Manutenção" vinculada ao veículo)
        void Manut(Veiculo v, int mesesAtras, TipoManutencao t, string desc, long cents, int kmAntes)
        {
            var data = mesAtual.AddMonths(-mesesAtras).AddDays(14);
            if (data > hoje) data = hoje.AddDays(-1);
            var mov = Mov(Tipo.Saida, cents, $"Manutenção {v.Placa}: {desc}", "Manutenção", "PIX", data, true, null, v.Id);
            db.Movimentacoes.Add(mov);
            db.SaveChanges();
            db.Manutencoes.Add(new Manutencao
            {
                VeiculoId = v.Id, Data = data, Tipo = t, Descricao = desc, Km = Math.Max(0, v.HodometroKm - kmAntes),
                ValorCents = cents, MovimentacaoId = mov.Id, CriadoPorId = admin,
            });
        }
        Manut(frota[0], 4, TipoManutencao.Preventiva, "Revisão completa (óleo, filtros)", 185_000, 4_000);
        Manut(frota[1], 2, TipoManutencao.Corretiva, "Troca de pastilhas e discos de freio", 238_000, 1_200);
        Manut(frota[2], 1, TipoManutencao.Preventiva, "Revisão 40 mil km", 96_000, 2_000);
        Manut(frota[0], 0, TipoManutencao.Corretiva, "Reparo no sistema de arrefecimento", 74_000, 300);
        db.SaveChanges();

        // Viagem EM ANDAMENTO (o motorista encerra no vídeo) e uma AGENDADA (o motorista abre no vídeo)
        var emAndamento = new Viagem
        {
            VeiculoId = frota[0].Id, Veiculo = frota[0].Tipo, Placa = frota[0].Placa,
            OrigemCidade = "Belo Horizonte", OrigemUf = "MG", DestinoCidade = "São Paulo", DestinoUf = "SP",
            Inicio = hoje, PrevisaoChegada = hoje.AddDays(1), Status = StatusViagem.EmAndamento,
            Cliente = "RL Distribuidora", Telefone = "(11) 99916-1718", Local = "Av. das Indústrias, 1000 - Centro",
            ValorCents = 450_000, MotoristaId = driver, KmInicial = frota[0].HodometroKm,
            IniciadaEm = DateTime.UtcNow.AddHours(-3),
        };
        var agendada = new Viagem
        {
            VeiculoId = frota[1].Id, Veiculo = frota[1].Tipo, Placa = frota[1].Placa,
            OrigemCidade = "Uberlândia", OrigemUf = "MG", DestinoCidade = "Campinas", DestinoUf = "SP",
            Inicio = hoje.AddDays(1), PrevisaoChegada = hoje.AddDays(2), Status = StatusViagem.Agendada,
            Cliente = "Transp. Alfa", Telefone = "(19) 98888-1234", Local = "Rod. Anhanguera, km 98",
            ValorCents = 320_000, MotoristaId = driver,
        };
        db.Viagens.AddRange(emAndamento, agendada);
        db.Movimentacoes.Add(Mov(Tipo.Entrada, 450_000, $"Frete Belo Horizonte → São Paulo ({frota[0].Placa})", "Frete", "PIX", emAndamento.PrevisaoChegada, false, emAndamento));
        db.Movimentacoes.Add(Mov(Tipo.Entrada, 320_000, $"Frete Uberlândia → Campinas ({frota[1].Placa})", "Frete", "PIX", agendada.PrevisaoChegada, false, agendada));
        db.Movimentacoes.Add(Mov(Tipo.Saida, 85_050, $"Combustível - Belo Horizonte → São Paulo ({frota[0].Placa})", "Combustível", "Cartão de débito", hoje, true, emAndamento));

        // Financiamento do Scania: 24 parcelas; as já vencidas estão pagas
        var primeira = mesAtual.AddMonths(-4).AddDays(9);
        var divida = new Divida
        {
            Descricao = "Financiamento Scania R 450", CategoriaId = Cat("Financiamento"), FormaPagamentoId = Forma("Boleto"),
            ValorParcelaCents = 250_000, QtdParcelas = 24, PrimeiroVencimento = primeira, ValorQuitacaoCents = 4_800_000,
            CriadoPorId = admin,
        };
        db.Dividas.Add(divida);
        db.SaveChanges();
        for (int i = 1; i <= 24; i++)
        {
            var venc = primeira.AddMonths(i - 1);
            var pago = venc <= hoje;
            db.Movimentacoes.Add(new Movimentacao
            {
                Tipo = Tipo.Saida, ValorCents = 250_000, Descricao = $"Financiamento Scania R 450 ({i}/24)",
                CategoriaId = divida.CategoriaId, FormaPagamentoId = divida.FormaPagamentoId, DataVencimento = venc,
                Status = pago ? StatusMov.Pago : StatusMov.Pendente, DataPagamento = pago ? venc : null,
                DividaId = divida.Id, ParcelaNumero = i, VeiculoId = frota[1].Id, CriadoPorId = admin,
            });
        }
        db.SaveChanges();
    }
}
