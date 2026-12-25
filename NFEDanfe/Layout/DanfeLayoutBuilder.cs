using System;
using System.IO;
using System.Linq;
using PdfSharp.Drawing;
using NFEDanfe.Blocks;
using NFEDanfe.Grid;
using NFEDanfe.Options;
using NFEDanfe.Pagination;
using NFEDanfe.Barcode;
using NFEDanfe.Domain.Models;
using NFEDanfe.Domain.Formatting;
using NFEDanfe.Builder;

namespace NFEDanfe.Layout;

/// <summary>Orquestrador do layout do DANFE compatível com NFEDanfe.</summary>
public sealed class DanfeLayoutBuilder
{
    private static double Mm(double mm) => mm * 2.834645;

    /// <summary>Gera o DANFE e retorna os bytes do PDF.</summary>
    public byte[] Build(DanfeModel model, DanfeOptions options)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(options);

        var mode = ResolvePageMode(model, options);
        using var engine = new DanfeEngine(options.FontConfig, options.Margins, mode);
        RenderAll(engine, model, options);
        return engine.Build();
    }

    /// <summary>Gera o DANFE e salva no stream.</summary>
    public void Build(DanfeModel model, DanfeOptions options, Stream outputStream)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(outputStream);

        var mode = ResolvePageMode(model, options);
        using var engine = new DanfeEngine(options.FontConfig, options.Margins, mode);
        RenderAll(engine, model, options);
        engine.Build(outputStream);
    }

    /// <summary>Compatibilidade com a classe DanfeData original.</summary>
    internal byte[] Build(DanfeData data, DanfeOptions options)
    {
        var model = ConvertToModel(data);
        return Build(model, ComLayoutAnterior(options));
    }

    /// <summary>Compatibilidade com a classe DanfeData original.</summary>
    internal void Build(DanfeData data, DanfeOptions options, Stream outputStream)
    {
        var model = ConvertToModel(data);
        Build(model, ComLayoutAnterior(options), outputStream);
    }

    // DanfeData não transporta IBS, CBS e IS; no leiaute novo esses campos sairiam zerados indevidamente.
    private static DanfeOptions ComLayoutAnterior(DanfeOptions options) => options with { Layout = DanfeLayout.Anterior };

    private static void RenderAll(DanfeEngine engine, DanfeModel model, DanfeOptions options)
    {
        if (options.Layout == DanfeLayout.ReformaTributaria)
        {
            bool landscape = ResolvePageMode(model, options) == DanfePageMode.Landscape;
            new ReformaTributariaLayout(engine, model, options, landscape).Render();
            return;
        }

        RenderLayoutAnterior(engine, model, options);
    }

    private static void RenderLayoutAnterior(DanfeEngine engine, DanfeModel model, DanfeOptions options)
    {
        var canhoto = new CanhotoBlock(model);
        var emitente = new EmitentBlock(model, options.LogoPath, options.LogoBytes, options.UseDefaultLogo, 1, 1);
        var recipientBlock = new RecipientBlock(model);
        var transportBlock = new TransportBlock(model);
        var taxBlock = new TaxBlock(model);
        var additionalBlock = new AdditionalDataBlock(model);

        var isLandscape = ResolvePageMode(model, options) == DanfePageMode.Landscape;

        // Medidas e dimensões
        double titleBarH = 10.0; // "DADOS DO PRODUTO / SERVIÇOS"
        double fieldH = DanfeField.DefaultHeight(engine.Styles);

        double canhotoH = isLandscape ? 0 : 74.0;
        double emitenteH = isLandscape ? 50.0 : 90.0;
        double row3H = isLandscape ? 18.0 : fieldH;
        double row4H = isLandscape ? 18.0 : fieldH;
        var valueFontOverride = isLandscape ? new XFont(DanfeFontResolver.FamilyName, 7.0, XFontStyleEx.Regular) : null;
        double destinatarioH = 12.0 + (isLandscape ? 18.0 : fieldH) * 3.0;
        double localFieldH = isLandscape ? 18.0 : fieldH;
        (string Titulo, LocalEntrega Local)[] locais =
        [
            .. model.LocalRetirada is { } retirada ? [("INFORMAÇÕES DO LOCAL DE RETIRADA", retirada)] : Array.Empty<(string, LocalEntrega)>(),
            .. model.LocalEntrega is { } entrega ? [("INFORMAÇÕES DO LOCAL DE ENTREGA", entrega)] : Array.Empty<(string, LocalEntrega)>()
        ];
        double locaisH = locais.Length * (6.0 + 12.0 + localFieldH * 3.0);
        double impostosH = 12.0 + (isLandscape ? 18.0 : fieldH) * 2.0;
        double transporteH = 12.0 + (isLandscape ? 18.0 : fieldH) * 3.0;

        // Rodapé de todas as páginas (Dados Adicionais + Linha de Rodapé)
        // O bloco de Dados Adicionais (82 pt) fica no limite inferior da página (0 pt gap inferior).
        // Deixamos um gap de 6.0 pt entre a grade de produtos e o rodapé.
        double footerH = 6.0 + 82.0 + 0.0; // 88.0 pt

        var columns = DanfeItemColumn.GetDefaultColumns(isLandscape);
        double totalConstantWidth = columns.Where(c => c.WidthPt > 0).Sum(c => c.WidthPt);
        double outerContentW = engine.UsableWidth;
        if (isLandscape) outerContentW -= Mm(28) + 6;
        double descColumnWidth = outerContentW - totalConstantWidth;

        // Cálculo das Zonas Fixas (Page 1 vs Continuação) - usando espaçamento padrão de 6.0 pt acima dos itens
        double fixedUpperPage1 = canhotoH + emitenteH + row3H + row4H + 6.0 + destinatarioH + locaisH + 6.0 + impostosH + 6.0 + transporteH + 6.0 + titleBarH;
        double fixedUpperContinuation = emitenteH + row3H + row4H + 6.0 + titleBarH;

        double availableHeightPage1 = engine.UsableHeight - fixedUpperPage1 - footerH - 11.0;
        double availableHeightContinuation = engine.UsableHeight - fixedUpperContinuation - footerH - 11.0;

        var invoiceBlock = new InvoiceBlock(model, outerContentW, titleH: 12.0, gap: 6.0);
        invoiceBlock.Paginar(availableHeightPage1, availableHeightContinuation);

        // Mapeamento dos produtos para a grade (15 colunas)
        var items = (model.Produtos ?? Array.Empty<ProdutoModel>()).Select(p => new DanfeItemRow(
            CodigoProduto: p.Codigo,
            Descricao: p.Descricao,
            Ncm: p.Ncm,
            Cst: p.CstCsosn,
            Cfop: p.Cfop,
            Unidade: p.Unidade,
            Quantidade: p.Quantidade.ToString("N4", DocumentFormatter.Brazil),
            ValorUnitario: p.ValorUnitario % 0.01m != 0
                ? p.ValorUnitario.ToString("N4", DocumentFormatter.Brazil)
                : p.ValorUnitario.ToString("N2", DocumentFormatter.Brazil),
            ValorTotal: DocumentFormatter.Money(p.ValorTotal),
            ValorDesconto: DocumentFormatter.Money(p.ValorDesconto),
            BaseIcms: DocumentFormatter.Money(p.BaseCalculoIcms),
            ValorIcms: DocumentFormatter.Money(p.ValorIcms),
            ValorIpi: DocumentFormatter.Money(p.ValorIpi),
            AliquotaIcms: p.AliquotaIcms.ToString("N2", DocumentFormatter.Brazil),
            AliquotaIpi: p.AliquotaIpi.ToString("N2", DocumentFormatter.Brazil)
        )).ToList();

        // Paginação com alturas dinâmicas baseado nas descrições de produtos
        var valueFont = new XFont(DanfeFontResolver.FamilyName, 5.0, XFontStyleEx.Regular);

        // Criar um documento e XGraphics temporário para medições precisas de fontes
        var tempDoc = new PdfSharp.Pdf.PdfDocument();
        var tempPage = tempDoc.AddPage();
        var rowHeights = new List<double>();
        using (var measureGfx = XGraphics.FromPdfPage(tempPage))
        {
            foreach (var item in items)
            {
                // Subtrai os 2.0 pt de padding da coluna de descrição para medição 100% fiel
                int lines = GetLinesCount(measureGfx, item.Descricao, valueFont, descColumnWidth - 2.0);
                double h = Math.Max(11.0, lines * 6.5 + 4.5);
                if (!string.IsNullOrEmpty(item.CodigoProduto) && item.CodigoProduto.Length > 20)
                {
                    h = Math.Max(h, 14.0);
                }
                rowHeights.Add(h);
            }
        }

        var plan = DanfePaginator.Calculate(
            rowHeights,
            page => (page == 0 ? availableHeightPage1 : availableHeightContinuation) - invoiceBlock.Altura(page),
            availableHeightContinuation,
            invoiceBlock.Paginas);

        var itemGrid = new DanfeItemGrid();

        // Renderizar todas as páginas planejadas
        for (int p = 0; p < plan.TotalPages; p++)
        {
            using var gfx = engine.BeginPage();
            double currentY = engine.MarginTopPt;

            double contentX = engine.MarginLeftPt;
            double contentW = engine.UsableWidth;

            // No modo Paisagem, o canhoto é desenhado verticalmente no canto esquerdo da página
            if (isLandscape)
            {
                canhoto.DrawLandscape(gfx, engine.Styles, engine.MarginLeftPt, engine.MarginTopPt, engine.UsableHeight);
                contentX += Mm(28) + 6;
                contentW -= Mm(28) + 6;
            }

            if (p == 0)
            {
                // PAGE 1
                // 1. Canhoto (Portrait apenas)
                if (!isLandscape)
                {
                    currentY += canhoto.Draw(gfx, engine.Styles, contentX, currentY, contentW);
                }

                // 2. EmitenteBox / DanfeBox / ChaveAcessoBox
                var pEmitente = new EmitentBlock(model, options.LogoPath, options.LogoBytes, options.UseDefaultLogo, 1, plan.TotalPages);
                currentY += pEmitente.Draw(gfx, engine.Styles, contentX, currentY, contentW, isLandscape);

                // 3. Natureza da Operação / Protocolo
                new DanfeField("NATUREZA DA OPERAÇÃO", model.DadosDanfe.NaturezaOperacao, 66.67)
                    .Draw(gfx, engine.Styles, contentX, currentY, contentW * 0.6667, row3H, valueFontOverride: valueFontOverride);

                string protStr = string.IsNullOrEmpty(model.DadosDanfe.ProtocoloAutorizacao)
                    ? ""
                    : $"{model.DadosDanfe.ProtocoloAutorizacao} - {model.DadosDanfe.DataProtocolo:dd/MM/yyyy HH:mm:ss}";
                new DanfeField("PROTOCOLO DE AUTORIZAÇÃO DE USO", protStr, 33.33)
                    .Draw(gfx, engine.Styles, contentX + contentW * 0.6667, currentY, contentW * 0.3333, row3H, valueFontOverride: valueFontOverride);
                currentY += row3H;

                // 4. IE / IE ST / CNPJ
                new DanfeField("INSCRIÇÃO ESTADUAL", model.Emitente.InscricaoEstadual, 33.33)
                    .Draw(gfx, engine.Styles, contentX, currentY, contentW * 0.3333, row4H, valueFontOverride: valueFontOverride);
                new DanfeField("INSCRIÇÃO ESTADUAL DO SUBST. TRIBUT.", model.Emitente.InscricaoEstadualSt ?? "", 33.33)
                    .Draw(gfx, engine.Styles, contentX + contentW * 0.3333, currentY, contentW * 0.3333, row4H, valueFontOverride: valueFontOverride);
                new DanfeField("CNPJ", DocumentFormatter.CnpjCpf(model.Emitente.Cnpj), 33.34)
                    .Draw(gfx, engine.Styles, contentX + contentW * 0.6667, currentY, contentW * 0.3334, row4H, valueFontOverride: valueFontOverride);
                currentY += row4H;

                // 5. Destinatário Box
                currentY += 6.0;
                currentY += recipientBlock.Draw(gfx, engine.Styles, contentX, currentY, contentW, isLandscape);

                // 6. Locais de retirada e de entrega (se informados)
                foreach ((string titulo, LocalEntrega local) in locais)
                {
                    currentY += 6.0;
                    currentY += DrawLocal(gfx, engine.Styles, contentX, currentY, contentW, localFieldH, valueFontOverride, titulo, local);
                }

                // 7. Cobrança / Fatura
                currentY += invoiceBlock.Draw(gfx, engine.Styles, contentX, currentY, p);

                // 8. Cálculo de Impostos
                currentY += 6.0;
                currentY += taxBlock.Draw(gfx, engine.Styles, contentX, currentY, contentW, isLandscape);

                // 9. Transportador / Volumes
                currentY += 6.0;
                currentY += transportBlock.Draw(gfx, engine.Styles, contentX, currentY, contentW, isLandscape);
            }
            else
            {
                // PAGES 2+
                // 1. Emitente / Danfe / Chave reduzidos
                var pEmitente = new EmitentBlock(model, options.LogoPath, options.LogoBytes, options.UseDefaultLogo, p + 1, plan.TotalPages);
                currentY += pEmitente.Draw(gfx, engine.Styles, contentX, currentY, contentW, isLandscape);

                // 2. Natureza da Operação / Protocolo
                new DanfeField("NATUREZA DA OPERAÇÃO", model.DadosDanfe.NaturezaOperacao, 66.67)
                    .Draw(gfx, engine.Styles, contentX, currentY, contentW * 0.6667, row3H, valueFontOverride: valueFontOverride);

                string protStr = string.IsNullOrEmpty(model.DadosDanfe.ProtocoloAutorizacao)
                    ? ""
                    : $"{model.DadosDanfe.ProtocoloAutorizacao} - {model.DadosDanfe.DataProtocolo:dd/MM/yyyy HH:mm:ss}";
                new DanfeField("PROTOCOLO DE AUTORIZAÇÃO DE USO", protStr, 33.33)
                    .Draw(gfx, engine.Styles, contentX + contentW * 0.6667, currentY, contentW * 0.3333, row3H, valueFontOverride: valueFontOverride);
                currentY += row3H;

                // 3. IE / IE ST / CNPJ
                new DanfeField("INSCRIÇÃO ESTADUAL", model.Emitente.InscricaoEstadual, 33.33)
                    .Draw(gfx, engine.Styles, contentX, currentY, contentW * 0.3333, row4H, valueFontOverride: valueFontOverride);
                new DanfeField("INSCRIÇÃO ESTADUAL DO SUBST. TRIBUT.", model.Emitente.InscricaoEstadualSt ?? "", 33.33)
                    .Draw(gfx, engine.Styles, contentX + contentW * 0.3333, currentY, contentW * 0.3333, row4H, valueFontOverride: valueFontOverride);
                new DanfeField("CNPJ", DocumentFormatter.CnpjCpf(model.Emitente.Cnpj), 33.34)
                    .Draw(gfx, engine.Styles, contentX + contentW * 0.6667, currentY, contentW * 0.3334, row4H, valueFontOverride: valueFontOverride);
                currentY += row4H;

                // 4. Duplicatas que não couberam nas páginas anteriores
                currentY += invoiceBlock.Draw(gfx, engine.Styles, contentX, currentY, p);
            }

            // --- TÍTULO DOS ITENS ---
            currentY += 6.0;
            var grayBrush = new XSolidBrush(XColor.FromArgb(224, 224, 224));
            gfx.DrawRectangle(engine.Styles.BorderPen, grayBrush, contentX, currentY, contentW, titleBarH);
            var titleFormat = new XStringFormat { Alignment = XStringAlignment.Near, LineAlignment = XLineAlignment.Center };
            var titleFont = new XFont(DanfeFontResolver.FamilyName, 6.0, XFontStyleEx.Bold);
            gfx.DrawString("DADOS DO PRODUTO / SERVIÇOS", titleFont, engine.Styles.TextBrush,
                new XRect(contentX + 4, currentY, contentW - 8, titleBarH), titleFormat);
            currentY += titleBarH;

            // --- GRADE DE ITENS ---
            if (p < plan.Slices.Count)
            {
                var slice = plan.Slices[p];
                itemGrid.Draw(gfx, engine.Styles, slice, items, rowHeights, columns,
                    contentX, currentY, contentW, drawColumnHeaders: true);
            }

            // --- RODAPÉ FIXO DA PÁGINA ---
            double footerY = engine.MarginTopPt + engine.UsableHeight - footerH;
            additionalBlock.Draw(gfx, engine.Styles, contentX, footerY + 6.0, contentW);

            // Linha de Copyright / Impresso por
            if (options.EmitFooter)
            {
                DrawFooterText(gfx, engine, model, contentX, contentW);
            }

            // --- MARCA D'ÁGUA ---
            DrawStatusWatermark(gfx, engine, model, options);
        }
    }

    internal static void DrawFooterText(XGraphics gfx, DanfeEngine engine, DanfeModel model, double x, double width, string? footerText = null)
    {
        var footerTextFont = new XFont(DanfeFontResolver.FamilyName, 5.0, XFontStyleEx.Italic);
        var formatRight = new XStringFormat { Alignment = XStringAlignment.Far, LineAlignment = XLineAlignment.Far };
        footerText ??= $"NFEDanfe  impresso em {DateTime.Now:dd/MM/yyyy HH:mm:ss} - layout NF-e {model.DadosDanfe.VersaoLayout}";
        gfx.DrawString(footerText, footerTextFont, engine.Styles.TextBrush,
            new XRect(x, engine.MarginTopPt + engine.UsableHeight + 2.0, width, 10), formatRight);
    }

    internal static void DrawStatusWatermark(XGraphics gfx, DanfeEngine engine, DanfeModel model, DanfeOptions options)
    {
        bool isCancelada = options.CanceledOverride ?? model.DadosDanfe.IsCancelada;
        if (isCancelada)
        {
            DrawWatermark(gfx, engine, "NOTA FISCAL CANCELADA");
        }
        else if (options.Ambiente == DanfeAmbiente.Homologacao || model.DadosDanfe.TipoAmbiente == 2)
        {
            DrawWatermark(gfx, engine, "SEM VALOR FISCAL");
        }
    }

    private static DanfePageMode ResolvePageMode(DanfeModel model, DanfeOptions options)
    {
        int tipoImpressao = options.TipoImpressaoOverride ?? model.DadosDanfe.TipoImpressao;
        return tipoImpressao == 2 || options.PageMode == DanfePageMode.Landscape
            ? DanfePageMode.Landscape
            : DanfePageMode.Portrait;
    }

    private static double DrawLocal(XGraphics gfx, DanfeStyleCatalog styles, double x, double y, double width, double fieldH, XFont? valueFont, string titulo, LocalEntrega local)
    {
        double titleH = 12.0;
        double height = titleH + fieldH * 3.0;

        var grayBrush = new XSolidBrush(XColor.FromArgb(240, 240, 240));
        gfx.DrawRectangle(styles.BorderPen, grayBrush, x, y, width, titleH);

        var titleFormat = new XStringFormat { Alignment = XStringAlignment.Near, LineAlignment = XLineAlignment.Center };
        var titleFont = new XFont(DanfeFontResolver.FamilyName, 6.0, XFontStyleEx.Bold);
        gfx.DrawString(titulo, titleFont, styles.TextBrush,
            new XRect(x + 4, y, width - 8, titleH), titleFormat);
        y += titleH;

        Campo("NOME / RAZÃO SOCIAL", local.RazaoSocial ?? "", 0, 0.5);
        Campo("CNPJ / CPF", DocumentFormatter.CnpjCpf(local.Documento), 0.5, 0.25);
        Campo("INSCRIÇÃO ESTADUAL", local.InscricaoEstadual ?? "", 0.75, 0.25);

        y += fieldH;

        Campo("ENDEREÇO", DocumentFormatter.Address(local.Endereco), 0, 0.58);
        Campo("BAIRRO / DISTRITO", local.Endereco.Bairro, 0.58, 0.29);
        Campo("CEP", DocumentFormatter.Cep(local.Endereco.Cep), 0.87, 0.13);

        y += fieldH;

        Campo("MUNICÍPIO", local.Endereco.Municipio, 0, 0.69);
        Campo("UF", local.Endereco.Uf, 0.69, 0.06);
        Campo("FONE / FAX", DocumentFormatter.Phone(local.Telefone), 0.75, 0.25);

        return height;

        void Campo(string label, string valor, double inicio, double largura) =>
            new DanfeField(label, valor.ToUpper(DocumentFormatter.Brazil), largura * 100)
                .Draw(gfx, styles, x + width * inicio, y, width * largura, fieldH, valueFontOverride: valueFont);
    }

    private static void DrawWatermark(XGraphics gfx, DanfeEngine engine, string text)
    {
        var state = gfx.Save();

        double centerX = engine.MarginLeftPt + engine.UsableWidth / 2;
        double centerY = engine.MarginTopPt + engine.UsableHeight / 2;

        gfx.TranslateTransform(centerX, centerY);
        gfx.RotateTransform(-45);

        var watermarkFont = new XFont(DanfeFontResolver.FamilyName, 44, XFontStyleEx.Bold);
        var format = new XStringFormat
        {
            Alignment = XStringAlignment.Center,
            LineAlignment = XLineAlignment.Center
        };

        gfx.DrawString(text, watermarkFont, engine.Styles.WatermarkBrush,
            new XRect(-250, -30, 500, 60), format);

        gfx.Restore(state);
    }

    private static DanfeModel ConvertToModel(DanfeData data)
    {
        var emitente = new Emitente(
            RazaoSocial: data.RazaoSocialEmitente,
            NomeFantasia: data.RazaoSocialEmitente,
            Cnpj: data.CnpjEmitente,
            InscricaoEstadual: data.IeEmitente,
            InscricaoEstadualSt: null,
            Endereco: new Endereco(data.EnderecoEmitente, "", "", "", data.MunicipioEmitente, data.UfEmitente, data.CepEmitente),
            Telefone: data.FoneEmitente,
            LogoBytes: null
        );

        string destRazao = data.RazaoSocialDest;
        if (data.Ambiente == DanfeAmbiente.Homologacao)
        {
            destRazao = "NF-E EMITIDA EM AMBIENTE DE HOMOLOGACAO - SEM VALOR FISCAL";
        }

        var dest = new Destinatario(
            RazaoSocial: destRazao,
            Documento: data.CnpjCpfDest,
            Endereco: new Endereco(data.EnderecoDest, "", "", data.BairroDest, data.MunicipioDest, data.UfDest, data.CepDest),
            InscricaoEstadual: data.IeDest,
            Telefone: data.FoneDest
        );

        var dados = new DadosDanfe(
            TipoOperacao: int.TryParse(data.TipoOperacao, out int to) ? to : 1,
            NaturezaOperacao: data.NaturezaOperacao,
            ChaveAcesso: data.ChaveAcesso,
            ProtocoloAutorizacao: data.Protocolo,
            DataProtocolo: DateTime.TryParse(data.DataProtocolo, out DateTime dp) ? dp : DateTime.MinValue,
            Numero: int.TryParse(data.Numero, out int num) ? num : 0,
            Serie: int.TryParse(data.Serie, out int ser) ? ser : 1,
            PaginaAtual: 1,
            TotalPaginas: 1,
            DataEmissao: DateTime.TryParse(data.DataEmissao, out DateTime de) ? de : DateTime.MinValue,
            DataEntradaSaida: DateTime.TryParse(data.DataEntradaSaida, out DateTime des) ? des : null,
            VersaoLayout: data.VersaoLayout,
            TipoImpressao: 1,
            TipoAmbiente: data.Ambiente == DanfeAmbiente.Homologacao ? 2 : 1,
            IsCancelada: false
        );

        var impostos = new ImpostosModel(
            BaseCalculoIcms: decimal.TryParse(data.BaseIcms, out decimal bi) ? bi : 0,
            ValorIcms: decimal.TryParse(data.ValorIcms, out decimal vi) ? vi : 0,
            BaseCalculoIcmsSt: decimal.TryParse(data.BaseIcmsSt, out decimal bist) ? bist : 0,
            ValorIcmsSt: decimal.TryParse(data.ValorIcmsSt, out decimal vist) ? vist : 0,
            ValorFcp: 0,
            ValorProdutos: decimal.TryParse(data.ValorProdutos, out decimal vp) ? vp : 0,
            ValorFrete: decimal.TryParse(data.ValorFrete, out decimal vf) ? vf : 0,
            ValorSeguro: decimal.TryParse(data.ValorSeguro, out decimal vs) ? vs : 0,
            ValorDesconto: decimal.TryParse(data.Desconto, out decimal vd) ? vd : 0,
            OutrasDespesas: decimal.TryParse(data.OutrasDespesas, out decimal od) ? od : 0,
            ValorIpi: decimal.TryParse(data.ValorIpi, out decimal vipi) ? vipi : 0,
            ValorIcmsUfDest: 0,
            ValorTotTrib: decimal.TryParse(data.ValorTributos, out decimal vt) ? vt : 0,
            ValorIi: 0,
            ValorIcmsUfRemet: 0,
            ValorPis: decimal.TryParse(data.ValorPis, out decimal vpis) ? vpis : 0,
            ValorCofins: decimal.TryParse(data.ValorCofins, out decimal vcof) ? vcof : 0,
            ValorNota: decimal.TryParse(data.ValorTotal, out decimal vn) ? vn : 0
        );

        var transportador = new TransportadorModel(
            RazaoSocial: data.TransportadoraNome,
            FretePorConta: data.ModalidadeFrete,
            CodigoAntt: "",
            PlacaVeiculo: data.PlacaVeiculo,
            UfPlaca: data.UfVeiculo,
            Documento: data.TransportadoraCnpj,
            EnderecoCompleto: "",
            Municipio: "",
            Uf: "",
            InscricaoEstadual: "",
            QuantidadeVolumes: null,
            Especie: "",
            Marca: "",
            Numeracao: "",
            PesoBruto: null,
            PesoLiquido: null
        );

        var produtos = data.Itens.Select(i => new ProdutoModel(
            Codigo: i.CodigoProduto,
            Descricao: i.Descricao,
            Ncm: i.Ncm,
            CstCsosn: i.Cst,
            Cfop: i.Cfop,
            Unidade: i.Unidade,
            Quantidade: decimal.TryParse(i.Quantidade, out decimal q) ? q : 0,
            ValorUnitario: decimal.TryParse(i.ValorUnitario, out decimal vu) ? vu : 0,
            ValorTotal: decimal.TryParse(i.ValorTotal, out decimal vt) ? vt : 0,
            ValorDesconto: 0,
            BaseCalculoIcms: decimal.TryParse(i.BaseIcms, out decimal bci) ? bci : 0,
            ValorIcms: decimal.TryParse(i.ValorIcms, out decimal vic) ? vic : 0,
            ValorIpi: decimal.TryParse(i.ValorIpi, out decimal vip) ? vip : 0,
            AliquotaIcms: 0,
            AliquotaIpi: 0
        )).ToList();

        var duplicatas = data.Duplicatas.Select(d => new DuplicataModel(
            Numero: d.Numero,
            Vencimento: DateTime.TryParse(d.Vencimento, out DateTime dv) ? dv : DateTime.MinValue,
            Valor: decimal.TryParse(d.Valor, out decimal val) ? val : 0
        )).ToList();

        var cobranca = new CobrancaModel(null, null, null, null, duplicatas);
        var adicionais = new DadosAdicionaisModel(data.InformacoesComplementares, null, null);

        return new DanfeModel(
            Emitente: emitente,
            DadosDanfe: dados,
            Destinatario: dest,
            ValorTotal: impostos.ValorNota,
            Cobranca: cobranca,
            Impostos: impostos,
            Transportador: transportador,
            Produtos: produtos,
            DadosAdicionais: adicionais
        );
    }

    private static int GetLinesCount(XGraphics gfx, string text, XFont font, double maxWidth)
    {
        if (string.IsNullOrEmpty(text)) return 1;

        string[] rawLines = text.Split('\n');
        int totalLines = 0;

        foreach (var rawLine in rawLines)
        {
            string[] words = rawLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                totalLines++;
                continue;
            }

            int lines = 1;
            string currentLine = "";

            foreach (string word in words)
            {
                string testLine = string.IsNullOrEmpty(currentLine) ? word : currentLine + " " + word;
                double width = gfx.MeasureString(testLine, font).Width;
                if (width > maxWidth)
                {
                    lines++;
                    currentLine = word;
                }
                else
                {
                    currentLine = testLine;
                }
            }
            totalLines += lines;
        }

        return totalLines;
    }
}
