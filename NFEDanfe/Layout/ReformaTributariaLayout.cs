using PdfSharp.Drawing;
using NFEDanfe.Barcode;
using NFEDanfe.Blocks;
using NFEDanfe.Builder;
using NFEDanfe.Domain.Formatting;
using NFEDanfe.Domain.Models;
using NFEDanfe.Grid;
using NFEDanfe.Options;
using NFEDanfe.Pagination;

namespace NFEDanfe.Layout;

/// <summary>Leiaute do DANFE da Reforma Tributária, conforme a NT 2026.010 v1.10.</summary>
internal sealed class ReformaTributariaLayout
{
    private const double CanhotoStripW = 74.0;
    private const double FooterBlockH = 82.0;
    private const double ItemsTitleH = 10.0;
    private const int DuplicatasPorLinha = 4;
    private const int MaximoLinhasDuplicatas = 5;

    private static readonly string? s_versaoBiblioteca =
        typeof(ReformaTributariaLayout).Assembly.GetName().Version?.ToString(3);

    private readonly DanfeEngine _engine;
    private readonly DanfeStyleCatalog _styles;
    private readonly DanfeModel _model;
    private readonly DanfeOptions _options;
    private readonly bool _landscape;

    private readonly double _x;
    private readonly double _width;
    private readonly double _titleH;
    private readonly double _fieldH;
    private readonly double _gap;
    private readonly XFont _labelFont;
    private readonly XFont _valueFont;
    private readonly XFont _titleFont;
    private readonly XBrush _titleBrush = new XSolidBrush(XColor.FromArgb(224, 224, 224));

    private readonly record struct Campo(
        string Label, string Valor, double Peso, XStringAlignment Alinhamento = XStringAlignment.Near);

    private sealed record Secao(string? Titulo, IReadOnlyList<Campo[]> Linhas);

    internal ReformaTributariaLayout(DanfeEngine engine, DanfeModel model, DanfeOptions options, bool landscape)
    {
        _engine = engine;
        _styles = engine.Styles;
        _options = options;
        _landscape = landscape;

        // NT 2026.010, item 4.11: quando informado, vNFTot é o valor total da nota exibido no DANFE.
        _model = model with { ValorTotal = ValorTotalDaNota(model) };

        _x = engine.MarginLeftPt;
        _width = engine.UsableWidth - (landscape ? CanhotoStripW : 0);
        _titleH = landscape ? 8.0 : 10.0;
        _fieldH = landscape ? 14.0 : 18.5;
        _gap = landscape ? 1.5 : 4.0;
        _labelFont = new XFont(DanfeFontResolver.FamilyName, landscape ? 4.2 : 5.0);
        _valueFont = new XFont(DanfeFontResolver.FamilyName, landscape ? 6.0 : 7.5);
        _titleFont = new XFont(DanfeFontResolver.FamilyName, 6.0, XFontStyleEx.Bold);
    }

