using Microsoft.EntityFrameworkCore;

namespace Kino.Api;

public record CategoriaReq(string? Nome, Tipo? Tipo, bool? Ativo);
public record FormaReq(string? Nome, bool? Ativo);

// Cadastros base exigidos no vídeo: Categorias e Formas de Pagamento (somente Admin)
public static class CadastrosEndpoints
{
    public static void Map(WebApplication app)
    {
        var c = app.MapGroup("/categorias").RequireAuthorization("Admin");

        c.MapGet("/", async (string? tipo, bool? ativas, KinoDb db) =>
        {
            var q = db.Categorias.AsQueryable();
            if (Rules.ParseEnum<Tipo>(tipo) is Tipo t) q = q.Where(x => x.Tipo == t);
            if (ativas == true) q = q.Where(x => x.Ativo);
            return Results.Ok(await q.OrderBy(x => x.Nome).ToListAsync());
        });

        c.MapPost("/", async (CategoriaReq r, KinoDb db) =>
        {
            var e = new Erros();
            var nome = Rules.Text(r.Nome, "nome", 60, e);
            if (r.Tipo is null) e.Add("tipo", "Tipo é obrigatório (Entrada ou Saida).");
            if (e.Any) return e.Result();
            if (await db.Categorias.AnyAsync(x => x.Nome == nome)) return Rules.Err(409, "Já existe uma categoria com esse nome.");
            var cat = new Categoria { Nome = nome!, Tipo = r.Tipo!.Value, Ativo = r.Ativo ?? true };
            db.Categorias.Add(cat);
            await db.SaveChangesAsync();
            return Results.Created($"/categorias/{cat.Id}", cat);
        });

        c.MapPut("/{id:int}", async (int id, CategoriaReq r, KinoDb db) =>
        {
            var cat = await db.Categorias.FindAsync(id);
            if (cat is null) return Rules.Err(404, "Categoria não encontrada.");
            var e = new Erros();
            var nome = Rules.Text(r.Nome, "nome", 60, e);
            if (r.Tipo is null) e.Add("tipo", "Tipo é obrigatório (Entrada ou Saida).");
            if (e.Any) return e.Result();
            if (await db.Categorias.AnyAsync(x => x.Nome == nome && x.Id != id)) return Rules.Err(409, "Já existe uma categoria com esse nome.");
            cat.Nome = nome!;
            cat.Tipo = r.Tipo!.Value;
            cat.Ativo = r.Ativo ?? cat.Ativo;
            await db.SaveChangesAsync();
            return Results.Ok(cat);
        });

        c.MapDelete("/{id:int}", async (int id, KinoDb db) =>
        {
            var cat = await db.Categorias.FindAsync(id);
            if (cat is null) return Rules.Err(404, "Categoria não encontrada.");
            if (await db.Movimentacoes.AnyAsync(m => m.CategoriaId == id) || await db.Dividas.AnyAsync(d => d.CategoriaId == id))
                return Rules.Err(409, "Categoria em uso. Desative-a em vez de excluir.");
            db.Categorias.Remove(cat);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        var f = app.MapGroup("/formas-pagamento").RequireAuthorization("Admin");

        f.MapGet("/", async (bool? ativas, KinoDb db) =>
        {
            var q = db.FormasPagamento.AsQueryable();
            if (ativas == true) q = q.Where(x => x.Ativo);
            return Results.Ok(await q.OrderBy(x => x.Nome).ToListAsync());
        });

        f.MapPost("/", async (FormaReq r, KinoDb db) =>
        {
            var e = new Erros();
            var nome = Rules.Text(r.Nome, "nome", 60, e);
            if (e.Any) return e.Result();
            if (await db.FormasPagamento.AnyAsync(x => x.Nome == nome)) return Rules.Err(409, "Já existe uma forma de pagamento com esse nome.");
            var forma = new FormaPagamento { Nome = nome!, Ativo = r.Ativo ?? true };
            db.FormasPagamento.Add(forma);
            await db.SaveChangesAsync();
            return Results.Created($"/formas-pagamento/{forma.Id}", forma);
        });

        f.MapPut("/{id:int}", async (int id, FormaReq r, KinoDb db) =>
        {
            var forma = await db.FormasPagamento.FindAsync(id);
            if (forma is null) return Rules.Err(404, "Forma de pagamento não encontrada.");
            var e = new Erros();
            var nome = Rules.Text(r.Nome, "nome", 60, e);
            if (e.Any) return e.Result();
            if (await db.FormasPagamento.AnyAsync(x => x.Nome == nome && x.Id != id)) return Rules.Err(409, "Já existe uma forma de pagamento com esse nome.");
            forma.Nome = nome!;
            forma.Ativo = r.Ativo ?? forma.Ativo;
            await db.SaveChangesAsync();
            return Results.Ok(forma);
        });

        f.MapDelete("/{id:int}", async (int id, KinoDb db) =>
        {
            var forma = await db.FormasPagamento.FindAsync(id);
            if (forma is null) return Rules.Err(404, "Forma de pagamento não encontrada.");
            if (await db.Movimentacoes.AnyAsync(m => m.FormaPagamentoId == id) || await db.Dividas.AnyAsync(d => d.FormaPagamentoId == id))
                return Rules.Err(409, "Forma de pagamento em uso. Desative-a em vez de excluir.");
            db.FormasPagamento.Remove(forma);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }
}
