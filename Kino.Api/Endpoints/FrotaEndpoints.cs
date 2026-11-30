using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Kino.Api;

public record VeiculoReq(string? Placa, string? Modelo, string? Tipo, int? Ano, int? HodometroKm, int? IntervaloRevisaoKm, bool? Ativo);
public record ManutencaoReq(DateOnly? Data, TipoManutencao? Tipo, string? Descricao, int? Km, decimal? Valor,
                            int? FormaPagamentoId, bool? Pago);

/// Frota (veículos) e manutenções. Somente Admin. Motoristas listam usuários? não: /usuarios/motoristas é Admin.
public static class FrotaEndpoints
{
    private static readonly Regex PlacaRe = new("^[A-Z]{3}[A-Z0-9]{4}$", RegexOptions.Compiled);

    private static object Shape(Veiculo v, int? ultimaPreventivaKm, long custoCents, int kmRodados) => new
    {
        v.Id, v.Placa, v.Modelo, v.Tipo, v.Ano, v.HodometroKm, v.IntervaloRevisaoKm, v.Ativo,
        // próxima revisão = última preventiva (ou 0) + intervalo
        ProximaRevisaoKm = Proxima(v, ultimaPreventivaKm),
        RevisaoVencida = v.HodometroKm >= Proxima(v, ultimaPreventivaKm),
        RevisaoEmBreve = v.HodometroKm >= Proxima(v, ultimaPreventivaKm) - 2000,
        CustoTotal = custoCents / 100m,
        KmRodados = kmRodados,
        CustoPorKm = kmRodados > 0 ? Math.Round(custoCents / 100m / kmRodados, 2) : (decimal?)null,
    };

    // Sem preventiva registrada: próxima revisão é o próximo múltiplo do intervalo acima do hodômetro
    private static int Proxima(Veiculo v, int? ultimaPreventivaKm) =>
        ultimaPreventivaKm is int u ? u + v.IntervaloRevisaoKm : (v.HodometroKm / v.IntervaloRevisaoKm + 1) * v.IntervaloRevisaoKm;