    internal void Render()
    {
        IReadOnlyList<Secao> identificacao = [new Secao(null, LinhasIdentificacao())];
        IReadOnlyList<Secao> secoes = MontarSecoes();
        var canhoto = new CanhotoBlock(_model);

        double canhotoH = _landscape ? 0 : CanhotoBlock.PortraitHeight;
        double cabecalhoH = EmitentBlock.HeightFor(_landscape) + Altura(identificacao);
        double itensTopo = _gap + ItemsTitleH + ReformaTributariaItemGrid.HeaderHeight;
        double rodapeH = _gap + FooterBlockH;
        double disponivelContinuacao = _engine.UsableHeight - cabecalhoH - itensTopo - rodapeH;
        double disponivelPagina1 = disponivelContinuacao - canhotoH - Altura(secoes);

        var grid = new ReformaTributariaItemGrid(_model.Produtos ?? [], _width, _styles);
        DanfePagePlan plano = DanfePaginator.Calculate(
            grid.MeasureRows(), Math.Max(0, disponivelPagina1), disponivelContinuacao);

        for (int pagina = 0; pagina < plano.TotalPages; pagina++)
        {
            using XGraphics gfx = _engine.BeginPage();
            double y = _engine.MarginTopPt;

            if (_landscape)
            {
                canhoto.DrawLandscapeRight(gfx, _styles, _x + _width, y, _engine.UsableHeight);
            }
            else if (pagina == 0)
            {
                y += canhoto.Draw(gfx, _styles, _x, y, _width);
            }

            var emitente = new EmitentBlock(
                _model, _options.LogoPath, _options.LogoBytes, _options.UseDefaultLogo, pagina + 1, plano.TotalPages);
            y += emitente.Draw(gfx, _styles, _x, y, _width, _landscape);
            y = Desenhar(gfx, identificacao, y);

            if (pagina == 0)
            {
                y = Desenhar(gfx, secoes, y);
            }

            y += _gap;
            DesenharTitulo(gfx, "DADOS DOS PRODUTOS / SERVIÇOS", _x, y, _width, ItemsTitleH);
            grid.Draw(gfx, plano.Slices[pagina], _x, y + ItemsTitleH);

            DesenharRodape(gfx);
            DesenharMarcaDagua(gfx);
        }
    }

    private static decimal ValorTotalDaNota(DanfeModel model)
    {
        return model.Impostos?.ValorNotaComTributos is > 0 and decimal total
            ? total
            : model.Impostos?.ValorNota ?? model.ValorTotal;
    }

    private List<Campo[]> LinhasIdentificacao()
    {
        DadosDanfe dados = _model.DadosDanfe;
        string protocolo = string.IsNullOrEmpty(dados.ProtocoloAutorizacao)
            ? string.Empty
            : $"{dados.ProtocoloAutorizacao} - {dados.DataProtocolo:dd/MM/yyyy HH:mm:ss}";

        return
        [
            [
                new("NATUREZA DA OPERAÇÃO", dados.NaturezaOperacao, 7),
                new("PROTOCOLO DE AUTORIZAÇÃO DE USO", protocolo, 5)
            ],
            [
                new("INSCRIÇÃO ESTADUAL", _model.Emitente.InscricaoEstadual, 4),
                new("INSCRIÇÃO ESTADUAL DO SUBSTITUTO TRIBUTÁRIO", _model.Emitente.InscricaoEstadualSt ?? "", 4),
                new("CNPJ / CPF", DocumentFormatter.CnpjCpf(_model.Emitente.Cnpj), 4)
            ],
            [
                new("CÓDIGO DO REGIME TRIBUTÁRIO", DescreverCrt(_model.Emitente.CodigoRegimeTributario), 6),
                // Campo reservado: a NT proíbe imprimir conteúdo até a publicação da tag correspondente.
                new("TIPO DE REGIME DE APURAÇÃO DO IBS E DA CBS", "", 6)
            ]
        ];
    }

    private static string DescreverCrt(string? crt) => crt switch
    {
        "1" => "1 - SIMPLES NACIONAL",
        "2" => "2 - SIMPLES NACIONAL, EXCESSO DE SUBLIMITE",
        "3" => "3 - REGIME NORMAL",
        "4" => "4 - SIMPLES NACIONAL - MEI",
        _ => crt ?? string.Empty
    };

