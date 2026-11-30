using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Kino.Api;

public record ViagemReq(string? Veiculo, string? Placa, string? OrigemCidade, string? OrigemUf, string? DestinoCidade,
                        string? DestinoUf, DateOnly? Inicio, DateOnly? PrevisaoChegada, string? Cliente,
                        string? Telefone, string? Local, decimal? Valor, int? MotoristaId, int? VeiculoId);
public record StatusReq(StatusViagem? Status);
public record KmReq(int? Km);
public record DespesaViagemReq(int? CategoriaId, int? FormaPagamentoId, decimal? Valor, string? Descricao,
                               DateOnly? Data, string? ClientRef);

public static class ViagensEndpoints
{
    private static readonly Regex PlacaRe = new("^[A-Z]{3}[A-Z0-9]{4}$", RegexOptions.Compiled);

    /// O lançamento do FRETE é a única ENTRADA vinculada à viagem; as SAÍDAS vinculadas são despesas da viagem.
    private static IQueryable<Movimentacao> Frete(KinoDb db, int viagemId) =>
        db.Movimentacoes.Where(m => m.ViagemId == viagemId && m.Tipo == Tipo.Entrada);

    // Motorista recebe somente dados operacionais (sem valor, cliente, telefone ou pagamento).
    private static object Shape(Viagem v, Movimentacao? pag, bool admin, long despesasCents = 0)
    {
        var o = new Dictionary<string, object?>
        {
            ["id"] = v.Id,
            ["veiculoId"] = v.VeiculoId,
            ["veiculo"] = v.Veiculo,
            ["placa"] = v.Placa,
            ["origem"] = new { cidade = v.OrigemCidade, uf = v.OrigemUf },
            ["destino"] = new { cidade = v.DestinoCidade, uf = v.DestinoUf },
            ["inicio"] = v.Inicio,
            ["previsaoChegada"] = v.PrevisaoChegada,
            ["status"] = v.Status.ToString(),
            ["local"] = v.Local,
            ["motoristaId"] = v.MotoristaId,
            ["kmInicial"] = v.KmInicial,
            ["kmFinal"] = v.KmFinal,
            ["kmRodados"] = v.KmInicial is not null && v.KmFinal is not null ? v.KmFinal - v.KmInicial : null,
            ["iniciadaEm"] = v.IniciadaEm,
            ["concluidaEm"] = v.ConcluidaEm,
            ["despesas"] = despesasCents / 100m,
        };
        if (admin)
        {
            o["cliente"] = v.Cliente;
            o["telefone"] = v.Telefone;
            o["valor"] = v.ValorCents is null ? null : v.ValorCents / 100m;
            o["pagamento"] = pag is null ? null : new
            {
                lancamentoId = pag.Id,
                status = pag.Status.ToString(),
                dataPagamento = pag.DataPagamento,
                temComprovante = pag.ComprovanteArquivo != null,
            };
        }
        return o;
    }

    private static async Task<object> ShapeFull(KinoDb db, Viagem v, bool admin)
    {
        var pag = admin ? await Frete(db, v.Id).FirstOrDefaultAsync() : null;
        var desp = await db.Movimentacoes.Where(m => m.ViagemId == v.Id && m.Tipo == Tipo.Saida)
            .SumAsync(m => (long?)m.ValorCents) ?? 0;
        return Shape(v, pag, admin, desp);
    }

    private static async Task<(Viagem? V, IResult? Erro)> Find(KinoDb db, int id, ClaimsPrincipal u)
    {
        var v = await db.Viagens.FindAsync(id);
        if (v is null) return (null, Rules.Err(404, "Viagem não encontrada."));
        if (!Rules.IsAdmin(u) && v.MotoristaId != Rules.UserId(u)) return (null, Rules.Err(403, "Viagem não atribuída a você."));
        return (v, null);
    }

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/trips").RequireAuthorization();

        g.MapGet("/", async (KinoDb db, ClaimsPrincipal u) =>
        {
            var admin = Rules.IsAdmin(u);
            var q = db.Viagens.AsQueryable();
            if (!admin) { var uid = Rules.UserId(u); q = q.Where(v => v.MotoristaId == uid); }
            var viagens = await q.OrderByDescending(v => v.Inicio).ThenByDescending(v => v.Id).ToListAsync();
            var ids = viagens.Select(v => v.Id).ToList();
            var movs = await db.Movimentacoes.Where(m => m.ViagemId != null && ids.Contains(m.ViagemId.Value)).ToListAsync();
            var fretes = movs.Where(m => m.Tipo == Tipo.Entrada).GroupBy(m => m.ViagemId!.Value).ToDictionary(x => x.Key, x => x.First());
            var desp = movs.Where(m => m.Tipo == Tipo.Saida).GroupBy(m => m.ViagemId!.Value).ToDictionary(x => x.Key, x => x.Sum(m => m.ValorCents));
            return Results.Ok(viagens.Select(v =>
                Shape(v, admin ? fretes.GetValueOrDefault(v.Id) : null, admin, desp.GetValueOrDefault(v.Id))));
        });

