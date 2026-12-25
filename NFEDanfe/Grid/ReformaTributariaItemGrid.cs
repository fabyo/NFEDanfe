using PdfSharp.Drawing;
using PdfSharp.Pdf;
using NFEDanfe.Domain.Formatting;
using NFEDanfe.Domain.Models;
using NFEDanfe.Pagination;

namespace NFEDanfe.Grid;

/// <summary>Quadro "Dados dos Produtos/Serviços" da NT 2026.010, com bases, alíquotas e valores agrupados por tributo.</summary>
internal sealed class ReformaTributariaItemGrid
{
    internal const double HeaderHeight = 11.0;

    private const double LineH = 5.8;
    private const double PaddingX = 2.0;
    private const double PaddingY = 1.5;
    private const double MinimumFontSize = 3.5;

    // Proporções das colunas do modelo de referência da NT 2026.010.
    private static readonly (string Titulo, double Peso)[] Colunas =
    [
        ("DESCRIÇÃO DO PRODUTO / SERVIÇO", 24.0),
        ("CST / CFOP", 6.0),
        ("QTD / UN", 7.6),
        ("VLR UNIT", 8.2),
        ("VLR TOTAL", 8.2),
        ("BASES DE CÁLCULO", 13.0),
        ("ALÍQUOTAS", 14.6),
        ("VALOR DOS TRIBUTOS", 18.4)
    ];

    private readonly IReadOnlyList<ProdutoModel> _produtos;
    private readonly DanfeStyleCatalog _styles;
    private readonly double _width;
    private readonly double[] _larguras;
    private readonly XFont _font = new(DanfeFontResolver.FamilyName, 5.2);
    private readonly XFont _labelFont = new(DanfeFontResolver.FamilyName, 4.5);
    private readonly XFont _headerFont = new(DanfeFontResolver.FamilyName, 4.8, XFontStyleEx.Bold);
    private readonly XBrush _labelBrush = new XSolidBrush(XColor.FromArgb(70, 70, 70));

    private readonly record struct Rotulado(string Rotulo, string Valor);

    private sealed record Linha(
        List<string> Descricao,
        List<string> Complemento,
        List<Rotulado> Bases,
        List<Rotulado?[]> Aliquotas,
        List<Rotulado?[]> Valores)
    {
        internal double Altura => PaddingY * 2 + LineH * Math.Max(
            Descricao.Count + Complemento.Count,
            Math.Max(Bases.Count, Math.Max(Aliquotas.Count, Valores.Count)));
    }

    private readonly List<Linha> _linhas = [];

    internal ReformaTributariaItemGrid(IReadOnlyList<ProdutoModel> produtos, double width, DanfeStyleCatalog styles)
    {
        _produtos = produtos;
        _styles = styles;
        _width = width;
        double pesoTotal = Colunas.Sum(c => c.Peso);
        _larguras = [.. Colunas.Select(c => width * c.Peso / pesoTotal)];
    }

    /// <summary>Compõe as linhas e retorna a altura de cada item.</summary>
    internal IReadOnlyList<double> MeasureRows()
    {
        using var document = new PdfDocument();
        using XGraphics gfx = XGraphics.FromPdfPage(document.AddPage());
        _linhas.Clear();
        _linhas.AddRange(_produtos.Select(p => Compor(gfx, p)));
        return [.. _linhas.Select(l => l.Altura)];
    }

    internal void Draw(XGraphics gfx, DanfeItemPageSlice slice, double x, double y)
    {
        var solidPen = new XPen(XColors.Black, 0.4);
        var dashedPen = new XPen(XColors.Black, 0.4)
        {
            DashStyle = XDashStyle.Custom,
            DashPattern = [2.0, 2.0]
        };

        double colunaX = x;
        for (int c = 0; c < Colunas.Length; c++)
        {
            var rect = new XRect(colunaX, y, _larguras[c], HeaderHeight);
            gfx.DrawRectangle(solidPen, rect);
            DrawFitted(gfx, Colunas[c].Titulo, _headerFont, _styles.TextBrush, rect, XStringFormats.Center);
            colunaX += _larguras[c];
        }

        double topo = y + HeaderHeight;
        double fundo = topo + slice.AvailableHeight;
        double linhaY = topo;
        for (int i = slice.FirstItemIndex; i < slice.FirstItemIndex + slice.ItemCount; i++)
        {
            DrawItem(gfx, _produtos[i], _linhas[i], x, linhaY);
            linhaY += _linhas[i].Altura;
            if (linhaY < fundo)
            {
                gfx.DrawLine(dashedPen, x, linhaY, x + _width, linhaY);
            }
        }

        fundo = Math.Max(fundo, linhaY);
        gfx.DrawRectangle(solidPen, x, topo, _width, fundo - topo);
        colunaX = x;
        for (int c = 0; c < _larguras.Length - 1; c++)
        {
            colunaX += _larguras[c];
            gfx.DrawLine(solidPen, colunaX, topo, colunaX, fundo);
        }
    }

