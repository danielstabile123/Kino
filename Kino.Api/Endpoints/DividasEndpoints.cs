using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Kino.Api;

public record DividaReq(string? Descricao, int? CategoriaId, int? FormaPagamentoId, decimal? ValorParcela,
                        int? QtdParcelas, DateOnly? PrimeiroVencimento, decimal? ValorQuitacaoAntecipada,
                        int? SimularFalhaNaParcela);

public static class DividasEndpoints
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/debts").RequireAuthorization("Admin");

        /// Cria a dívida + N parcelas PENDENTES (Saída) em UMA transação.
        /// Se qualquer inserção falhar, tudo é desfeito (rollback), inclusive a dívida.
        g.MapPost("/", async (DividaReq r, KinoDb db, Flags flags, ClaimsPrincipal user) =>
        {
            var e = new Erros();
            var desc = Rules.Text(r.Descricao, "descricao", 200, e);
            var parcela = Rules.Money(r.ValorParcela, "valorParcela", e);
            if (r.QtdParcelas is null || r.QtdParcelas < 1 || r.QtdParcelas > 480)
                e.Add("qtdParcelas", "Quantidade de parcelas deve ser um número inteiro entre 1 e 480.");
            if (r.PrimeiroVencimento is null) e.Add("primeiroVencimento", "Vencimento da 1ª parcela é obrigatório.");

            long? quitacao = null;
            if (r.ValorQuitacaoAntecipada is null) e.Add("valorQuitacaoAntecipada", "Valor de quitação antecipada é obrigatório.");
            else quitacao = Rules.Money(r.ValorQuitacaoAntecipada, "valorQuitacaoAntecipada", e, allowZero: true);

            if (parcela is not null && quitacao is not null && r.QtdParcelas is not null
                && quitacao > parcela * r.QtdParcelas)
                e.Add("valorQuitacaoAntecipada", "Quitação antecipada não pode exceder o total das parcelas.");

            // padrões: categoria "Financiamento" e forma "Boleto"
            int? catId = r.CategoriaId ?? await db.Categorias.Where(c => c.Nome == "Financiamento").Select(c => (int?)c.Id).FirstOrDefaultAsync();
            int? formaId = r.FormaPagamentoId ?? await db.FormasPagamento.Where(f => f.Nome == "Boleto").Select(f => (int?)f.Id).FirstOrDefaultAsync();
            await Rules.CheckRefs(db, catId, formaId, Tipo.Saida, e);

            if (e.Any) return e.Result();
            if (r.SimularFalhaNaParcela is not null && !flags.AllowFailureSimulation)
                return Rules.Err(403, "Simulação de falha desabilitada (Dev:AllowFailureSimulation=false).");

            var qtd = r.QtdParcelas!.Value;
            var divida = new Divida
            {
                Descricao = desc!,
                CategoriaId = catId!.Value,
                FormaPagamentoId = formaId!.Value,
                ValorParcelaCents = parcela!.Value,
                QtdParcelas = qtd,
                PrimeiroVencimento = r.PrimeiroVencimento!.Value,
                ValorQuitacaoCents = quitacao!.Value,
                CriadoPorId = Rules.UserId(user),
            };

            await using var tx = await db.Database.BeginTransactionAsync();
            try
            {
                db.Dividas.Add(divida);
                await db.SaveChangesAsync(); // gera divida.Id

                for (int i = 1; i <= qtd; i++)
                {
                    if (r.SimularFalhaNaParcela == i)
                        throw new InvalidOperationException($"Falha simulada ao inserir a parcela {i}.");

                    db.Movimentacoes.Add(new Movimentacao
                    {
                        Tipo = Tipo.Saida,
                        ValorCents = divida.ValorParcelaCents,
                        Descricao = $"{divida.Descricao} ({i}/{qtd})",
                        CategoriaId = divida.CategoriaId,
                        FormaPagamentoId = divida.FormaPagamentoId,
                        // sempre a partir da data original: dia 31 -> último dia do mês, sem "deriva"
                        DataVencimento = divida.PrimeiroVencimento.AddMonths(i - 1),
                        Status = StatusMov.Pendente,
                        DividaId = divida.Id,
                        ParcelaNumero = i,
                        CriadoPorId = divida.CriadoPorId,
                    });
                    await db.SaveChangesAsync();
                }

                await tx.CommitAsync();
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                if (r.SimularFalhaNaParcela is not null)
                    return Rules.Err(500, $"{ex.Message} Operação desfeita (rollback); nenhum registro foi gravado.");
                throw;
            }

            var parcelas = await db.Movimentacoes.Include(m => m.Categoria).Include(m => m.FormaPagamento)
                .Where(m => m.DividaId == divida.Id).OrderBy(m => m.ParcelaNumero).ToListAsync();
            return Results.Created($"/debts/{divida.Id}", Dto.Divida(divida, parcelas.Select(Dto.Mov).ToList()));
        });

        g.MapGet("/", async (KinoDb db) =>
        {
            var dividas = await db.Dividas.OrderByDescending(d => d.Id).ToListAsync();
            var stats = await db.Movimentacoes.Where(m => m.DividaId != null)
                .GroupBy(m => m.DividaId)
                .Select(x => new { Id = x.Key, Total = x.Count(), Pagas = x.Count(m => m.Status == StatusMov.Pago) })
                .ToListAsync();
            return Results.Ok(dividas.Select(d =>
            {
                var s = stats.FirstOrDefault(x => x.Id == d.Id);
                var pagas = s?.Pagas ?? 0;
                return Dto.Divida(d, null, pagas, (s?.Total ?? 0) - pagas);
            }));
        });

        g.MapGet("/{id:int}", async (int id, KinoDb db) =>
        {
            var d = await db.Dividas.FindAsync(id);
            if (d is null) return Rules.Err(404, "Dívida não encontrada.");
            var parcelas = await db.Movimentacoes.Include(m => m.Categoria).Include(m => m.FormaPagamento)
                .Where(m => m.DividaId == id).OrderBy(m => m.ParcelaNumero).ToListAsync();
            return Results.Ok(Dto.Divida(d, parcelas.Select(Dto.Mov).ToList()));
        });
    }
}