        g.MapGet("/{id:int}", async (int id, KinoDb db, ClaimsPrincipal u) =>
        {
            var (v, erro) = await Find(db, id, u);
            if (erro is not null) return erro;
            return Results.Ok(await ShapeFull(db, v!, Rules.IsAdmin(u)));
        });

        // Motorista (dono da viagem) e admin podem atualizar o andamento
        g.MapPatch("/{id:int}/status", async (int id, StatusReq r, KinoDb db, ClaimsPrincipal u) =>
        {
            var (v, erro) = await Find(db, id, u);
            if (erro is not null) return erro;
            if (r.Status is null) return Rules.Err(400, "Informe o status (Agendada, EmAndamento, Concluida ou Cancelada).");
            v!.Status = r.Status.Value;
            await db.SaveChangesAsync();
            return Results.Ok(await ShapeFull(db, v, Rules.IsAdmin(u)));
        });

        // ABRIR viagem: informa a quilometragem do hodômetro na saída.
        // Idempotente: repetir com o mesmo km (reenvio da fila offline) devolve 200 sem alterar nada.
        g.MapPost("/{id:int}/iniciar", async (int id, KmReq r, KinoDb db, ClaimsPrincipal u) =>
        {
            var (v, erro) = await Find(db, id, u);
            if (erro is not null) return erro;
            if (r.Km is null || r.Km < 0) return Campo("km", "Informe a quilometragem inicial (hodômetro).");
            if (v!.Status == StatusViagem.EmAndamento && v.KmInicial == r.Km) return Results.Ok(await ShapeFull(db, v, Rules.IsAdmin(u)));
            if (v.Status is StatusViagem.Concluida or StatusViagem.Cancelada)
                return Rules.Err(409, $"Viagem já está {v.Status}.");
            if (v.KmInicial is not null && v.Status == StatusViagem.EmAndamento)
                return Rules.Err(409, "Viagem já foi iniciada.");

            if (v.VeiculoId is not null)
            {
                var vei = await db.Veiculos.FindAsync(v.VeiculoId.Value);
                if (vei is not null && r.Km < vei.HodometroKm)
                    return Campo("km", $"Km inicial ({r.Km:N0}) menor que o hodômetro registrado do veículo ({vei.HodometroKm:N0}).");
            }
            v.KmInicial = r.Km;
            v.Status = StatusViagem.EmAndamento;
            v.IniciadaEm = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(await ShapeFull(db, v, Rules.IsAdmin(u)));
        });

        // FECHAR viagem: km final >= km inicial; atualiza o hodômetro do veículo. Também idempotente.
        g.MapPost("/{id:int}/encerrar", async (int id, KmReq r, KinoDb db, ClaimsPrincipal u) =>
        {
            var (v, erro) = await Find(db, id, u);
            if (erro is not null) return erro;
            if (r.Km is null || r.Km < 0) return Campo("km", "Informe a quilometragem final (hodômetro).");
            if (v!.Status == StatusViagem.Concluida && v.KmFinal == r.Km) return Results.Ok(await ShapeFull(db, v, Rules.IsAdmin(u)));
            if (v.Status != StatusViagem.EmAndamento || v.KmInicial is null)
                return Rules.Err(409, "Inicie a viagem (informando o km inicial) antes de encerrá-la.");
            if (r.Km < v.KmInicial) return Campo("km", $"Km final deve ser maior ou igual ao km inicial ({v.KmInicial:N0}).");
            if (r.Km - v.KmInicial > 10_000) return Campo("km", "Distância acima de 10.000 km em uma viagem. Confira o valor digitado.");

            v.KmFinal = r.Km;
            v.Status = StatusViagem.Concluida;
            v.ConcluidaEm = DateTime.UtcNow;
            if (v.VeiculoId is not null)
            {
                var vei = await db.Veiculos.FindAsync(v.VeiculoId.Value);
                if (vei is not null && r.Km > vei.HodometroKm) vei.HodometroKm = r.Km.Value;
            }
            await db.SaveChangesAsync();
            return Results.Ok(await ShapeFull(db, v, Rules.IsAdmin(u)));
        });

        // Opções para o formulário de despesa (motorista não acessa /categorias)
        g.MapGet("/opcoes-despesa", async (KinoDb db) => Results.Ok(new
        {
            categorias = await db.Categorias.Where(c => c.Ativo && c.Tipo == Tipo.Saida).OrderBy(c => c.Nome)
                .Select(c => new { c.Id, c.Nome }).ToListAsync(),
            formas = await db.FormasPagamento.Where(f => f.Ativo).OrderBy(f => f.Nome)
                .Select(f => new { f.Id, f.Nome }).ToListAsync(),
        }));