    public static void Map(WebApplication app)
    {
        app.MapGet("/usuarios/motoristas", async (KinoDb db) =>
            Results.Ok(await db.Usuarios.Where(u => u.Perfil == Perfil.Motorista).OrderBy(u => u.Nome)
                .Select(u => new { u.Id, u.Nome, u.Email }).ToListAsync()))
            .RequireAuthorization("Admin");

        var g = app.MapGroup("/veiculos").RequireAuthorization("Admin");

        g.MapGet("/", async (bool? ativos, KinoDb db) =>
        {
            var q = db.Veiculos.AsQueryable();
            if (ativos == true) q = q.Where(v => v.Ativo);
            var veiculos = await q.OrderBy(v => v.Placa).ToListAsync();
            var prev = await db.Manutencoes.Where(m => m.Tipo == TipoManutencao.Preventiva)
                .GroupBy(m => m.VeiculoId).Select(x => new { Id = x.Key, Km = x.Max(m => m.Km) }).ToListAsync();
            var custos = await db.Movimentacoes.Where(m => m.VeiculoId != null && m.Tipo == Tipo.Saida && m.Status == StatusMov.Pago)
                .GroupBy(m => m.VeiculoId).Select(x => new { Id = x.Key, Total = x.Sum(m => m.ValorCents) }).ToListAsync();
            var km = await db.Viagens.Where(v => v.VeiculoId != null && v.KmFinal != null && v.KmInicial != null)
                .GroupBy(v => v.VeiculoId).Select(x => new { Id = x.Key, Km = x.Sum(v => v.KmFinal!.Value - v.KmInicial!.Value) }).ToListAsync();
            return Results.Ok(veiculos.Select(v => Shape(v,
                prev.FirstOrDefault(p => p.Id == v.Id)?.Km,
                custos.FirstOrDefault(c => c.Id == v.Id)?.Total ?? 0,
                km.FirstOrDefault(k => k.Id == v.Id)?.Km ?? 0)));
        });

        g.MapGet("/{id:int}", async (int id, KinoDb db) =>
        {
            var v = await db.Veiculos.FindAsync(id);
            if (v is null) return Rules.Err(404, "Veículo não encontrado.");
            var ultima = await db.Manutencoes.Where(m => m.VeiculoId == id && m.Tipo == TipoManutencao.Preventiva)
                .MaxAsync(m => (int?)m.Km);
            var custo = await db.Movimentacoes.Where(m => m.VeiculoId == id && m.Tipo == Tipo.Saida && m.Status == StatusMov.Pago).SumAsync(m => (long?)m.ValorCents) ?? 0;
            var km = await db.Viagens.Where(x => x.VeiculoId == id && x.KmFinal != null && x.KmInicial != null)
                .SumAsync(x => (int?)(x.KmFinal!.Value - x.KmInicial!.Value)) ?? 0;
            return Results.Ok(Shape(v, ultima, custo, km));
        });

        g.MapPost("/", async (VeiculoReq r, KinoDb db) =>
        {
            var (v, erro) = await Validar(r, db, null);
            if (erro is not null) return erro;
            db.Veiculos.Add(v!);
            await db.SaveChangesAsync();
            return Results.Created($"/veiculos/{v!.Id}", Shape(v, null, 0, 0));
        });

        g.MapPut("/{id:int}", async (int id, VeiculoReq r, KinoDb db) =>
        {
            var atual = await db.Veiculos.FindAsync(id);
            if (atual is null) return Rules.Err(404, "Veículo não encontrado.");
            var (v, erro) = await Validar(r, db, atual);
            if (erro is not null) return erro;
            await db.SaveChangesAsync();
            return Results.Ok(Shape(v!, null, 0, 0));
        });

        // Exclusão lógica: veículo com histórico é apenas desativado
        g.MapDelete("/{id:int}", async (int id, KinoDb db) =>
        {
            var v = await db.Veiculos.FindAsync(id);
            if (v is null) return Rules.Err(404, "Veículo não encontrado.");
            var emUso = await db.Viagens.AnyAsync(x => x.VeiculoId == id) || await db.Manutencoes.AnyAsync(m => m.VeiculoId == id);
            if (emUso) v.Ativo = false; else db.Veiculos.Remove(v);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        g.MapGet("/{id:int}/manutencoes", async (int id, KinoDb db) =>
        {
            if (!await db.Veiculos.AnyAsync(v => v.Id == id)) return Rules.Err(404, "Veículo não encontrado.");
            var list = await db.Manutencoes.Where(m => m.VeiculoId == id)
                .OrderByDescending(m => m.Data).ThenByDescending(m => m.Id).ToListAsync();
            return Results.Ok(list.Select(m => new
            {
                m.Id, m.VeiculoId, m.Data, Tipo = m.Tipo.ToString(), m.Descricao, m.Km, Valor = m.ValorCents / 100m, m.MovimentacaoId,
            }));
        });

        // Registra manutenção + SAÍDA na categoria "Manutenção" (mesma transação) e atualiza o hodômetro
        g.MapPost("/{id:int}/manutencoes", async (int id, ManutencaoReq r, KinoDb db, ClaimsPrincipal user) =>
        {
            var v = await db.Veiculos.FindAsync(id);
            if (v is null) return Rules.Err(404, "Veículo não encontrado.");
            var e = new Erros();
            if (r.Data is null) e.Add("data", "Data é obrigatória.");
            if (r.Tipo is null) e.Add("tipo", "Tipo é obrigatório (Preventiva ou Corretiva).");
            var desc = Rules.Text(r.Descricao, "descricao", 200, e);
            if (r.Km is null || r.Km < 0) e.Add("km", "Km do hodômetro é obrigatório.");
            var cents = Rules.Money(r.Valor, "valor", e);
            var catId = await db.Categorias.Where(c => c.Nome == "Manutenção").Select(c => (int?)c.Id).FirstOrDefaultAsync();
            var formaId = r.FormaPagamentoId ?? await db.FormasPagamento.Where(f => f.Nome == "PIX").Select(f => (int?)f.Id).FirstOrDefaultAsync();
            await Rules.CheckRefs(db, catId, formaId, Tipo.Saida, e);
            if (e.Any) return e.Result();

            var pago = r.Pago ?? true;
            await using var tx = await db.Database.BeginTransactionAsync();
            var mov = new Movimentacao
            {
                Tipo = Tipo.Saida, ValorCents = cents!.Value, Descricao = $"Manutenção {v.Placa}: {desc}",
                CategoriaId = catId!.Value, FormaPagamentoId = formaId!.Value, DataVencimento = r.Data!.Value,
                Status = pago ? StatusMov.Pago : StatusMov.Pendente, DataPagamento = pago ? r.Data : null,
                VeiculoId = v.Id, CriadoPorId = Rules.UserId(user),
            };
            db.Movimentacoes.Add(mov);
            await db.SaveChangesAsync();
            var m = new Manutencao
            {
                VeiculoId = v.Id, Data = r.Data.Value, Tipo = r.Tipo!.Value, Descricao = desc!, Km = r.Km!.Value,
                ValorCents = cents.Value, MovimentacaoId = mov.Id, CriadoPorId = Rules.UserId(user),
            };
            db.Manutencoes.Add(m);
            if (r.Km > v.HodometroKm) v.HodometroKm = r.Km.Value;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return Results.Created($"/veiculos/{id}/manutencoes/{m.Id}", new
            {
                m.Id, m.VeiculoId, m.Data, Tipo = m.Tipo.ToString(), m.Descricao, m.Km, Valor = m.ValorCents / 100m, m.MovimentacaoId,
            });
        });
    }

    private static async Task<(Veiculo?, IResult?)> Validar(VeiculoReq r, KinoDb db, Veiculo? atual)
    {
        var e = new Erros();
        var placa = r.Placa?.Trim().ToUpperInvariant().Replace("-", "");
        if (placa is null || !PlacaRe.IsMatch(placa)) e.Add("placa", "Placa inválida (ex.: ABC1D23).");
        var modelo = Rules.Text(r.Modelo, "modelo", 60, e);
        var tipo = Rules.Text(r.Tipo, "tipo", 30, e, required: false) ?? "Caminhão";
        if (r.Ano is not null && (r.Ano < 1950 || r.Ano > DateTime.Now.Year + 1)) e.Add("ano", "Ano inválido.");
        if (r.HodometroKm is null || r.HodometroKm < 0) e.Add("hodometroKm", "Hodômetro é obrigatório (km).");
        if (atual is not null && r.HodometroKm < atual.HodometroKm)
            e.Add("hodometroKm", $"Hodômetro não pode diminuir (atual: {atual.HodometroKm:N0} km).");
        if (r.IntervaloRevisaoKm is not null && (r.IntervaloRevisaoKm < 1000 || r.IntervaloRevisaoKm > 200_000))
            e.Add("intervaloRevisaoKm", "Intervalo de revisão entre 1.000 e 200.000 km.");
        if (e.Any) return (null, e.Result());
        if (await db.Veiculos.AnyAsync(v => v.Placa == placa && (atual == null || v.Id != atual.Id)))
            return (null, Rules.Err(409, "Já existe um veículo com essa placa."));

        var v = atual ?? new Veiculo();
        v.Placa = placa!;
        v.Modelo = modelo!;
        v.Tipo = tipo;
        v.Ano = r.Ano;
        v.HodometroKm = r.HodometroKm!.Value;
        v.IntervaloRevisaoKm = r.IntervaloRevisaoKm ?? v.IntervaloRevisaoKm;
        v.Ativo = r.Ativo ?? v.Ativo;
        return (v, null);
    }
}