    private List<Secao> MontarSecoes()
    {
        var secoes = new List<Secao> { SecaoDestinatario() };

        if (_model.LocalRetirada is { } retirada)
        {
            secoes.Add(SecaoLocal("INFORMAÇÕES DO LOCAL DE RETIRADA", retirada));
        }

        if (_model.LocalEntrega is { } entrega)
        {
            secoes.Add(SecaoLocal("INFORMAÇÕES DO LOCAL DE ENTREGA", entrega));
        }

        if (SecaoFatura() is { } fatura)
        {
            secoes.Add(fatura);
        }

        secoes.Add(SecaoTotais());
        secoes.Add(SecaoIcmsIpi());
        secoes.Add(SecaoReforma());

        if (_model.Impostos?.Issqn is { } issqn)
        {
            secoes.Add(new Secao("CÁLCULO DO ISSQN",
            [
                [
                    new("INSCRIÇÃO MUNICIPAL", issqn.InscricaoMunicipal, 3),
                    Valor("VALOR TOTAL DOS SERVIÇOS", issqn.ValorServicos, 3),
                    Valor("BASE DE CÁLCULO DO ISSQN", issqn.BaseCalculo, 3),
                    Valor("VALOR DO ISSQN", issqn.ValorIssqn, 3)
                ]
            ]));
        }

        if (_model.Transportador is { } transportador)
        {
            secoes.Add(SecaoTransporte(transportador));
        }

        return secoes;
    }

    private Secao SecaoDestinatario()
    {
        Destinatario dest = _model.Destinatario;
        DadosDanfe dados = _model.DadosDanfe;
        return new Secao("DESTINATÁRIO / REMETENTE",
        [
            [
                new("NOME / RAZÃO SOCIAL", Maiusculas(dest.RazaoSocial), 7),
                new("CNPJ / CPF", DocumentFormatter.CnpjCpf(dest.Documento), 3),
                new("DATA DE EMISSÃO", $"{dados.DataEmissao:dd/MM/yyyy}", 2)
            ],
            [
                new("ENDEREÇO", Maiusculas(DocumentFormatter.Address(dest.Endereco)), 5.5),
                new("BAIRRO / DISTRITO", Maiusculas(dest.Endereco.Bairro), 3),
                new("CEP", DocumentFormatter.Cep(dest.Endereco.Cep), 1.5),
                new("DATA DE ENTRADA / SAÍDA", $"{dados.DataEntradaSaida:dd/MM/yyyy}", 2)
            ],
            [
                new("MUNICÍPIO", Maiusculas(dest.Endereco.Municipio), 4.5),
                new("FONE / FAX", DocumentFormatter.Phone(dest.Telefone), 2),
                new("UF", Maiusculas(dest.Endereco.Uf), 0.7),
                new("INSCRIÇÃO ESTADUAL", Maiusculas(dest.InscricaoEstadual), 2.8),
                new("HORA DE SAÍDA", $"{dados.DataEntradaSaida:HH:mm:ss}", 2)
            ]
        ]);
    }

    private Secao SecaoLocal(string titulo, LocalEntrega local)
    {
        Campo[] identificacao =
        [
            new("NOME / RAZÃO SOCIAL", Maiusculas(local.RazaoSocial), 7),
            new("CNPJ / CPF", DocumentFormatter.CnpjCpf(local.Documento), 2.5),
            new("INSCRIÇÃO ESTADUAL", Maiusculas(local.InscricaoEstadual), 2.5)
        ];
        string endereco = Maiusculas(DocumentFormatter.Address(local.Endereco));
        string bairro = Maiusculas(local.Endereco.Bairro);
        string municipio = Maiusculas(local.Endereco.Municipio);
        string uf = Maiusculas(local.Endereco.Uf);
        string cep = DocumentFormatter.Cep(local.Endereco.Cep);
        string telefone = DocumentFormatter.Phone(local.Telefone);

        // Em paisagem a largura comporta o endereço em uma linha, o que preserva espaço para os itens.
        return _landscape
            ? new Secao(titulo,
            [
                identificacao,
                [
                    new("ENDEREÇO", endereco, 4.6),
                    new("BAIRRO / DISTRITO", bairro, 2.3),
                    new("MUNICÍPIO", municipio, 2.2),
                    new("UF", uf, 0.5),
                    new("CEP", cep, 1),
                    new("FONE / FAX", telefone, 1.4)
                ]
            ])
            : new Secao(titulo,
            [
                identificacao,
                [
                    new("ENDEREÇO", endereco, 7),
                    new("BAIRRO / DISTRITO", bairro, 3.5),
                    new("CEP", cep, 1.5)
                ],
                [
                    new("MUNICÍPIO", municipio, 8.3),
                    new("UF", uf, 0.7),
                    new("FONE / FAX", telefone, 3)
                ]
            ]);
    }