        // Despesa da viagem (combustível, pedágio...). Motorista dono ou admin.
        // clientRef (GUID do celular) torna o envio idempotente para a fila offline.
        g.MapPost("/{id:int}/despesas", async (int id, DespesaViagemReq r, KinoDb db, ClaimsPrincipal u) =>
        {
            var (v, erro) = await Find(db, id, u);
            if (erro is not null) return erro;

            var clientRef = r.ClientRef?.Trim();
            if (clientRef is { Length: > 0 })
            {
                var existente = await db.Movimentacoes.Include(m => m.Categoria).Include(m => m.FormaPagamento)
                    .FirstOrDefaultAsync(m => m.ClientRef == clientRef);
                if (existente is not null) return Results.Ok(Dto.Mov(existente));
            }

            var e = new Erros();
            var cents = Rules.Money(r.Valor, "valor", e);
            if (r.Data is null) e.Add("data", "Data da despesa é obrigatória.");
            else if (r.Data > Rules.Today().AddDays(1)) e.Add("data", "Data da despesa não pode ser futura.");
            await Rules.CheckRefs(db, r.CategoriaId, r.FormaPagamentoId, Tipo.Saida, e);
            if (e.Any) return e.Result();

            var cat = await db.Categorias.FindAsync(r.CategoriaId!.Value);
            var desc = Rules.Text(r.Descricao, "descricao", 200, e, required: false)
                       ?? $"{cat!.Nome} - {v!.OrigemCidade} → {v.DestinoCidade} ({v.Placa})";
            if (e.Any) return e.Result();

            var m = new Movimentacao
            {
                Tipo = Tipo.Saida, ValorCents = cents!.Value, Descricao = desc,
                CategoriaId = r.CategoriaId!.Value, FormaPagamentoId = r.FormaPagamentoId!.Value,
                DataVencimento = r.Data!.Value, Status = StatusMov.Pago, DataPagamento = r.Data,
                ViagemId = v!.Id, VeiculoId = v.VeiculoId, ClientRef = clientRef is { Length: > 0 } ? clientRef : null,
                CriadoPorId = Rules.UserId(u),
            };
            db.Movimentacoes.Add(m);
            await db.SaveChangesAsync();
            var saved = await db.Movimentacoes.Include(x => x.Categoria).Include(x => x.FormaPagamento).FirstAsync(x => x.Id == m.Id);
            return Results.Created($"/transactions/{m.Id}", Dto.Mov(saved));
        });

        g.MapGet("/{id:int}/despesas", async (int id, KinoDb db, ClaimsPrincipal u) =>
        {
            var (v, erro) = await Find(db, id, u);
            if (erro is not null) return erro;
            var list = await db.Movimentacoes.Include(m => m.Categoria).Include(m => m.FormaPagamento)
                .Where(m => m.ViagemId == id && m.Tipo == Tipo.Saida).OrderByDescending(m => m.DataVencimento).ToListAsync();
            return Results.Ok(list.Select(Dto.Mov));
        });

