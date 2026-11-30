using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kino.Tests;

/// Sobe a API em memória com um banco SQLite temporário e os dados de demonstração.
public class KinoFactory : WebApplicationFactory<Program>
{
    public readonly string Dir = Path.Combine(Path.GetTempPath(), "kino-tests-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Jwt:Secret", "segredo-de-teste-com-mais-de-32-caracteres-123");
        builder.UseSetting("Db:File", Path.Combine(Dir, "kino.db"));
        builder.UseSetting("Uploads:Dir", Path.Combine(Dir, "uploads"));
        builder.UseSetting("Dev:AllowFailureSimulation", "true");
    }
}

public class ApiTests : IClassFixture<KinoFactory>
{
    private readonly KinoFactory _f;
    public ApiTests(KinoFactory f) => _f = f;

    private async Task<HttpClient> Login(string email, string senha)
    {
        var c = _f.CreateClient();
        var r = await c.PostAsJsonAsync("/auth/login", new { email, senha });
        r.EnsureSuccessStatusCode();
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", json.GetProperty("token").GetString());
        return c;
    }

    private Task<HttpClient> Admin() => Login("admin@kino.com", "admin123");
    private Task<HttpClient> Motorista() => Login("motorista@kino.com", "motorista123");

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Login_com_senha_errada_retorna_401()
    {
        var r = await _f.CreateClient().PostAsJsonAsync("/auth/login", new { email = "admin@kino.com", senha = "errada" });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Rota_protegida_sem_token_retorna_401()
    {
        var r = await _f.CreateClient().GetAsync("/trips");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Theory]
    [InlineData("/dashboard")]
    [InlineData("/balance")]
    [InlineData("/transactions")]
    [InlineData("/veiculos")]
    [InlineData("/debts")]
    public async Task Motorista_nao_acessa_financeiro_nem_frota(string rota)
    {
        var c = await Motorista();
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(rota)).StatusCode);
    }

    [Fact]
    public async Task Motorista_ve_somente_dados_operacionais_da_viagem()
    {
        var c = await Motorista();
        var viagens = await Json(await c.GetAsync("/trips"));
        Assert.True(viagens.GetArrayLength() > 0);
        foreach (var v in viagens.EnumerateArray())
        {
            Assert.False(v.TryGetProperty("valor", out _));
            Assert.False(v.TryGetProperty("cliente", out _));
        }
    }

    [Fact]
    public async Task Abrir_e_fechar_viagem_atualiza_hodometro()
    {
        var adm = await Admin();
        var vei = (await Json(await adm.GetAsync("/veiculos"))).EnumerateArray().First(v => v.GetProperty("placa").GetString() == "QWE4F56");
        var hod = vei.GetProperty("hodometroKm").GetInt32();
        var motoristaId = (await Json(await adm.GetAsync("/usuarios/motoristas")))[0].GetProperty("id").GetInt32();
        var hoje = DateTime.Today.ToString("yyyy-MM-dd");
        var nova = await adm.PostAsJsonAsync("/trips", new
        {
            veiculoId = vei.GetProperty("id").GetInt32(), origemCidade = "Sete Lagoas", origemUf = "MG",
            destinoCidade = "Brasília", destinoUf = "DF", inicio = hoje, previsaoChegada = hoje, valor = 2500, motoristaId,
        });
        Assert.Equal(HttpStatusCode.Created, nova.StatusCode);
        var id = (await Json(nova)).GetProperty("id").GetInt32();

        var mot = await Motorista();
        // km inicial menor que o hodômetro é recusado
        Assert.Equal(HttpStatusCode.BadRequest, (await mot.PostAsJsonAsync($"/trips/{id}/iniciar", new { km = hod - 10 })).StatusCode);
        // encerrar antes de iniciar é recusado
        Assert.Equal(HttpStatusCode.Conflict, (await mot.PostAsJsonAsync($"/trips/{id}/encerrar", new { km = hod + 700 })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await mot.PostAsJsonAsync($"/trips/{id}/iniciar", new { km = hod })).StatusCode);
        // reenvio (fila offline) é idempotente
        Assert.Equal(HttpStatusCode.OK, (await mot.PostAsJsonAsync($"/trips/{id}/iniciar", new { km = hod })).StatusCode);
        // km final menor que o inicial é recusado
        Assert.Equal(HttpStatusCode.BadRequest, (await mot.PostAsJsonAsync($"/trips/{id}/encerrar", new { km = hod - 1 })).StatusCode);

        var fim = await Json(await mot.PostAsJsonAsync($"/trips/{id}/encerrar", new { km = hod + 735 }));
        Assert.Equal("Concluida", fim.GetProperty("status").GetString());
        Assert.Equal(735, fim.GetProperty("kmRodados").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await mot.PostAsJsonAsync($"/trips/{id}/encerrar", new { km = hod + 735 })).StatusCode);

        var depois = await Json(await adm.GetAsync($"/veiculos/{vei.GetProperty("id").GetInt32()}"));
        Assert.Equal(hod + 735, depois.GetProperty("hodometroKm").GetInt32());
    }

    [Fact]
    public async Task Despesa_offline_com_mesmo_clientRef_nao_duplica()
    {
        var mot = await Motorista();
        var viagem = (await Json(await mot.GetAsync("/trips"))).EnumerateArray().First(v => v.GetProperty("status").GetString() == "EmAndamento");
        var id = viagem.GetProperty("id").GetInt32();
        var op = await Json(await mot.GetAsync("/trips/opcoes-despesa"));
        var cat = op.GetProperty("categorias").EnumerateArray().First(c => c.GetProperty("nome").GetString() == "Pedágio").GetProperty("id").GetInt32();
        var forma = op.GetProperty("formas")[0].GetProperty("id").GetInt32();
        var body = new { categoriaId = cat, formaPagamentoId = forma, valor = 37.4m, data = DateTime.Today.ToString("yyyy-MM-dd"), clientRef = Guid.NewGuid().ToString() };

        var r1 = await mot.PostAsJsonAsync($"/trips/{id}/despesas", body);
        var r2 = await mot.PostAsJsonAsync($"/trips/{id}/despesas", body);
        Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        Assert.Equal((await Json(r1)).GetProperty("id").GetInt32(), (await Json(r2)).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Despesa_com_valor_invalido_retorna_400()
    {
        var mot = await Motorista();
        var id = (await Json(await mot.GetAsync("/trips")))[0].GetProperty("id").GetInt32();
        var r = await mot.PostAsJsonAsync($"/trips/{id}/despesas", new { categoriaId = 3, formaPagamentoId = 1, valor = -5, data = "2026-01-01" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Dashboard_calcula_lucro_e_custo_por_km()
    {
        var adm = await Admin();
        var d = await Json(await adm.GetAsync("/dashboard"));
        var receitas = d.GetProperty("receitas").GetDecimal();
        var despesas = d.GetProperty("despesas").GetDecimal();
        Assert.Equal(receitas - despesas, d.GetProperty("lucro").GetDecimal());
        var km = d.GetProperty("kmRodados").GetInt32();
        Assert.True(km > 0);
        Assert.Equal(Math.Round(despesas / km, 2), d.GetProperty("custoPorKm").GetDecimal());
        Assert.Equal(6, d.GetProperty("serieMensal").GetArrayLength());
    }

    [Fact]
    public async Task Potes_nao_podem_somar_mais_de_100()
    {
        var adm = await Admin();
        var r = await adm.PutAsJsonAsync("/potes", new[] { new { nome = "A", percentual = 70 }, new { nome = "B", percentual = 40 } });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Manutencao_gera_saida_e_atualiza_hodometro()
    {
        var adm = await Admin();
        var vei = (await Json(await adm.GetAsync("/veiculos")))[0];
        var id = vei.GetProperty("id").GetInt32();
        var km = vei.GetProperty("hodometroKm").GetInt32() + 50;
        var r = await adm.PostAsJsonAsync($"/veiculos/{id}/manutencoes", new
        {
            data = DateTime.Today.ToString("yyyy-MM-dd"), tipo = "Preventiva", descricao = "Troca de óleo", km, valor = 900,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var movId = (await Json(r)).GetProperty("movimentacaoId").GetInt32();
        var mov = await Json(await adm.GetAsync($"/transactions/{movId}"));
        Assert.Equal("Saida", mov.GetProperty("tipo").GetString());
        Assert.Equal(km, (await Json(await adm.GetAsync($"/veiculos/{id}"))).GetProperty("hodometroKm").GetInt32());
    }

    [Fact]
    public async Task Financiamento_com_falha_faz_rollback()
    {
        var adm = await Admin();
        var antes = (await Json(await adm.GetAsync("/debts"))).GetArrayLength();
        var r = await adm.PostAsJsonAsync("/debts", new
        {
            descricao = "Teste rollback", valorParcela = 100, qtdParcelas = 5, primeiroVencimento = "2027-01-10",
            valorQuitacaoAntecipada = 400, simularFalhaNaParcela = 3,
        });
        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Equal(antes, (await Json(await adm.GetAsync("/debts"))).GetArrayLength());
    }

    [Fact]
    public async Task Lancamento_pago_sem_data_e_recusado()
    {
        var adm = await Admin();
        var r = await adm.PostAsJsonAsync("/transactions", new
        {
            tipo = "Saida", valor = 10, descricao = "x", categoriaId = 3, formaPagamentoId = 1, dataVencimento = "2026-11-01", status = "Pago",
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
