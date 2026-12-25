namespace NFEDanfe.Domain.Models;

/// <summary>Representa os totais de impostos do DANFE.</summary>
public record ImpostosModel(
    decimal BaseCalculoIcms,
    decimal ValorIcms,
    decimal BaseCalculoIcmsSt,
    decimal ValorIcmsSt,
    decimal? ValorFcp,
    decimal ValorProdutos,
    decimal ValorFrete,
    decimal ValorSeguro,
    decimal ValorDesconto,
    decimal OutrasDespesas,
    decimal ValorIpi,
    decimal ValorIcmsUfDest,
    decimal ValorTotTrib,
    decimal ValorIi,
    decimal ValorIcmsUfRemet,
    decimal ValorPis,
    decimal ValorCofins,
    decimal ValorNota
)
{
    /// <summary>Valor total do FCP retido por substituição tributária (vFCPST).</summary>
    public decimal? ValorFcpSt { get; init; }

    /// <summary>Valor total do FCP na UF de destino (vFCPUFDest).</summary>
    public decimal? ValorFcpUfDest { get; init; }

    /// <summary>Quantidade tributada do ICMS monofásico (qBCMono).</summary>
    public decimal? BaseIcmsMonofasico { get; init; }

    /// <summary>Valor do ICMS monofásico (vICMSMono).</summary>
    public decimal? ValorIcmsMonofasico { get; init; }

    /// <summary>Quantidade tributada do ICMS monofásico sujeito a retenção (qBCMonoReten).</summary>
    public decimal? BaseIcmsMonofasicoRetencao { get; init; }

    /// <summary>Valor do ICMS monofásico sujeito a retenção (vICMSMonoReten).</summary>
    public decimal? ValorIcmsMonofasicoRetencao { get; init; }

    /// <summary>Totais do IBS, da CBS e do Imposto Seletivo.</summary>
    public TotaisReformaTributariaModel? ReformaTributaria { get; init; }

    /// <summary>Totais do ISSQN, quando informados.</summary>
    public IssqnModel? Issqn { get; init; }

    /// <summary>Valor total da NF-e com IBS, CBS e IS (vNFTot), quando informado.</summary>
    public decimal? ValorNotaComTributos { get; init; }
}