    private Secao? SecaoFatura()
    {
        if (_model.Cobranca is not { } cobranca)
        {
            return null;
        }

        var parcelas = cobranca.Duplicatas
            .Select(d => (d.Numero, Vencimento: d.Vencimento == DateTime.MinValue ? "" : $"{d.Vencimento:dd/MM/yyyy}", Valor: DocumentFormatter.Money(d.Valor)))
            .ToList();

        if (parcelas.Count == 0 && (cobranca.ValorLiquido ?? cobranca.ValorOriginal) is { } valorFatura)
        {
            parcelas.Add((cobranca.NumeroFatura ?? "", "", DocumentFormatter.Money(valorFatura)));
        }

        if (parcelas.Count == 0)
        {
            return null;
        }

        const int capacidade = DuplicatasPorLinha * MaximoLinhasDuplicatas;
        if (parcelas.Count > capacidade)
        {
            // Nunca omite parcelas em silêncio: a última célula informa quantas ficaram de fora.
            int restantes = parcelas.Count - capacidade + 1;
            parcelas = [.. parcelas.Take(capacidade - 1), ($"+ {restantes}", "ver XML", "")];
        }

        var linhas = new List<Campo[]>();
        foreach (var grupo in parcelas.Chunk(DuplicatasPorLinha))
        {
            var campos = grupo.SelectMany(p => new Campo[]
            {
                new("FATURA/DUPLICATA", p.Numero, 1.4),
                new("VENCIMENTO", p.Vencimento, 1),
                new("VALOR", p.Valor, 1)
            }).ToList();

            int vazias = DuplicatasPorLinha - grupo.Length;
            if (vazias > 0)
            {
                campos.Add(new Campo("", "", vazias * 3.4));
            }

            linhas.Add([.. campos]);
        }

        return new Secao("FATURA / DUPLICATAS", linhas);
    }

    private Secao SecaoTotais()
    {
        ImpostosModel? imp = _model.Impostos;
        return new Secao("TOTAL DOS PRODUTOS E TOTAL DA NOTA",
        [
            [
                Valor("VALOR TOTAL DOS PRODUTOS", imp?.ValorProdutos, 1),
                Valor("VALOR DO FRETE", imp?.ValorFrete, 1),
                Valor("VALOR DO SEGURO", imp?.ValorSeguro, 1),
                Valor("DESCONTO", imp?.ValorDesconto, 1),
                Valor("OUTRAS DESPESAS", imp?.OutrasDespesas, 1)
            ],
            [Valor("VALOR TOTAL DA NOTA", _model.ValorTotal, 1)]
        ]);
    }

    private Secao SecaoIcmsIpi()
    {
        ImpostosModel? imp = _model.Impostos;
        var linhas = new List<Campo[]>
        {
            new[]
            {
                Valor("BASE DE CÁLCULO DO ICMS", imp?.BaseCalculoIcms, 1),
                Valor("VALOR DO ICMS", imp?.ValorIcms, 1),
                Valor("BASE DE CÁLCULO DO ICMS ST", imp?.BaseCalculoIcmsSt, 1),
                Valor("VALOR DO ICMS ST", imp?.ValorIcmsSt, 1),
                Valor("VALOR DO IPI", imp?.ValorIpi, 1)
            }
        };

        if (imp != null)
        {
            AdicionarSeAplicavel(linhas,
                ("VALOR DO FCP", imp.ValorFcp),
                ("VALOR DO FCP RETIDO POR ST", imp.ValorFcpSt),
                ("VALOR DO DIFAL NA UF DE DESTINO", imp.ValorIcmsUfDest),
                ("VALOR DO FCP NA UF DE DESTINO", imp.ValorFcpUfDest));
            AdicionarSeAplicavel(linhas,
                ("BC DO ICMS MONOFÁSICO", imp.BaseIcmsMonofasico),
                ("VALOR DO ICMS MONOFÁSICO", imp.ValorIcmsMonofasico),
                ("BC DO ICMS MONOFÁSICO POR RETENÇÃO", imp.BaseIcmsMonofasicoRetencao),
                ("VALOR DO ICMS MONOFÁSICO POR RETENÇÃO", imp.ValorIcmsMonofasicoRetencao));
        }

        return new Secao("TOTAL DO ICMS / IPI", linhas);
    }

