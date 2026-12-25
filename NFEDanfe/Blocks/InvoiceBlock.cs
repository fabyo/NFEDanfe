using NFEDanfe.Domain.Formatting;
using NFEDanfe.Domain.Models;
using PdfSharp.Drawing;

namespace NFEDanfe.Blocks;

/// <summary>
/// Quadro de fatura/duplicatas: um bloco por parcela, em quantas linhas forem necessárias.
/// O que não couber na primeira página segue nas de continuação; nenhuma parcela é omitida.
/// </summary>
internal sealed class InvoiceBlock
{
    private const double LarguraMinima = 76.0;
    private const double EspacoHorizontal = 4.0;
    private const double FonteMinima = 3.5;

    private readonly record struct Parcela(string Rotulo, string Numero, string Vencimento, string Valor);

    private readonly List<Parcela> _parcelas = [];
    private readonly List<int> _linhasPorPagina = [];
    private readonly double _width;
    private readonly double _titleH;
    private readonly double _gap;
    private readonly double _cardH;
    private readonly double _espacoVertical;
    private readonly double _margem;
    private readonly int _colunas;

    /// <param name="model">Dados da nota.</param>
    /// <param name="width">Largura do quadro.</param>
    /// <param name="titleH">Altura da barra de título.</param>
    /// <param name="gap">Espaço acima do quadro.</param>
    /// <param name="compacto">Reduz a altura dos blocos (paisagem do leiaute da NT 2026.010).</param>
    internal InvoiceBlock(DanfeModel model, double width, double titleH, double gap, bool compacto = false)
    {
        _width = width;
        _titleH = titleH;
        _gap = gap;
        _cardH = compacto ? 20.0 : 22.0;
        _espacoVertical = compacto ? 2.0 : 4.0;
        _margem = compacto ? 1.5 : 3.0;
        _colunas = Math.Max(1, (int)((width - EspacoHorizontal) / (LarguraMinima + EspacoHorizontal)));

        if (model.Cobranca is not { } cobranca)
        {
            return;
        }

        _parcelas.AddRange(cobranca.Duplicatas.Select(d => new Parcela(
            "DUP:",
            d.Numero,
            d.Vencimento == DateTime.MinValue ? "" : d.Vencimento.ToString("dd/MM/yyyy", DocumentFormatter.Brazil),
            $"R$ {DocumentFormatter.Money(d.Valor)}")));

        if (_parcelas.Count == 0 && (cobranca.ValorLiquido ?? cobranca.ValorOriginal) is { } valor)
        {
            _parcelas.Add(new Parcela("FATURA:", cobranca.NumeroFatura ?? "", "", $"R$ {DocumentFormatter.Money(valor)}"));
        }
    }

    /// <summary>Quantidade de páginas que contêm parte do quadro, contada a partir da primeira.</summary>
    internal int Paginas => _linhasPorPagina.Count;

    /// <summary>Distribui as linhas de blocos conforme a altura livre em cada página.</summary>
    internal void Paginar(double disponivelPagina1, double disponivelContinuacao)
    {
        _linhasPorPagina.Clear();
        int restantes = (_parcelas.Count + _colunas - 1) / _colunas;
        while (restantes > 0)
        {
            bool primeira = _linhasPorPagina.Count == 0;
            int cabem = LinhasQueCabem(primeira ? disponivelPagina1 : disponivelContinuacao);
            int linhas = Math.Min(restantes, primeira ? cabem : Math.Max(1, cabem));
            _linhasPorPagina.Add(linhas);
            restantes -= linhas;
        }
    }

    /// <summary>Altura ocupada na página (índice a partir de 0), incluindo o espaço acima do quadro.</summary>
    internal double Altura(int pagina)
    {
        int linhas = pagina < _linhasPorPagina.Count ? _linhasPorPagina[pagina] : 0;
        return linhas == 0 ? 0 : AlturaFixa + linhas * (_cardH + _espacoVertical);
    }

