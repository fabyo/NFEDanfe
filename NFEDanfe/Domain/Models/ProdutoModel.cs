namespace NFEDanfe.Domain.Models;

/// <summary>Representa um produto/serviço no DANFE.</summary>
public record ProdutoModel(
    string Codigo,
    string Descricao,
    string Ncm,
    string CstCsosn,
    string Cfop,
    string Unidade,
    decimal Quantidade,
    decimal ValorUnitario,
    decimal ValorTotal,
    decimal ValorDesconto,
    decimal BaseCalculoIcms,
    decimal ValorIcms,
    decimal ValorIpi,
    decimal AliquotaIcms,
    decimal AliquotaIpi
)
{
    /// <summary>Informações adicionais do item (infAdProd).</summary>
    public string? InformacoesAdicionais { get; init; }

    /// <summary>Classificação tributária do IBS/CBS (cClassTrib).</summary>
    public string? ClassificacaoTributaria { get; init; }

    /// <summary>Base de cálculo do IPI (vBC do grupo IPITrib).</summary>
    public decimal BaseCalculoIpi { get; init; }

    /// <summary>IPI calculado por unidade (qUnid/vUnid), quando informado.</summary>
    public TributoItemModel? IpiPorUnidade { get; init; }

    /// <summary>ICMS monofásico do item, quando informado. Substitui os campos percentuais do ICMS na impressão.</summary>
    public TributoItemModel? IcmsMonofasico { get; init; }

    /// <summary>Parcela estadual do IBS.</summary>
    public TributoItemModel? IbsUf { get; init; }

    /// <summary>Parcela municipal do IBS.</summary>
    public TributoItemModel? IbsMunicipio { get; init; }

    /// <summary>IBS monofásico Ad Rem, que não possui separação entre UF e município.</summary>
    public TributoItemModel? IbsMonofasico { get; init; }

    /// <summary>CBS do item.</summary>
    public TributoItemModel? Cbs { get; init; }

    /// <summary>Imposto Seletivo: base monetária, alíquota percentual e valor total (vIS).</summary>
    public TributoItemModel? ImpostoSeletivo { get; init; }

    /// <summary>Parcela específica (Ad Rem) do Imposto Seletivo. O valor total permanece em <see cref="ImpostoSeletivo"/>.</summary>
    public TributoItemModel? ImpostoSeletivoEspecifico { get; init; }

    /// <summary>Demais parcelas monofásicas do item, como retenção e retido anteriormente.</summary>
    public IReadOnlyList<TributoItemModel> TributosComplementares { get; init; } = [];
}