    private Secao SecaoReforma()
    {
        TotaisReformaTributariaModel? totais = _model.Impostos?.ReformaTributaria;
        var linhas = new List<Campo[]>
        {
            new[]
            {
                Valor("VALOR DA CBS", totais?.ValorCbs, 1),
                Valor("VALOR DO IBS UF", totais?.ValorIbsUf, 1),
                Valor("VALOR DO IBS MUNICÍPIO", totais?.ValorIbsMunicipio, 1),
                Valor("VALOR DO IMPOSTO SELETIVO", totais?.ValorImpostoSeletivo, 1)
            }
        };

        if (totais != null)
        {
            AdicionarSeAplicavel(linhas,
                ("VALOR DO IBS MONOFÁSICO", totais.ValorIbsMonofasico),
                ("VALOR DA CBS MONOFÁSICA", totais.ValorCbsMonofasica),
                ("VALOR DO IBS MONOFÁSICO POR RETENÇÃO", totais.ValorIbsMonofasicoRetencao),
                ("VALOR DA CBS MONOFÁSICA POR RETENÇÃO", totais.ValorCbsMonofasicaRetencao));
        }

        return new Secao("TOTAL DO IBS / CBS / IS", linhas);
    }

    private static Secao SecaoTransporte(TransportadorModel transp) => new("TRANSPORTADOR / VOLUMES TRANSPORTADOS",
    [
        [
            new("RAZÃO SOCIAL", Maiusculas(transp.RazaoSocial), 3.8),
            new("FRETE POR CONTA", Maiusculas(transp.FretePorConta), 2.4),
            new("CÓDIGO ANTT", Maiusculas(transp.CodigoAntt), 1.3),
            new("PLACA DO VEÍCULO", Maiusculas(transp.PlacaVeiculo), 1.4),
            new("UF", Maiusculas(transp.UfPlaca), 0.7),
            new("CNPJ / CPF", DocumentFormatter.CnpjCpf(transp.Documento), 2.4)
        ],
        [
            new("ENDEREÇO", Maiusculas(transp.EnderecoCompleto), 5),
            new("MUNICÍPIO", Maiusculas(transp.Municipio), 3.9),
            new("UF", Maiusculas(transp.Uf), 0.7),
            new("INSCRIÇÃO ESTADUAL", Maiusculas(transp.InscricaoEstadual), 2.4)
        ],
        [
            new("QUANTIDADE", DocumentFormatter.Decimal(transp.QuantidadeVolumes), 1.5),
            new("ESPÉCIE", Maiusculas(transp.Especie), 2),
            new("MARCA", Maiusculas(transp.Marca), 2),
            new("NUMERAÇÃO", Maiusculas(transp.Numeracao), 1.5),
            new("PESO BRUTO", DocumentFormatter.Decimal(transp.PesoBruto), 2.5),
            new("PESO LÍQUIDO", DocumentFormatter.Decimal(transp.PesoLiquido), 2.5)
        ]
    ]);

    /// <summary>Inclui a linha facultativa somente quando algum de seus valores se aplica à operação.</summary>
    private static void AdicionarSeAplicavel(List<Campo[]> linhas, params (string Label, decimal? Valor)[] campos)
    {
        if (campos.Any(c => c.Valor is not (null or 0)))
        {
            linhas.Add([.. campos.Select(c => new Campo(
                c.Label, c.Valor is { } valor ? DocumentFormatter.Money(valor) : "", 1, XStringAlignment.Far))]);
        }
    }

