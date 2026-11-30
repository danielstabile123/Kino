using Microsoft.EntityFrameworkCore;

namespace Kino.Api;

public static class SaldoEndpoints
{
    /// Saldo atual = Σ entradas PAGAS − Σ saídas PAGAS (somente status Pago).
    public static async Task<long> SaldoAtualCents(KinoDb db) =>
        await db.Movimentacoes.Where(m => m.Status == StatusMov.Pago)
            .SumAsync(m => (long?)(m.Tipo == Tipo.Entrada ? m.ValorCents : -m.ValorCents)) ?? 0L;

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/balance").RequireAuthorization("Admin");

        g.MapGet("/", async (KinoDb db) => Results.Ok(new { saldoAtual = await SaldoAtualCents(db) / 100m }));

        // ?meses=6 limita a janela; ?referencia=yyyy-MM-dd simula "hoje" (útil para a demo)
        g.MapGet("/projecao", async (int? meses, string? referencia, KinoDb db) =>
        {
            var hoje = Rules.Today();
            if (referencia is not null)
            {
                var d = Rules.ParseDate(referencia);
                if (d is null) return Rules.Err(400, "referencia inválida (yyyy-MM-dd).");
                hoje = d.Value;
            }
            if (meses is not null && (meses < 1 || meses > 600)) return Rules.Err(400, "meses inválido.");

            var mesAtual = new DateOnly(hoje.Year, hoje.Month, 1);
            var saldoAtual = await SaldoAtualCents(db);

            // Somente PENDENTES (os pagos já estão no saldo atual: nunca contados duas vezes).
            // Pendências vencidas (mês anterior ao atual) entram no mês corrente.
            var pend = await db.Movimentacoes.Where(m => m.Status == StatusMov.Pendente)
                .Select(m => new { m.DataVencimento, m.Tipo, m.ValorCents }).ToListAsync();

            var porMes = pend
                .Select(p =>
                {
                    var mes = new DateOnly(p.DataVencimento.Year, p.DataVencimento.Month, 1);
                    return new { Mes = mes < mesAtual ? mesAtual : mes, p.Tipo, p.ValorCents };
                })
                .GroupBy(x => x.Mes)
                .ToDictionary(x => x.Key, x => x.ToList());

            var ultimo = porMes.Count > 0 ? porMes.Keys.Max() : mesAtual;
            var total = (ultimo.Year - mesAtual.Year) * 12 + (ultimo.Month - mesAtual.Month) + 1;
            if (meses is not null) total = Math.Min(total, meses.Value);

            var lista = new List<object>();
            var acumulado = saldoAtual;
            for (int i = 0; i < total; i++)
            {
                var mes = mesAtual.AddMonths(i);
                long ent = 0, sai = 0;
                int qtd = 0;
                if (porMes.TryGetValue(mes, out var itens))
                {
                    ent = itens.Where(x => x.Tipo == Tipo.Entrada).Sum(x => x.ValorCents);
                    sai = itens.Where(x => x.Tipo == Tipo.Saida).Sum(x => x.ValorCents);
                    qtd = itens.Count;
                }
                acumulado += ent - sai;
                lista.Add(new
                {
                    mes = Rules.YM(mes),
                    entradasPendentes = ent / 100m,
                    saidasPendentes = sai / 100m,
                    resultadoDoMes = (ent - sai) / 100m,
                    saldoProjetado = acumulado / 100m,
                    lancamentos = qtd,
                });
            }

            return Results.Ok(new { saldoAtual = saldoAtual / 100m, mesReferencia = Rules.YM(mesAtual), projecao = lista });
        });
    }
}
