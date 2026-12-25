using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using NFEDanfe.Domain.Formatting;
using NFEDanfe.Domain.Models;

namespace NFEDanfe.Domain.Parser;

/// <summary>Lê os campos do XML exigidos pelo DANFE da Reforma Tributária (NT 2026.010 e NT 2025.002).</summary>
internal static class ReformaTributariaParser
{
    private static readonly XNamespace Ns = "http://www.portalfiscal.inf.br/nfe";

    internal static TotaisReformaTributariaModel? ParseTotais(XElement total)
    {
        XElement? isTot = total.Element(Ns + "ISTot");
        XElement? ibsCbs = total.Element(Ns + "IBSCBSTot");
        if (isTot == null && ibsCbs == null)
        {
            return null;
        }

        XElement? ibs = ibsCbs?.Element(Ns + "gIBS");
        XElement? mono = ibsCbs?.Element(Ns + "gMono");

        return new TotaisReformaTributariaModel(
            ValorCbs: (ibsCbs?.Element(Ns + "gCBS")).Decimal(Ns, "vCBS"),
            ValorIbsUf: (ibs?.Element(Ns + "gIBSUF")).Decimal(Ns, "vIBSUF"),
            ValorIbsMunicipio: (ibs?.Element(Ns + "gIBSMun")).Decimal(Ns, "vIBSMun"),
            ValorImpostoSeletivo: isTot.Decimal(Ns, "vIS"),
            ValorIbsMonofasico: mono.NullableDecimal(Ns, "vIBSMono"),
            ValorCbsMonofasica: mono.NullableDecimal(Ns, "vCBSMono"),
            ValorIbsMonofasicoRetencao: mono.NullableDecimal(Ns, "vIBSMonoReten"),
            ValorCbsMonofasicaRetencao: mono.NullableDecimal(Ns, "vCBSMonoReten"));
    }

    internal static ProdutoModel CompletarItem(XElement det, ProdutoModel produto)
    {
        XElement? prod = det.Element(Ns + "prod");
        XElement? imposto = det.Element(Ns + "imposto");
        XElement? icms = imposto?.Element(Ns + "ICMS")?.Elements().FirstOrDefault();
        XElement? ipi = imposto?.Element(Ns + "IPI")?.Element(Ns + "IPITrib");
        XElement? seletivo = imposto?.Element(Ns + "IS");
        XElement? ibsCbs = imposto?.Element(Ns + "IBSCBS");
        string unidade = prod.Text(Ns, "uTrib", produto.Unidade);
        var complementares = new List<TributoItemModel>();

        ProdutoModel completo = produto with
        {
            InformacoesAdicionais = AdditionalDataText.NormalizeNullable(det.Element(Ns + "infAdProd")?.Value),
            ClassificacaoTributaria = ibsCbs?.Element(Ns + "cClassTrib")?.Value.Trim(),
            BaseCalculoIpi = ipi.Decimal(Ns, "vBC"),
            IpiPorUnidade = ipi?.Element(Ns + "qUnid") == null
                ? null
                : AdRem(ipi, "qUnid", "vUnid", "vIPI", unidade),
            IcmsMonofasico = ParseIcmsMonofasico(icms, unidade, complementares)
        };

        completo = ComSeletivo(completo, seletivo);
        completo = ComIbsCbs(completo, ibsCbs?.Element(Ns + "gIBSCBS"));
        completo = ComMonofasia(completo, ibsCbs?.Element(Ns + "gIBSCBSMono"), unidade, complementares);
        return completo with { TributosComplementares = complementares };
    }

    private static TributoItemModel? ParseIcmsMonofasico(
        XElement? icms, string unidade, List<TributoItemModel> complementares)
    {
        if (icms?.Element(Ns + "vICMSMonoReten") != null)
        {
            complementares.Add(AdRem(icms, "qBCMonoReten", "adRemICMSReten", "vICMSMonoReten", unidade, "ICMS RETEN."));
        }

        if (icms?.Element(Ns + "vICMSMono") != null)
        {
            return AdRem(icms, "qBCMono", "adRemICMS", "vICMSMono", unidade);
        }

        if (icms?.Element(Ns + "vICMSMonoRet") != null)
        {
            complementares.Add(AdRem(icms, "qBCMonoRet", "adRemICMSRet", "vICMSMonoRet", unidade, "ICMS RET. ANT."));
        }

        return null;
    }

    private static ProdutoModel ComSeletivo(ProdutoModel produto, XElement? seletivo)
    {
        if (seletivo == null)
        {
            return produto;
        }

        // adRemIS é o nome vigente (NT 2025.002 v1.61); pISEspec foi usado nas versões anteriores.
        decimal? aliquotaEspecifica = seletivo.NullableDecimal(Ns, "adRemIS")
            ?? seletivo.NullableDecimal(Ns, "pISEspec");

        return produto with
        {
            ImpostoSeletivo = Percentual(seletivo, "vBCIS", "pIS", "vIS"),
            ImpostoSeletivoEspecifico = aliquotaEspecifica is null or 0
                ? null
                : new TributoItemModel(
                    seletivo.NullableDecimal(Ns, "qTrib"),
                    aliquotaEspecifica,
                    null,
                    AdRem: true,
                    Unidade: seletivo.Text(Ns, "uTrib"))
        };
    }

