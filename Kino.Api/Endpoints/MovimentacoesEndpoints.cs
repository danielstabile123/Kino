using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Kino.Api;

public record MovReq(Tipo? Tipo, decimal? Valor, string? Descricao, int? CategoriaId, int? FormaPagamentoId,
                     DateOnly? DataVencimento, StatusMov? Status, DateOnly? DataPagamento,
                     int? VeiculoId = null, string? ClientRef = null);
public record MovPatchReq(decimal? Valor, string? Descricao, int? CategoriaId, int? FormaPagamentoId, DateOnly? DataVencimento);
public record PagarReq(DateOnly? DataPagamento, int? FormaPagamentoId);

public static class MovimentacoesEndpoints
{
    private static IQueryable<Movimentacao> Base(KinoDb db) =>
        db.Movimentacoes.Include(m => m.Categoria).Include(m => m.FormaPagamento);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/transactions").RequireAuthorization("Admin");

        // Filtros: ?tipo=&status=&categoriaId=&de=&ate=&dividaId=
        g.MapGet("/", async (string? tipo, string? status, int? categoriaId, string? de, string? ate, int? dividaId, KinoDb db) =>
        {
            var q = Base(db);
            if (Rules.ParseEnum<Tipo>(tipo) is Tipo t) q = q.Where(m => m.Tipo == t);
            if (Rules.ParseEnum<StatusMov>(status) is StatusMov s) q = q.Where(m => m.Status == s);
            if (categoriaId is not null) q = q.Where(m => m.CategoriaId == categoriaId);
            if (Rules.ParseDate(de) is DateOnly d1) q = q.Where(m => m.DataVencimento >= d1);
            if (Rules.ParseDate(ate) is DateOnly d2) q = q.Where(m => m.DataVencimento <= d2);
            if (dividaId is not null) q = q.Where(m => m.DividaId == dividaId);
            var list = await q.OrderBy(m => m.DataVencimento).ThenBy(m => m.Id).ToListAsync();
            return Results.Ok(list.Select(Dto.Mov));
        });

        g.MapGet("/{id:int}", async (int id, KinoDb db) =>
        {
            var m = await Base(db).FirstOrDefaultAsync(x => x.Id == id);
            return m is null ? Rules.Err(404, "Lançamento não encontrado.") : Results.Ok(Dto.Mov(m));
        });

        g.MapPost("/", async (MovReq r, KinoDb db, ClaimsPrincipal user) =>
        {
            // Idempotência para a fila offline do app: mesmo clientRef = mesmo lançamento
            var clientRef = r.ClientRef?.Trim();
            if (clientRef is { Length: > 0 }
                && await Base(db).FirstOrDefaultAsync(x => x.ClientRef == clientRef) is { } ja)
                return Results.Ok(Dto.Mov(ja));

            var e = new Erros();
            if (r.Tipo is null) e.Add("tipo", "Tipo é obrigatório (Entrada ou Saida).");
            var cents = Rules.Money(r.Valor, "valor", e);
            var desc = Rules.Text(r.Descricao, "descricao", 200, e);
            if (r.DataVencimento is null) e.Add("dataVencimento", "Data de vencimento é obrigatória.");
            var status = r.Status ?? StatusMov.Pendente;
            Rules.CheckStatus(status, r.DataPagamento, e);
            if (r.Tipo is not null) await Rules.CheckRefs(db, r.CategoriaId, r.FormaPagamentoId, r.Tipo.Value, e);
            if (r.VeiculoId is not null && !await db.Veiculos.AnyAsync(v => v.Id == r.VeiculoId)) e.Add("veiculoId", "Veículo inválido.");
            if (e.Any) return e.Result();

            var m = new Movimentacao
            {
                Tipo = r.Tipo!.Value,
                ValorCents = cents!.Value,
                Descricao = desc!,
                CategoriaId = r.CategoriaId!.Value,
                FormaPagamentoId = r.FormaPagamentoId!.Value,
                DataVencimento = r.DataVencimento!.Value,
                Status = status,
                DataPagamento = r.DataPagamento,
                VeiculoId = r.VeiculoId,
                ClientRef = clientRef is { Length: > 0 } ? clientRef : null,
                CriadoPorId = Rules.UserId(user),
            };
            db.Movimentacoes.Add(m);
            await db.SaveChangesAsync();
            var saved = await Base(db).FirstAsync(x => x.Id == m.Id);
            return Results.Created($"/transactions/{m.Id}", Dto.Mov(saved));
        });

        g.MapPatch("/{id:int}", async (int id, MovPatchReq r, KinoDb db) =>
        {
            var m = await Base(db).FirstOrDefaultAsync(x => x.Id == id);
            if (m is null) return Rules.Err(404, "Lançamento não encontrado.");
            var e = new Erros();
            if (r.Valor is not null) { var c = Rules.Money(r.Valor, "valor", e); if (c is not null) m.ValorCents = c.Value; }
            if (r.Descricao is not null) { var d = Rules.Text(r.Descricao, "descricao", 200, e); if (d is not null) m.Descricao = d; }
            if (r.CategoriaId is not null || r.FormaPagamentoId is not null)
                await Rules.CheckRefs(db, r.CategoriaId ?? m.CategoriaId, r.FormaPagamentoId ?? m.FormaPagamentoId, m.Tipo, e);
            if (e.Any) return e.Result();
            if (r.CategoriaId is not null) m.CategoriaId = r.CategoriaId.Value;
            if (r.FormaPagamentoId is not null) m.FormaPagamentoId = r.FormaPagamentoId.Value;
            if (r.DataVencimento is not null) m.DataVencimento = r.DataVencimento.Value;
            await db.SaveChangesAsync();
            var saved = await Base(db).FirstAsync(x => x.Id == id);
            return Results.Ok(Dto.Mov(saved));
        });