    private Linha Compor(XGraphics gfx, ProdutoModel p)
    {
        double larguraTexto = _larguras[0] - PaddingX * 2;
        List<string> descricao = Wrap(gfx, p.Descricao, _font, larguraTexto);

        var complemento = Wrap(gfx, p.InformacoesAdicionais, _labelFont, larguraTexto);
        var codigos = new List<string>();
        AddCodigo(codigos, "CÓD", p.Codigo);
        AddCodigo(codigos, "NCM", p.Ncm);
        AddCodigo(codigos, "cClassTrib", p.ClassificacaoTributaria);
        complemento.AddRange(Wrap(gfx, string.Join(" ", codigos), _labelFont, larguraTexto));

        TributoItemModel icms = p.IcmsMonofasico ?? new(p.BaseCalculoIcms, p.AliquotaIcms, p.ValorIcms);
        TributoItemModel ipi = p.IpiPorUnidade ?? new(p.BaseCalculoIpi, p.AliquotaIpi, p.ValorIpi);
        var zero = new TributoItemModel(0, 0, 0);
        TributoItemModel ibs = p.IbsMonofasico ?? p.IbsUf ?? zero;
        TributoItemModel municipio = p.IbsMunicipio ?? zero;
        TributoItemModel cbs = p.Cbs ?? zero;
        TributoItemModel seletivo = p.ImpostoSeletivo ?? zero;
        bool ibsUnico = p.IbsMonofasico != null;

        // O IBS e a CBS podem ter bases distintas na monofasia (ex.: IBS Ad Valorem e CBS Ad Rem).
        var bases = new List<Rotulado> { new("ICMS", Base(icms)) };
        if (Base(ibs) == Base(cbs))
        {
            bases.Add(new("IBS / CBS", Base(ibs)));
        }
        else
        {
            bases.Add(new("IBS", Base(ibs)));
            bases.Add(new("CBS", Base(cbs)));
        }

        bases.Add(new("IS", Base(seletivo)));
        if (p.ImpostoSeletivoEspecifico is { } especifico)
        {
            bases.Add(new("IS ESPEC.", Base(especifico)));
        }

        bases.Add(new("IPI", Base(ipi)));
        bases.AddRange(p.TributosComplementares.Where(t => t.Base.HasValue).Select(t => new Rotulado(t.Nome ?? "", Base(t))));

        string rotuloIbs = ibsUnico ? "IBS" : "IBS UF";
        var aliquotas = new List<Rotulado?[]>
        {
            new Rotulado?[] { new("ICMS", Aliquota(icms)), new("CBS", Aliquota(cbs)) },
            new Rotulado?[] { new(rotuloIbs, Aliquota(ibs)), new("IPI", Aliquota(ipi)) },
            new Rotulado?[] { ibsUnico ? null : new Rotulado("IBS MUN", Aliquota(municipio)), new("IS", Aliquota(seletivo)) }
        };
        if (p.ImpostoSeletivoEspecifico is { } aliquotaEspecifica)
        {
            aliquotas.Add([new Rotulado("IS ESPEC.", Aliquota(aliquotaEspecifica))]);
        }

        aliquotas.AddRange(p.TributosComplementares.Where(t => t.Aliquota.HasValue)
            .Select(t => new Rotulado?[] { new(t.Nome ?? "", Aliquota(t)) }));

        var valores = new List<Rotulado?[]>
        {
            new Rotulado?[] { new("ICMS", Valor(icms)), new("CBS", Valor(cbs)) },
            new Rotulado?[] { new(rotuloIbs, Valor(ibs)), new("IPI", Valor(ipi)) },
            new Rotulado?[] { ibsUnico ? null : new Rotulado("IBS MUN", Valor(municipio)), new("IS", Valor(seletivo)) }
        };
        valores.AddRange(p.TributosComplementares.Where(t => t.Valor.HasValue)
            .Select(t => new Rotulado?[] { new(t.Nome ?? "", Valor(t)) }));

        return new Linha(descricao, complemento, bases, aliquotas, valores);
    }

