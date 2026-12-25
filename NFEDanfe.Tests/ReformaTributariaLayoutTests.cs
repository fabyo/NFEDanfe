using NFEDanfe.Domain.Models;
using NFEDanfe.Options;
using NFEDanfe.Pagination;
using UglyToad.PdfPig;
using Xunit;

namespace NFEDanfe.Tests;

public sealed class ReformaTributariaLayoutTests
{
    private static readonly string s_sample =
        Path.Combine(AppContext.BaseDirectory, "samples", "nota-reforma-tributaria.xml");

    [Fact]
    public void Parser_reads_reform_totals_and_emitter_regime()
    {
        DanfeModel model = DanfeGenerator.LoadFromXml(s_sample);

        Assert.Equal("3", model.Emitente.CodigoRegimeTributario);
        Assert.Equal(4464.50m, model.Impostos!.ValorNotaComTributos);
        Assert.Equal(
            new TotaisReformaTributariaModel(34.80m, 0.20m, 0.20m, 35.00m, 3.50m, 29.50m, 0.30m, 1.80m),
            model.Impostos.ReformaTributaria);
    }

    [Fact]
    public void Reduced_rate_uses_effective_rate_and_selective_tax_keeps_both_rates()
    {
        ProdutoModel item = DanfeGenerator.LoadFromXml(s_sample).Produtos![0];

        Assert.Equal("200038", item.ClassificacaoTributaria);
        Assert.Equal(new TributoItemModel(1000m, 0.02m, 0.20m), item.IbsUf);
        Assert.Equal(new TributoItemModel(1000m, 0.02m, 0.20m), item.IbsMunicipio);
        Assert.Equal(new TributoItemModel(1000m, 3.48m, 34.80m), item.Cbs);
        Assert.Equal(new TributoItemModel(1000m, 2m, 35m), item.ImpostoSeletivo);
        Assert.Equal(new TributoItemModel(100m, 0.15m, null, true, "UN"), item.ImpostoSeletivoEspecifico);
    }