    /// <summary>Desenha a parte do quadro que pertence à página e retorna a altura consumida.</summary>
    internal double Draw(XGraphics gfx, DanfeStyleCatalog styles, double x, double y, int pagina)
    {
        double altura = Altura(pagina);
        if (altura == 0)
        {
            return 0;
        }

        y += _gap;
        int inicio = _linhasPorPagina.Take(pagina).Sum() * _colunas;
        string titulo = inicio == 0 ? "FATURA / DUPLICATAS" : "FATURA / DUPLICATAS (CONTINUAÇÃO)";
        var titleFont = new XFont(DanfeFontResolver.FamilyName, 6.0, XFontStyleEx.Bold);
        gfx.DrawRectangle(styles.BorderPen, new XSolidBrush(XColor.FromArgb(224, 224, 224)), x, y, _width, _titleH);
        gfx.DrawString(titulo, titleFont, styles.TextBrush, new XRect(x + 4, y, _width - 8, _titleH), XStringFormats.CenterLeft);
        y += _titleH;
        gfx.DrawRectangle(styles.BorderPen, x, y, _width, altura - _gap - _titleH);

        double cardW = (_width - EspacoHorizontal * (_colunas + 1)) / _colunas;
        int quantidade = Math.Min(_parcelas.Count - inicio, _linhasPorPagina[pagina] * _colunas);
        for (int i = 0; i < quantidade; i++)
        {
            double cardX = x + EspacoHorizontal + i % _colunas * (cardW + EspacoHorizontal);
            double cardY = y + _margem + i / _colunas * (_cardH + _espacoVertical);
            DesenharBloco(gfx, styles, _parcelas[inicio + i], cardX, cardY, cardW);
        }

        return altura;
    }

    private double AlturaFixa => _gap + _titleH + _margem * 2 - _espacoVertical;

    private int LinhasQueCabem(double disponivel) =>
        Math.Max(0, (int)((disponivel - AlturaFixa) / (_cardH + _espacoVertical)));

    private void DesenharBloco(XGraphics gfx, DanfeStyleCatalog styles, Parcela parcela, double x, double y, double largura)
    {
        gfx.DrawRectangle(styles.BorderPen, x, y, largura, _cardH);
        double linhaH = _cardH / 3.0;
        DesenharLinha(gfx, styles, parcela.Rotulo, parcela.Numero, new XRect(x + 3, y, largura - 6, linhaH));
        DesenharLinha(gfx, styles, "VENC:", parcela.Vencimento, new XRect(x + 3, y + linhaH, largura - 6, linhaH));
        DesenharLinha(gfx, styles, "VALOR:", parcela.Valor, new XRect(x + 3, y + linhaH * 2, largura - 6, linhaH));
    }

    private static void DesenharLinha(XGraphics gfx, DanfeStyleCatalog styles, string rotulo, string valor, XRect area)
    {
        var labelFont = new XFont(DanfeFontResolver.FamilyName, 5.0);
        gfx.DrawString(rotulo, labelFont, styles.TextBrush, area, XStringFormats.CenterLeft);

        // nDup aceita até 60 caracteres: reduz a fonte para não invadir o rótulo.
        double disponivel = area.Width - gfx.MeasureString(rotulo, labelFont).Width - 3;
        double tamanho = 6.0;
        var valueFont = new XFont(DanfeFontResolver.FamilyName, tamanho, XFontStyleEx.Bold);
        while (tamanho > FonteMinima && gfx.MeasureString(valor, valueFont).Width > disponivel)
        {
            tamanho -= 0.25;
            valueFont = new XFont(DanfeFontResolver.FamilyName, tamanho, XFontStyleEx.Bold);
        }

        string texto = valor;
        while (texto.Length > 1 && gfx.MeasureString(texto, valueFont).Width > disponivel)
        {
            texto = string.Concat(texto.TrimEnd('…').AsSpan(0, texto.TrimEnd('…').Length - 1), "…");
        }

        gfx.DrawString(texto, valueFont, styles.TextBrush, area, XStringFormats.CenterRight);
    }
}