        // --- somente Admin daqui para baixo ---
        g.MapPost("/", async (ViagemReq r, KinoDb db, ClaimsPrincipal u) =>
        {
            var e = new Erros();
            Veiculo? vei = null;
            if (r.VeiculoId is not null)
            {
                vei = await db.Veiculos.FindAsync(r.VeiculoId.Value);
                if (vei is null || !vei.Ativo) e.Add("veiculoId", "Veículo inválido ou inativo.");
            }
            var veiculo = vei?.Tipo ?? Rules.Text(r.Veiculo, "veiculo", 40, e, required: false) ?? "Caminhão";
            var placa = vei?.Placa ?? r.Placa?.Trim().ToUpperInvariant();
            if (placa is null || !PlacaRe.IsMatch(placa)) e.Add("placa", "Placa inválida.");
            var oc = Rules.Text(r.OrigemCidade, "origemCidade", 80, e);
            var dc = Rules.Text(r.DestinoCidade, "destinoCidade", 80, e);
            var ouf = r.OrigemUf?.Trim().ToUpperInvariant();
            var duf = r.DestinoUf?.Trim().ToUpperInvariant();
            if (ouf is null || ouf.Length != 2) e.Add("origemUf", "UF deve ter 2 letras.");
            if (duf is null || duf.Length != 2) e.Add("destinoUf", "UF deve ter 2 letras.");
            if (r.Inicio is null) e.Add("inicio", "Data de início é obrigatória.");
            if (r.PrevisaoChegada is null) e.Add("previsaoChegada", "Previsão de chegada é obrigatória.");
            if (r.Inicio is not null && r.PrevisaoChegada is not null && r.PrevisaoChegada < r.Inicio)
                e.Add("previsaoChegada", "Previsão de chegada anterior ao início.");
            var cliente = Rules.Text(r.Cliente, "cliente", 80, e, required: false);
            var telefone = Rules.Text(r.Telefone, "telefone", 30, e, required: false);
            var local = Rules.Text(r.Local, "local", 160, e, required: false);
            long? valor = r.Valor is null ? null : Rules.Money(r.Valor, "valor", e);
            if (r.MotoristaId is not null &&
                !await db.Usuarios.AnyAsync(x => x.Id == r.MotoristaId && x.Perfil == Perfil.Motorista))
                e.Add("motoristaId", "motoristaId inválido.");
            if (e.Any) return e.Result();

            var v = new Viagem
            {
                VeiculoId = vei?.Id, Veiculo = veiculo, Placa = placa!, OrigemCidade = oc!, OrigemUf = ouf!,
                DestinoCidade = dc!, DestinoUf = duf!,
                Inicio = r.Inicio!.Value, PrevisaoChegada = r.PrevisaoChegada!.Value,
                Cliente = cliente, Telefone = telefone, Local = local, ValorCents = valor, MotoristaId = r.MotoristaId,
            };
            db.Viagens.Add(v);

            // Frete vira uma ENTRADA pendente no financeiro (entra na projeção de caixa).
            // Viagem + lançamento são salvos juntos, na mesma transação.
            Movimentacao? frete = null;
            if (valor is not null)
            {
                var catId = await db.Categorias.Where(c => c.Nome == "Frete").Select(c => (int?)c.Id).FirstOrDefaultAsync();
                var formaId = await db.FormasPagamento.Where(f => f.Nome == "PIX").Select(f => (int?)f.Id).FirstOrDefaultAsync();
                if (catId is null || formaId is null)
                    return Rules.Err(409, "Cadastre a categoria 'Frete' e a forma de pagamento 'PIX' antes de criar viagens com valor.");
                frete = new Movimentacao
                {
                    Tipo = Tipo.Entrada, ValorCents = valor.Value,
                    Descricao = $"Frete {oc} → {dc} ({placa})",
                    CategoriaId = catId.Value, FormaPagamentoId = formaId.Value,
                    DataVencimento = r.PrevisaoChegada!.Value, Status = StatusMov.Pendente,
                    Viagem = v, VeiculoId = vei?.Id, CriadoPorId = Rules.UserId(u),
                };
                db.Movimentacoes.Add(frete);
            }
            await db.SaveChangesAsync();
            return Results.Created($"/trips/{v.Id}", Shape(v, frete, true));
        }).RequireAuthorization("Admin");

        // Registrar recebimento do frete (gera data de pagamento no lançamento vinculado)
        g.MapPost("/{id:int}/pagamento", async (int id, PagarReq r, KinoDb db) =>
        {
            var v = await db.Viagens.FindAsync(id);
            if (v is null) return Rules.Err(404, "Viagem não encontrada.");
            var p = await Frete(db, id).FirstOrDefaultAsync();
            if (p is null) return Rules.Err(409, "Viagem sem valor/lançamento financeiro.");
            if (p.Status == StatusMov.Pago) return Rules.Err(409, "Pagamento já registrado.");
            if (r.DataPagamento is null) return Campo("dataPagamento", "Data do pagamento é obrigatória.");
            p.Status = StatusMov.Pago;
            p.DataPagamento = r.DataPagamento;
            if (r.FormaPagamentoId is not null && await db.FormasPagamento.AnyAsync(f => f.Id == r.FormaPagamentoId && f.Ativo))
                p.FormaPagamentoId = r.FormaPagamentoId.Value;
            await db.SaveChangesAsync();
            return Results.Ok(await ShapeFull(db, v, true));
        }).RequireAuthorization("Admin");

        g.MapDelete("/{id:int}", async (int id, KinoDb db) =>
        {
            var v = await db.Viagens.FindAsync(id);
            if (v is null) return Rules.Err(404, "Viagem não encontrada.");
            var movs = await db.Movimentacoes.Where(m => m.ViagemId == id).ToListAsync();
            if (movs.Any(m => m.Tipo == Tipo.Saida))
                return Rules.Err(409, "Viagem com despesas lançadas não pode ser excluída. Cancele-a.");
            if (movs.Any(m => m.Status == StatusMov.Pago))
                return Rules.Err(409, "Viagem com pagamento recebido não pode ser excluída.");
            db.Movimentacoes.RemoveRange(movs);
            db.Viagens.Remove(v);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization("Admin");
    }

    private static IResult Campo(string campo, string msg)
    {
        var e = new Erros();
        e.Add(campo, msg);
        return e.Result();
    }
}
