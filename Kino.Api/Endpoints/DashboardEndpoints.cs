using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Kino.Api;

public record PoteReq(string? Nome, decimal? Percentual, string? Cor);

/// Dashboards de BI (somente Admin): lucro, custo por km, despesas por categoria, por veículo, série mensal e potes.
/// Regime de CAIXA: considera lançamentos PAGOS pela data de pagamento dentro do período.
public static class DashboardEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/dashboard", async (string? de, string? ate, int? meses, KinoDb db) =>
        {
            var hoje = Rules.Today();
            var fim = Rules.ParseDate(ate) ?? hoje;
            var ini = Rules.ParseDate(de) ?? new DateOnly(fim.Year, fim.Month, 1);
            if (ini > fim) return Rules.Err(400, "Data inicial maior que a final.");
            var nMeses = Math.Clamp(meses ?? 6, 1, 24);

            var serieIni = new DateOnly(fim.Year, fim.Month, 1).AddMonths(-(nMeses - 1));
            var menor = ini < serieIni ? ini : serieIni;

            var pagos = await db.Movimentacoes.Include(m => m.Categoria)
                .Where(m => m.Status == StatusMov.Pago && m.DataPagamento >= menor && m.DataPagamento <= fim)
                .Select(m => new { m.Tipo, m.ValorCents, m.DataPagamento, Categoria = m.Categoria!.Nome, m.VeiculoId })
                .ToListAsync();
            var periodo = pagos.Where(m => m.DataPagamento >= ini).ToList();

            long receitas = periodo.Where(m => m.Tipo == Tipo.Entrada).Sum(m => m.ValorCents);
            long despesas = periodo.Where(m => m.Tipo == Tipo.Saida).Sum(m => m.ValorCents);
            long lucro = receitas - despesas;

            // Km rodados: viagens CONCLUÍDAS no período (data de conclusão)
            var iniDt = ini.ToDateTime(TimeOnly.MinValue).ToUniversalTime();
            var fimDt = fim.AddDays(1).ToDateTime(TimeOnly.MinValue).ToUniversalTime();
            var viagens = await db.Viagens
                .Where(v => v.Status == StatusViagem.Concluida && v.KmFinal != null && v.KmInicial != null
                            && v.ConcluidaEm >= iniDt && v.ConcluidaEm < fimDt)
                .Select(v => new { v.VeiculoId, v.Placa, Km = v.KmFinal!.Value - v.KmInicial!.Value })
                .ToListAsync();
            int km = viagens.Sum(v => v.Km);

            decimal? PorKm(long cents) => km > 0 ? Math.Round(cents / 100m / km, 2) : null;

            var porCategoria = periodo.Where(m => m.Tipo == Tipo.Saida)
                .GroupBy(m => m.Categoria)
                .Select(x => new { categoria = x.Key, valor = x.Sum(m => m.ValorCents) / 100m,
                                   percentual = despesas > 0 ? Math.Round(x.Sum(m => m.ValorCents) * 100m / despesas, 1) : 0 })
                .OrderByDescending(x => x.valor).ToList();

            var veiculos = await db.Veiculos.ToListAsync();
            var porVeiculo = veiculos.Select(v =>
            {
                var rec = periodo.Where(m => m.VeiculoId == v.Id && m.Tipo == Tipo.Entrada).Sum(m => m.ValorCents);
                var des = periodo.Where(m => m.VeiculoId == v.Id && m.Tipo == Tipo.Saida).Sum(m => m.ValorCents);
                var k = viagens.Where(x => x.VeiculoId == v.Id).Sum(x => x.Km);
                return new
                {
                    veiculoId = v.Id, placa = v.Placa, modelo = v.Modelo, km = k,
                    receitas = rec / 100m, despesas = des / 100m, lucro = (rec - des) / 100m,
                    custoPorKm = k > 0 ? Math.Round(des / 100m / k, 2) : (decimal?)null,
                };
            }).Where(x => x.km > 0 || x.receitas > 0 || x.despesas > 0).OrderByDescending(x => x.lucro).ToList();

            var serie = Enumerable.Range(0, nMeses).Select(i =>
            {
                var m0 = serieIni.AddMonths(i);
                var m1 = m0.AddMonths(1);
                var doMes = pagos.Where(m => m.DataPagamento >= m0 && m.DataPagamento < m1).ToList();
                var r = doMes.Where(m => m.Tipo == Tipo.Entrada).Sum(m => m.ValorCents);
                var d = doMes.Where(m => m.Tipo == Tipo.Saida).Sum(m => m.ValorCents);
                return new
                {
                    mes = Rules.YM(m0),
                    rotulo = m0.ToString("MMM/yy", new CultureInfo("pt-BR")),
                    receitas = r / 100m, despesas = d / 100m, lucro = (r - d) / 100m,
                };
            }).ToList();

            var potes = await db.Potes.OrderBy(p => p.Id).ToListAsync();
            var base_ = Math.Max(lucro, 0) / 100m;
            var listaPotes = potes.Select(p => new
            {
                p.Id, p.Nome, p.Percentual, p.Cor, valor = Math.Round(base_ * p.Percentual / 100m, 2),
            }).ToList();
            var livrePct = 100m - potes.Sum(p => p.Percentual);

            var pend = await db.Movimentacoes.Where(m => m.Status == StatusMov.Pendente)
                .Select(m => new { m.Tipo, m.ValorCents }).ToListAsync();

            return Results.Ok(new
            {
                periodo = new { de = ini, ate = fim },
                receitas = receitas / 100m,
                despesas = despesas / 100m,
                lucro = lucro / 100m,
                margem = receitas > 0 ? Math.Round(lucro * 100m / receitas, 1) : (decimal?)null,
                kmRodados = km,
                viagensConcluidas = viagens.Count,
                viagensEmAndamento = await db.Viagens.CountAsync(v => v.Status == StatusViagem.EmAndamento),
                custoPorKm = PorKm(despesas),
                receitaPorKm = PorKm(receitas),
                lucroPorKm = PorKm(lucro),
                saldoAtual = await SaldoEndpoints.SaldoAtualCents(db) / 100m,
                aReceber = pend.Where(p => p.Tipo == Tipo.Entrada).Sum(p => p.ValorCents) / 100m,
                aPagar = pend.Where(p => p.Tipo == Tipo.Saida).Sum(p => p.ValorCents) / 100m,
                despesasPorCategoria = porCategoria,
                porVeiculo,
                serieMensal = serie,
                potes = listaPotes,
                poteLivre = new { percentual = livrePct, valor = Math.Round(base_ * livrePct / 100m, 2) },
            });
        }).RequireAuthorization("Admin");

        var p = app.MapGroup("/potes").RequireAuthorization("Admin");
        p.MapGet("/", async (KinoDb db) => Results.Ok(await db.Potes.OrderBy(x => x.Id).ToListAsync()));

        // Substitui a configuração inteira de potes (soma dos percentuais <= 100%)
        p.MapPut("/", async (List<PoteReq> req, KinoDb db) =>
        {
            var e = new Erros();
            var novos = new List<Pote>();
            for (int i = 0; i < req.Count; i++)
            {
                var nome = Rules.Text(req[i].Nome, $"[{i}].nome", 40, e);
                if (req[i].Percentual is null or <= 0 or > 100) e.Add($"[{i}].percentual", "Percentual entre 0 e 100.");
                if (nome is not null && req[i].Percentual is not null)
                    novos.Add(new Pote { Nome = nome, Percentual = req[i].Percentual!.Value, Cor = req[i].Cor ?? "#1A5FD9" });
            }
            if (novos.Sum(x => x.Percentual) > 100) e.Add("percentual", "A soma dos potes não pode passar de 100%.");
            if (novos.Select(x => x.Nome).Distinct(StringComparer.OrdinalIgnoreCase).Count() != novos.Count) e.Add("nome", "Nomes repetidos.");
            if (e.Any) return e.Result();
            db.Potes.RemoveRange(db.Potes);
            await db.SaveChangesAsync();
            db.Potes.AddRange(novos);
            await db.SaveChangesAsync();
            return Results.Ok(novos);
        });
    }
}