    private void DrawItem(XGraphics gfx, ProdutoModel p, Linha linha, double x, double y)
    {
        double textoY = y + PaddingY;
        foreach (string texto in linha.Descricao)
        {
            gfx.DrawString(texto, _font, _styles.TextBrush, Cell(0, textoY), XStringFormats.CenterLeft);
            textoY += LineH;
        }

        foreach (string texto in linha.Complemento)
        {
            gfx.DrawString(texto, _labelFont, _labelBrush, Cell(0, textoY), XStringFormats.CenterLeft);
            textoY += LineH;
        }

        double linha1 = y + PaddingY;
        double linha2 = linha1 + LineH;
        DrawRotulado(gfx, new("CST", p.CstCsosn), Cell(1, linha1));
        DrawRotulado(gfx, new("CFOP", p.Cfop), Cell(1, linha2));
        DrawFitted(gfx, Numero(p.Quantidade, 4), _font, _styles.TextBrush, Cell(2, linha1), XStringFormats.CenterRight);
        DrawFitted(gfx, p.Unidade, _font, _styles.TextBrush, Cell(2, linha2), XStringFormats.CenterRight);
        DrawFitted(gfx, Numero(p.ValorUnitario, 10), _font, _styles.TextBrush, Cell(3, linha1), XStringFormats.CenterRight);
        DrawFitted(gfx, DocumentFormatter.Money(p.ValorTotal), _font, _styles.TextBrush, Cell(4, linha1), XStringFormats.CenterRight);
        if (p.ValorDesconto > 0)
        {
            DrawRotulado(gfx, new("DESC", DocumentFormatter.Money(p.ValorDesconto)), Cell(4, linha2));
        }

        for (int i = 0; i < linha.Bases.Count; i++)
        {
            DrawRotulado(gfx, linha.Bases[i], Cell(5, linha1 + i * LineH));
        }

        DrawPares(gfx, linha.Aliquotas, 6);
        DrawPares(gfx, linha.Valores, 7);

        void DrawPares(XGraphics g, List<Rotulado?[]> pares, int coluna)
        {
            for (int i = 0; i < pares.Count; i++)
            {
                XRect rect = Cell(coluna, linha1 + i * LineH);
                const double espaco = 4.0;
                double largura = pares[i].Length == 1 ? rect.Width : (rect.Width - espaco) / 2;
                for (int j = 0; j < pares[i].Length; j++)
                {
                    if (pares[i][j] is { } par)
                    {
                        DrawRotulado(g, par, new XRect(rect.X + j * (largura + espaco), rect.Y, largura, rect.Height));
                    }
                }
            }
        }

        XRect Cell(int coluna, double cellY) =>
            new(x + _larguras.Take(coluna).Sum() + PaddingX, cellY, _larguras[coluna] - PaddingX * 2, LineH);
    }

    private void DrawRotulado(XGraphics gfx, Rotulado item, XRect rect)
    {
        gfx.DrawString(item.Rotulo, _labelFont, _labelBrush, rect, XStringFormats.CenterLeft);
        double rotuloW = gfx.MeasureString(item.Rotulo, _labelFont).Width + 1.5;
        DrawFitted(gfx, item.Valor, _font, _styles.TextBrush,
            new XRect(rect.X + rotuloW, rect.Y, Math.Max(1, rect.Width - rotuloW), rect.Height), XStringFormats.CenterRight);
    }

    private static void DrawFitted(XGraphics gfx, string texto, XFont font, XBrush brush, XRect rect, XStringFormat format)
    {
        double largura = gfx.MeasureString(texto, font).Width;
        if (largura > rect.Width)
        {
            double tamanho = Math.Max(MinimumFontSize, font.Size * rect.Width / largura);
            font = new XFont(DanfeFontResolver.FamilyName, tamanho, font.Style);
        }

        gfx.DrawString(texto, font, brush, rect, format);
    }

    private static string Base(TributoItemModel t) => t.AdRem
        ? ComUnidade(Numero(t.Base ?? 0, 4), " ", t.Unidade)
        : DocumentFormatter.Money(t.Base ?? 0);

    // Alíquota Ad Rem é valor por unidade de medida e não pode levar o símbolo de percentual (NT 2026.010, item 4.4).
    private static string Aliquota(TributoItemModel t) => t.AdRem
        ? ComUnidade(Numero(t.Aliquota ?? 0, 4), "/", t.Unidade)
        : Numero(t.Aliquota ?? 0, 4) + "%";

    private static string Valor(TributoItemModel t) => DocumentFormatter.Money(t.Valor ?? 0);

    private static string ComUnidade(string numero, string separador, string? unidade) =>
        string.IsNullOrWhiteSpace(unidade) ? numero : numero + separador + unidade;

    private static string Numero(decimal valor, int casasMaximas) =>
        valor.ToString("#,##0.00" + new string('#', casasMaximas - 2), DocumentFormatter.Brazil);

    private static void AddCodigo(List<string> codigos, string rotulo, string? valor)
    {
        if (!string.IsNullOrWhiteSpace(valor))
        {
            codigos.Add($"[{rotulo} {valor}]");
        }
    }

    private static List<string> Wrap(XGraphics gfx, string? texto, XFont font, double largura)
    {
        var linhas = new List<string>();
        foreach (string paragrafo in (texto ?? string.Empty).Split('\n'))
        {
            string atual = string.Empty;
            foreach (string palavra in paragrafo.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidata = atual.Length == 0 ? palavra : atual + " " + palavra;
                if (gfx.MeasureString(candidata, font).Width <= largura)
                {
                    atual = candidata;
                    continue;
                }

                if (atual.Length > 0)
                {
                    linhas.Add(atual);
                }

                atual = palavra;
                while (atual.Length > 1 && gfx.MeasureString(atual, font).Width > largura)
                {
                    int corte = atual.Length - 1;
                    while (corte > 1 && gfx.MeasureString(atual[..corte], font).Width > largura)
                    {
                        corte--;
                    }

                    linhas.Add(atual[..corte]);
                    atual = atual[corte..];
                }
            }

            if (atual.Length > 0)
            {
                linhas.Add(atual);
            }
        }

        return linhas;
    }
}