    private static Campo Valor(string label, decimal? valor, double peso) =>
        new(label, DocumentFormatter.Money(valor ?? 0), peso, XStringAlignment.Far);

    private static string Maiusculas(string? texto) => (texto ?? string.Empty).ToUpper(DocumentFormatter.Brazil);

    private double Altura(IEnumerable<Secao> secoes) =>
        secoes.Sum(s => (s.Titulo == null ? 0 : _gap + _titleH) + s.Linhas.Count * _fieldH);

    private double Desenhar(XGraphics gfx, IEnumerable<Secao> secoes, double y)
    {
        foreach (Secao secao in secoes)
        {
            if (secao.Titulo != null)
            {
                y += _gap;
                DesenharTitulo(gfx, secao.Titulo, _x, y, _width, _titleH);
                y += _titleH;
            }

            foreach (Campo[] linha in secao.Linhas)
            {
                double pesoTotal = linha.Sum(c => c.Peso);
                double campoX = _x;
                foreach (Campo campo in linha)
                {
                    double largura = _width * campo.Peso / pesoTotal;
                    new DanfeField(campo.Label, campo.Valor, 0, campo.Alinhamento).Draw(
                        gfx, _styles, campoX, y, largura, _fieldH, _labelFont, _valueFont, minimumValueFontSize: 4.5);
                    campoX += largura;
                }

                y += _fieldH;
            }
        }

        return y;
    }

    private void DesenharTitulo(XGraphics gfx, string titulo, double x, double y, double largura, double altura, bool centralizado = false)
    {
        gfx.DrawRectangle(_styles.BorderPen, _titleBrush, x, y, largura, altura);
        gfx.DrawString(titulo, _titleFont, _styles.TextBrush, new XRect(x + 4, y, largura - 8, altura),
            centralizado ? XStringFormats.Center : XStringFormats.CenterLeft);
    }

    private void DesenharRodape(XGraphics gfx)
    {
        double limiteInferior = _engine.MarginTopPt + _engine.UsableHeight;
        double y = limiteInferior - FooterBlockH;
        double larguraDados = _width;

        if (!string.IsNullOrWhiteSpace(_model.DadosDanfe.UrlQrCode))
        {
            const double tituloH = 12.0;
            const double larguraQr = 78.0;
            const double margemQr = 4.0;
            double conteudoH = FooterBlockH - tituloH;
            double tamanhoQr = conteudoH - margemQr * 2;
            larguraDados -= larguraQr + 4;

            double qrX = _x + _width - larguraQr;
            DesenharTitulo(gfx, "QR CODE", qrX, y, larguraQr, tituloH, centralizado: true);
            gfx.DrawRectangle(_styles.BorderPen, qrX, y + tituloH, larguraQr, conteudoH);
            new QrCodeBlock(_model.DadosDanfe.UrlQrCode.Trim())
                .Draw(gfx, _styles, qrX + (larguraQr - tamanhoQr) / 2, y + tituloH + margemQr, tamanhoQr);
        }

        new AdditionalDataBlock(_model).Draw(gfx, _styles, _x, y, larguraDados);

        if (_options.EmitFooter)
        {
            string texto = $"NFEDanfe {s_versaoBiblioteca} - impresso em {DateTime.Now:dd/MM/yyyy HH:mm:ss}"
                + $" - NF-e {_model.DadosDanfe.VersaoLayout} - DANFE NT 2026.010";
            DanfeLayoutBuilder.DrawFooterText(gfx, _engine, _model, _x, _width, texto);
        }
    }

    private void DesenharMarcaDagua(XGraphics gfx) =>
        DanfeLayoutBuilder.DrawStatusWatermark(gfx, _engine, _model, _options);
}
