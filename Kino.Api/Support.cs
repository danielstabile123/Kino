using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Kino.Api;

public record JwtSettings(SymmetricSecurityKey Key, TimeSpan Expires);
public record UploadSettings(string Dir, long MaxBytes);
public record Flags(bool AllowFailureSimulation);

/// <summary>Acumula erros de validação e devolve 400 { erro, detalhes:[{campo,mensagem}] }.</summary>
public class Erros
{
    private readonly List<object> _l = new();
    public bool Any => _l.Count > 0;
    public void Add(string campo, string mensagem) => _l.Add(new { campo, mensagem });
    public IResult Result() => Results.BadRequest(new { erro = "Dados inválidos.", detalhes = _l });
}

public static class Rules
{
    public static IResult Err(int status, string msg) => Results.Json(new { erro = msg }, statusCode: status);

    public static int UserId(ClaimsPrincipal u) => int.Parse(u.FindFirstValue("sub")!);
    public static bool IsAdmin(ClaimsPrincipal u) => u.IsInRole("Admin");
    public static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);
    public static string YM(DateOnly d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static T? ParseEnum<T>(string? s) where T : struct, Enum =>
        Enum.TryParse<T>(s, true, out var v) && Enum.IsDefined(v) ? (T?)v : null;

    public static DateOnly? ParseDate(string? s) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Valida valor em reais (> 0, até 2 casas) e devolve em centavos.</summary>
    public static long? Money(decimal? v, string campo, Erros e, bool allowZero = false)
    {
        if (v is null) { e.Add(campo, "Valor é obrigatório."); return null; }
        if (v < 0 || (!allowZero && v == 0))
        {
            e.Add(campo, allowZero ? "Valor não pode ser negativo." : "Valor deve ser maior que zero.");
            return null;
        }
        if (v > 1_000_000_000m) { e.Add(campo, "Valor acima do limite permitido."); return null; }
        if (decimal.Round(v.Value, 2) != v.Value) { e.Add(campo, "Use no máximo 2 casas decimais."); return null; }
        return (long)(v.Value * 100m);
    }

    public static string? Text(string? s, string campo, int max, Erros e, bool required = true)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s))
        {
            if (required) e.Add(campo, "Campo obrigatório.");
            return null;
        }
        if (s.Length > max) { e.Add(campo, $"Máximo de {max} caracteres."); return null; }
        return s;
    }

    public static void CheckStatus(StatusMov s, DateOnly? dataPagamento, Erros e)
    {
        if (s == StatusMov.Pago && dataPagamento is null)
            e.Add("dataPagamento", "Data do pagamento é obrigatória quando o status é Pago.");
        if (s == StatusMov.Pendente && dataPagamento is not null)
            e.Add("dataPagamento", "Lançamento pendente não pode ter data de pagamento.");
    }

    /// <summary>Categoria e forma de pagamento devem existir, estar ativas, e a categoria combinar com o tipo.</summary>
    public static async Task CheckRefs(KinoDb db, int? categoriaId, int? formaId, Tipo tipo, Erros e)
    {
        if (categoriaId is null) e.Add("categoriaId", "Selecione uma categoria.");
        else
        {
            var c = await db.Categorias.FindAsync(categoriaId.Value);
            if (c is null || !c.Ativo) e.Add("categoriaId", "Categoria inválida ou inativa.");
            else if (c.Tipo != tipo) e.Add("categoriaId", $"A categoria '{c.Nome}' é de {c.Tipo}, não de {tipo}.");
        }
        if (formaId is null) e.Add("formaPagamentoId", "Selecione uma forma de pagamento.");
        else
        {
            var f = await db.FormasPagamento.FindAsync(formaId.Value);
            if (f is null || !f.Ativo) e.Add("formaPagamentoId", "Forma de pagamento inválida ou inativa.");
        }
    }

    /// <summary>Identifica a imagem pelos primeiros bytes (não confia no Content-Type enviado pelo celular).</summary>
    public static (string Ext, string Mime)? DetectImage(byte[] h, int n)
    {
        if (n >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return (".jpg", "image/jpeg");
        if (n >= 8 && h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47) return (".png", "image/png");
        if (n >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F'
                    && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P') return (".webp", "image/webp");
        return null;
    }
}

public static class Dto
{
    public static object Mov(Movimentacao m) => new
    {
        m.Id,
        Tipo = m.Tipo.ToString(),
        Valor = m.ValorCents / 100m,
        m.Descricao,
        m.CategoriaId,
        Categoria = m.Categoria?.Nome,
        m.FormaPagamentoId,
        FormaPagamento = m.FormaPagamento?.Nome,
        m.DataVencimento,
        Status = m.Status.ToString(),
        m.DataPagamento,
        TemComprovante = m.ComprovanteArquivo != null,
        m.DividaId,
        m.ParcelaNumero,
        m.ViagemId,
        m.VeiculoId,
        m.CriadoEm,
    };

    public static object Divida(Divida d, object? parcelas = null, int? pagas = null, int? pendentes = null) => new
    {
        d.Id,
        d.Descricao,
        d.CategoriaId,
        d.FormaPagamentoId,
        ValorParcela = d.ValorParcelaCents / 100m,
        d.QtdParcelas,
        d.PrimeiroVencimento,
        ValorQuitacaoAntecipada = d.ValorQuitacaoCents / 100m,
        TotalParcelas = d.ValorParcelaCents * d.QtdParcelas / 100m,
        d.CriadoEm,
        ParcelasPagas = pagas,
        ParcelasPendentes = pendentes,
        Parcelas = parcelas,
    };
}
