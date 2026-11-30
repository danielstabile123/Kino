using Kino.app.Models;

namespace Kino.app.UI;

/// <summary>
/// Gráfico de barras agrupadas (receitas x despesas por mês) com linha de lucro,
/// desenhado com Microsoft.Maui.Graphics (sem bibliotecas externas).
/// Toque em um mês para ver os valores (interativo).
/// </summary>
public class GraficoMensal : IDrawable
{
    public List<MesResumo> Dados { get; set; } = new();
    public int? Selecionado { get; set; }

    private const float MargemEsq = 8, MargemDir = 8, Topo = 12, Base = 26;

    public int? IndiceEm(float x, float largura)
    {
        if (Dados.Count == 0) return null;
        var slot = (largura - MargemEsq - MargemDir) / Dados.Count;
        var i = (int)((x - MargemEsq) / slot);
        return i >= 0 && i < Dados.Count ? i : null;
    }

    public void Draw(ICanvas canvas, RectF r)
    {
        if (Dados.Count == 0) return;
        var max = (float)Dados.Max(d => Math.Max(d.Receitas, d.Despesas));
        var minLucro = (float)Math.Min(0, Dados.Min(d => d.Lucro));
        if (max <= 0) max = 1;
        var alturaUtil = r.Height - Topo - Base;
        var zeroY = Topo + alturaUtil * (max / (max - minLucro));
        float Y(float v) => zeroY - v / (max - minLucro) * alturaUtil;

        var slot = (r.Width - MargemEsq - MargemDir) / Dados.Count;
        var barra = Math.Min(18, slot * 0.3f);

        canvas.StrokeColor = Ui.Linha;
        canvas.StrokeSize = 1;
        canvas.DrawLine(MargemEsq, zeroY, r.Width - MargemDir, zeroY);

        var pontos = new List<PointF>();
        for (int i = 0; i < Dados.Count; i++)
        {
            var d = Dados[i];
            var cx = MargemEsq + slot * i + slot / 2;
            if (Selecionado == i)
            {
                canvas.FillColor = Ui.Primaria.WithAlpha(0.07f);
                canvas.FillRoundedRectangle(cx - slot / 2 + 2, Topo - 6, slot - 4, alturaUtil + 8, 6);
            }
            canvas.FillColor = Ui.Verde;
            var yr = Y((float)d.Receitas);
            canvas.FillRoundedRectangle(cx - barra - 1, yr, barra, zeroY - yr, 3);
            canvas.FillColor = Ui.Vermelho;
            var yd = Y((float)d.Despesas);
            canvas.FillRoundedRectangle(cx + 1, yd, barra, zeroY - yd, 3);
            pontos.Add(new PointF(cx, Y((float)d.Lucro)));

            canvas.FontColor = Selecionado == i ? Ui.Primaria : Ui.Cinza;
            canvas.FontSize = 11;
            canvas.DrawString(d.Rotulo, cx - slot / 2, r.Height - Base + 6, slot, 16, HorizontalAlignment.Center, VerticalAlignment.Top);
        }

        canvas.StrokeColor = Ui.Primaria;
        canvas.StrokeSize = 2.5f;
        for (int i = 1; i < pontos.Count; i++) canvas.DrawLine(pontos[i - 1], pontos[i]);
        canvas.FillColor = Ui.Primaria;
        foreach (var p in pontos) canvas.FillCircle(p, 3.5f);
    }
}

/// <summary>Monta o GraphicsView com legenda e detalhe do mês tocado.</summary>
public static class GraficoView
{
    public static View Mensal(List<MesResumo> dados)
    {
        var desenho = new GraficoMensal { Dados = dados, Selecionado = dados.Count - 1 };
        var gv = new GraphicsView { Drawable = desenho, HeightRequest = 190 };
        var detalhe = Ui.Discreto("", 12);

        void Atualizar()
        {
            if (desenho.Selecionado is int i && i < dados.Count)
            {
                var d = dados[i];
                detalhe.Text = $"{d.Rotulo}:  receitas {Ui.Moeda(d.Receitas)}  ·  despesas {Ui.Moeda(d.Despesas)}  ·  lucro {Ui.Moeda(d.Lucro)}";
            }
        }
        Atualizar();

        var toque = new TapGestureRecognizer();
        toque.Tapped += (_, e) =>
        {
            var p = e.GetPosition(gv);
            if (p is null) return;
            desenho.Selecionado = desenho.IndiceEm((float)p.Value.X, (float)gv.Width) ?? desenho.Selecionado;
            Atualizar();
            gv.Invalidate();
        };
        gv.GestureRecognizers.Add(toque);

        var legenda = new HorizontalStackLayout
        {
            Spacing = 14,
            Children = { Item(Ui.Verde, "Receitas"), Item(Ui.Vermelho, "Despesas"), Item(Ui.Primaria, "Lucro") },
        };
        return new VerticalStackLayout { Spacing = 6, Children = { gv, legenda, detalhe } };
    }

    public static View Item(Color cor, string texto) => new HorizontalStackLayout
    {
        Spacing = 5,
        Children =
        {
            new BoxView { Color = cor, WidthRequest = 10, HeightRequest = 10, CornerRadius = 5, VerticalOptions = LayoutOptions.Center },
            Ui.Discreto(texto, 12),
        },
    };
}