    [Fact]
    public void Single_phase_taxes_support_current_and_previous_xml_structures()
    {
        IReadOnlyList<ProdutoModel> itens = DanfeGenerator.LoadFromXml(s_sample).Produtos!;

        Assert.Equal(new TributoItemModel(2500m, 0.05m, 1.25m), itens[1].IbsUf);
        Assert.Equal(new TributoItemModel(500m, 0.045m, 22.50m, true, "L"), itens[1].Cbs);
        Assert.Equal(new TributoItemModel(500m, 1.12m, 560m, true, "L"), itens[1].IcmsMonofasico);
        Assert.Equal(["ICMS RETEN.", "IBS RETEN.", "CBS RETEN."], itens[1].TributosComplementares.Select(t => t.Nome));
        Assert.Equal(new TributoItemModel(200m, 0.005m, 1m, true, "L"), itens[2].IbsMonofasico);
        Assert.Equal(new TributoItemModel(200m, 0.035m, 7m, true, "L"), itens[2].Cbs);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Pdf_contains_reform_blocks_in_both_orientations(int orientacao)
    {
        string texto = Gerar(DanfeGenerator.LoadFromXml(s_sample), new DanfeOptions { TipoImpressaoOverride = orientacao });

        Assert.Contains("TOTALDOIBS/CBS/IS", texto);
        Assert.Contains("TOTALDOICMS/IPI", texto);
        Assert.Contains("3-REGIMENORMAL", texto);
        Assert.Contains("[cClassTrib200038]", texto);
        Assert.Contains("LOTE2027-A", texto);
        Assert.Contains("QRCODE", texto);
        Assert.Contains("4.464,50", texto);
        Assert.DoesNotContain("4.359,20", texto);
        Assert.Contains("0,045/L", texto);
        Assert.DoesNotContain("0,045%", texto);
        Assert.Contains("3,48%", texto);
        string versao = typeof(DanfeGenerator).Assembly.GetName().Version!.ToString(3);
        Assert.Contains($"NFEDanfe{versao}-impressoem", texto);
        Assert.Contains("NF-e4.00-DANFENT2026.010", texto);
    }

    [Fact]
    public void Optional_rows_are_omitted_when_not_applicable()
    {
        string texto = Gerar(DanfeGenerator.LoadFromXml(IntegrationTestHelpers.FindSampleXml()), new DanfeOptions());

        Assert.Contains("TOTALDOIBS/CBS/IS", texto);
        Assert.DoesNotContain("MONOFÁSICO", texto);
        Assert.DoesNotContain("ISSQN", texto);
        Assert.DoesNotContain("QRCODE", texto);
    }

    [Fact]
    public void Issqn_block_is_printed_when_present()
    {
        DanfeModel model = DanfeGenerator.LoadFromXml(s_sample);
        model = model with { Impostos = model.Impostos! with { Issqn = new IssqnModel("998877", 321.09m, 321.09m, 16.05m) } };

        string texto = Gerar(model, new DanfeOptions());

        Assert.Contains("CÁLCULODOISSQN", texto);
        Assert.Contains("998877", texto);
        Assert.Contains("16,05", texto);
    }

    [Fact]
    public void Previous_layout_remains_available()
    {
        string texto = Gerar(DanfeGenerator.LoadFromXml(s_sample), new DanfeOptions { Layout = DanfeLayout.Anterior });

        Assert.Contains("CÁLCULODOIMPOSTO", texto);
        Assert.DoesNotContain("TOTALDOIBS", texto);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void All_items_are_printed_when_paginated(int orientacao)
    {
        DanfeModel model = DanfeGenerator.LoadFromXml(s_sample);
        model = model with
        {
            Produtos = [.. Enumerable.Range(1, 70).Select(i => model.Produtos![i % 3] with { Codigo = $"ITEM-{i:000}" })]
        };

        string texto = Gerar(model, new DanfeOptions { TipoImpressaoOverride = orientacao });

        Assert.All(Enumerable.Range(1, 70), i => Assert.Contains($"ITEM-{i:000}]", texto));
    }

    [Theory]
    [InlineData(1, DanfeLayout.ReformaTributaria, 7)]
    [InlineData(2, DanfeLayout.ReformaTributaria, 7)]
    [InlineData(1, DanfeLayout.Anterior, 7)]
    [InlineData(2, DanfeLayout.Anterior, 7)]
    [InlineData(1, DanfeLayout.ReformaTributaria, 120)]
    [InlineData(2, DanfeLayout.ReformaTributaria, 120)]
    [InlineData(1, DanfeLayout.Anterior, 120)]
    [InlineData(2, DanfeLayout.Anterior, 120)]
    public void All_installments_and_items_are_printed(int orientacao, DanfeLayout layout, int quantidade)
    {
        DanfeModel model = DanfeGenerator.LoadFromXml(s_sample);
        var duplicatas = Enumerable.Range(1, quantidade)
            .Select(i => new DuplicataModel($"D{i:000}", new DateTime(2027, 3, 1).AddDays(i), 1000m + i)).ToList();
        model = model with { Cobranca = new CobrancaModel(null, null, null, null, duplicatas) };

        string texto = Gerar(model, new DanfeOptions { TipoImpressaoOverride = orientacao, Layout = layout });

        Assert.All(duplicatas, d =>
        {
            Assert.Contains($"DUP:{d.Numero}VENC:{d.Vencimento:dd/MM/yyyy}VALOR:R$1.{d.Valor - 1000:000},00", texto);
        });
        Assert.All(model.Produtos!, p => Assert.Contains(p.Codigo, texto));
    }

    [Fact]
    public void Paginator_moves_items_to_next_page_when_none_fits_on_first()
    {
        DanfePagePlan plano = DanfePaginator.Calculate([30, 30], 10, 100);

        Assert.Equal([0, 2], plano.Slices.Select(s => s.ItemCount));
    }

    [Theory]
    [InlineData(1, DanfeLayout.ReformaTributaria)]
    [InlineData(2, DanfeLayout.ReformaTributaria)]
    [InlineData(1, DanfeLayout.Anterior)]
    [InlineData(2, DanfeLayout.Anterior)]
    public void Long_trade_name_is_complete_and_stays_inside_emitter_box(int orientacao, DanfeLayout layout)
    {
        // 60 caracteres, o limite de xFant no leiaute da NF-e.
        const string nome = "COMERCIALZZ DISTRIBUIDORAZZ MATERIAISZZ HIDRAULICOSZZ GWMZZX";
        Assert.Equal(60, nome.Length);
        DanfeModel model = DanfeGenerator.LoadFromXml(s_sample);
        model = model with { Emitente = model.Emitente with { NomeFantasia = nome } };
        var options = new DanfeOptions { TipoImpressaoOverride = orientacao, Layout = layout };

        using var output = new MemoryStream();
        DanfeGenerator.Generate(model, output, options);
        using PdfDocument pdf = PdfDocument.Open(output.ToArray());
        var pagina = pdf.GetPage(1);
        var palavras = pagina.GetWords().ToList();
        double inicioQuadroDanfe = palavras.First(p => p.Text == "Documento").BoundingBox.Left;

        Assert.All(nome.Split(' '), parte =>
        {
            var palavra = Assert.Single(palavras, p => p.Text == parte);
            Assert.True(palavra.BoundingBox.Right < inicioQuadroDanfe, $"{parte} invadiu o quadro DANFE");
        });
    }

    [Theory]
    [InlineData(1, DanfeLayout.ReformaTributaria)]
    [InlineData(2, DanfeLayout.ReformaTributaria)]
    [InlineData(1, DanfeLayout.Anterior)]
    [InlineData(2, DanfeLayout.Anterior)]
    public void Delivery_and_pickup_places_show_their_own_complete_data(int orientacao, DanfeLayout layout)
    {
        string xml = Path.Combine(Path.GetDirectoryName(IntegrationTestHelpers.FindSampleXml())!, "nota-entrega-retirada.xml");
        using var output = new MemoryStream();
        DanfeGenerator.Generate(
            DanfeGenerator.LoadFromXml(xml), output, new DanfeOptions { TipoImpressaoOverride = orientacao, Layout = layout });
        using PdfDocument pdf = PdfDocument.Open(output.ToArray());
        string texto = string.Join(' ', pdf.GetPage(1).GetWords().Select(p => p.Text)).ToUpperInvariant();

        Assert.All(
            new[]
            {
                "LOCAL DE RETIRADA", "DEPOSITO EXEMPLO ARMAZENS GERAIS LTDA", "11.222.333/0001-81", "111222333444",
                "RODOVIA EXEMPLO, KM 25 - GALPAO 3", "DISTRITO INDUSTRIAL", "07190-100", "GUARULHOS", "(11) 2345-6789",
                "LOCAL DE ENTREGA", "FILIAL EXEMPLO COMERCIO E DISTRIBUICAO LTDA", "12.345.678/0001-95", "99887766",
                "AVENIDA DAS FLORES EXEMPLO, 1230 - BLOCO B SALA 45", "JARDIM DAS INDUSTRIAS", "20040-002", "RIO DE JANEIRO", "(21) 98765-4321"
            },
            esperado => Assert.Contains(esperado, texto));
    }

    [Fact]
    public void Delivery_place_of_another_company_does_not_inherit_recipient_data()
    {
        DanfeModel model = DanfeGenerator.LoadFromXml(s_sample);

        Assert.NotEqual(model.Destinatario.Documento, model.LocalEntrega!.Documento);
        Assert.Null(model.LocalEntrega.RazaoSocial);
        Assert.Null(model.LocalEntrega.InscricaoEstadual);
        Assert.Null(model.LocalEntrega.Telefone);
        Assert.Null(model.LocalRetirada);
    }

    private static string Gerar(DanfeModel model, DanfeOptions options)
    {
        using var output = new MemoryStream();
        DanfeGenerator.Generate(model, output, options);
        using PdfDocument pdf = PdfDocument.Open(output.ToArray());
        return string.Concat(pdf.GetPages().SelectMany(p => p.Text).Where(c => !char.IsWhiteSpace(c)));
    }
}