    private static ProdutoModel ComIbsCbs(ProdutoModel produto, XElement? grupo)
    {
        if (grupo == null)
        {
            return produto;
        }

        decimal? baseCalculo = grupo.NullableDecimal(Ns, "vBC");
        return produto with
        {
            IbsUf = Parcela(grupo.Element(Ns + "gIBSUF"), "pIBSUF", "vIBSUF"),
            IbsMunicipio = Parcela(grupo.Element(Ns + "gIBSMun"), "pIBSMun", "vIBSMun"),
            Cbs = Parcela(grupo.Element(Ns + "gCBS"), "pCBS", "vCBS")
        };

        // Com redução de alíquota ou compra governamental (gRed), imprime-se a alíquota efetiva.
        TributoItemModel? Parcela(XElement? parcela, string aliquota, string valor) => parcela == null
            ? null
            : new TributoItemModel(
                baseCalculo,
                (parcela.Element(Ns + "gRed")).NullableDecimal(Ns, "pAliqEfet") ?? parcela.NullableDecimal(Ns, aliquota),
                parcela.NullableDecimal(Ns, valor));
    }

    private static ProdutoModel ComMonofasia(
        ProdutoModel produto, XElement? mono, string unidade, List<TributoItemModel> complementares)
    {
        if (mono == null)
        {
            return produto;
        }

        // Até a NT 2025.002 v1.4x, IBS e CBS compartilhavam os subgrupos diretamente sob gIBSCBSMono.
        XElement? ibsAdValorem = mono.Element(Ns + "gIBSMonoAdValorem");
        XElement? cbsAdValorem = mono.Element(Ns + "gCBSMonoAdValorem");
        XElement ibs = ibsAdValorem ?? mono.Element(Ns + "gIBSMonoAdRem") ?? mono;
        XElement cbs = cbsAdValorem ?? mono.Element(Ns + "gCBSMonoAdRem") ?? mono;

        AdicionarComplementares(ibs, "IBS", ibsAdValorem != null, unidade, complementares);
        AdicionarComplementares(cbs, "CBS", cbsAdValorem != null, unidade, complementares);

        XElement? ibsPadrao = ibs.Element(Ns + "gMonoPadrao");
        if (ibsAdValorem != null && ibsPadrao != null)
        {
            produto = produto with
            {
                IbsUf = Percentual(ibsPadrao, "vBCMono", "pAliqMonoUF", "vIBSMonoUF"),
                IbsMunicipio = Percentual(ibsPadrao, "vBCMono", "pAliqMonoMun", "vIBSMonoMun")
            };
        }
        else if (ibsPadrao?.Element(Ns + "vIBSMono") != null)
        {
            produto = produto with { IbsMonofasico = AdRem(ibsPadrao, "qBCMono", "adRemIBS", "vIBSMono", unidade) };
        }

        XElement? cbsPadrao = cbs.Element(Ns + "gMonoPadrao");
        if (cbsPadrao?.Element(Ns + "vCBSMono") != null)
        {
            produto = produto with
            {
                Cbs = cbsAdValorem != null
                    ? Percentual(cbsPadrao, "vBCMono", "pAliqMonoCBS", "vCBSMono")
                    : AdRem(cbsPadrao, "qBCMono", "adRemCBS", "vCBSMono", unidade)
            };
        }

        return produto;
    }

    private static void AdicionarComplementares(
        XElement grupo, string tributo, bool adValorem, string unidade, List<TributoItemModel> complementares)
    {
        XElement? retencao = grupo.Element(Ns + "gMonoReten");
        if (retencao?.Element(Ns + $"v{tributo}MonoReten") != null)
        {
            string nome = $"{tributo} RETEN.";
            complementares.Add(adValorem
                ? Percentual(retencao, "vBCMonoReten", "pAliqMonoReten", $"v{tributo}MonoReten") with { Nome = nome }
                : AdRem(retencao, "qBCMonoReten", $"adRem{tributo}Reten", $"v{tributo}MonoReten", unidade, nome));
        }

        XElement? retido = grupo.Element(Ns + "gMonoRet");
        if (retido?.Element(Ns + $"v{tributo}MonoRet") != null)
        {
            complementares.Add(AdRem(retido, "qBCMonoRet", $"adRem{tributo}Ret", $"v{tributo}MonoRet", unidade, $"{tributo} RET. ANT."));
        }

        XElement? diferenca = grupo.Element(Ns + "gpBioDiferenca");
        if (diferenca?.Element(Ns + $"v{tributo}Diferenca") != null)
        {
            complementares.Add(new TributoItemModel(
                diferenca.NullableDecimal(Ns, "qBCBioComb"),
                null,
                diferenca.NullableDecimal(Ns, $"v{tributo}Diferenca"),
                AdRem: true,
                Unidade: unidade,
                Nome: $"{tributo} DIF. BIO"));
        }
    }

    private static TributoItemModel Percentual(XElement grupo, string baseCalculo, string aliquota, string valor) =>
        new(grupo.NullableDecimal(Ns, baseCalculo), grupo.NullableDecimal(Ns, aliquota), grupo.NullableDecimal(Ns, valor));

    private static TributoItemModel AdRem(
        XElement grupo, string quantidade, string aliquota, string valor, string unidade, string? nome = null) =>
        new(grupo.NullableDecimal(Ns, quantidade), grupo.NullableDecimal(Ns, aliquota), grupo.NullableDecimal(Ns, valor), true, unidade, nome);
}