        // Marcar como Pago/Recebido: exige a data do pagamento
        g.MapPost("/{id:int}/pagar", async (int id, PagarReq r, KinoDb db) =>
        {
            var m = await Base(db).FirstOrDefaultAsync(x => x.Id == id);
            if (m is null) return Rules.Err(404, "Lançamento não encontrado.");
            if (m.Status == StatusMov.Pago) return Rules.Err(409, "Lançamento já está pago.");
            var e = new Erros();
            if (r.DataPagamento is null) e.Add("dataPagamento", "Data do pagamento é obrigatória.");
            if (r.FormaPagamentoId is not null)
            {
                var f = await db.FormasPagamento.FindAsync(r.FormaPagamentoId.Value);
                if (f is null || !f.Ativo) e.Add("formaPagamentoId", "Forma de pagamento inválida ou inativa.");
            }
            if (e.Any) return e.Result();
            m.Status = StatusMov.Pago;
            m.DataPagamento = r.DataPagamento;
            if (r.FormaPagamentoId is not null) m.FormaPagamentoId = r.FormaPagamentoId.Value;
            await db.SaveChangesAsync();
            var saved = await Base(db).FirstAsync(x => x.Id == id);
            return Results.Ok(Dto.Mov(saved));
        });

        g.MapDelete("/{id:int}", async (int id, KinoDb db, UploadSettings up) =>
        {
            var m = await db.Movimentacoes.FindAsync(id);
            if (m is null) return Rules.Err(404, "Lançamento não encontrado.");
            if (m.DividaId is not null) return Rules.Err(409, "Parcelas de financiamento não podem ser excluídas individualmente.");
            if (m.ViagemId is not null && m.Tipo == Tipo.Entrada) return Rules.Err(409, "O frete de uma viagem não pode ser excluído por aqui.");
            if (await db.Manutencoes.AnyAsync(x => x.MovimentacaoId == id)) return Rules.Err(409, "Lançamento gerado por manutenção não pode ser excluído.");
            var arquivo = m.ComprovanteArquivo;
            db.Movimentacoes.Remove(m);
            await db.SaveChangesAsync();
            if (arquivo is not null) File.Delete(Path.Combine(up.Dir, arquivo));
            return Results.NoContent();
        });

        // Comprovante (câmera ou galeria): multipart/form-data, campo "comprovante"
        g.MapPost("/{id:int}/comprovante", async (int id, HttpRequest req, KinoDb db, UploadSettings up) =>
        {
            var m = await db.Movimentacoes.FindAsync(id);
            if (m is null) return Rules.Err(404, "Lançamento não encontrado.");
            if (!req.HasFormContentType) return Rules.Err(400, "Envie multipart/form-data com o campo 'comprovante'.");

            var form = await req.ReadFormAsync();
            var file = form.Files.GetFile("comprovante") ?? form.Files.FirstOrDefault();
            if (file is null) return Rules.Err(400, "Envie a imagem no campo 'comprovante'.");
            if (file.Length == 0 || file.Length > up.MaxBytes) return Rules.Err(400, "Imagem vazia ou maior que 5 MB.");

            var header = new byte[12];
            int read;
            await using (var probe = file.OpenReadStream()) read = await probe.ReadAsync(header.AsMemory(0, 12));
            var kind = Rules.DetectImage(header, read);
            if (kind is null) return Rules.Err(415, "Comprovante deve ser imagem JPEG, PNG ou WEBP.");

            // nome aleatório: nunca usa o nome enviado pelo cliente (evita path traversal)
            var nome = Guid.NewGuid().ToString("N") + kind.Value.Ext;
            await using (var fs = File.Create(Path.Combine(up.Dir, nome)))
            await using (var src = file.OpenReadStream())
                await src.CopyToAsync(fs);

            var antigo = m.ComprovanteArquivo;
            m.ComprovanteArquivo = nome;
            m.ComprovanteMime = kind.Value.Mime;
            await db.SaveChangesAsync();
            if (antigo is not null) File.Delete(Path.Combine(up.Dir, antigo));

            var saved = await Base(db).FirstAsync(x => x.Id == id);
            return Results.Created($"/transactions/{id}/comprovante", Dto.Mov(saved));
        });

        // Download exige token (rota protegida): o app deve enviar o header Authorization
        g.MapGet("/{id:int}/comprovante", async (int id, KinoDb db, UploadSettings up) =>
        {
            var m = await db.Movimentacoes.FindAsync(id);
            if (m is null) return Rules.Err(404, "Lançamento não encontrado.");
            if (m.ComprovanteArquivo is null) return Rules.Err(404, "Lançamento sem comprovante.");
            return Results.File(Path.Combine(up.Dir, m.ComprovanteArquivo), m.ComprovanteMime ?? "application/octet-stream");
        });
    }
}
