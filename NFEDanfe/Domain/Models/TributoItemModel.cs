namespace NFEDanfe.Domain.Models;

/// <summary>Base, alíquota e valor de um tributo no detalhamento do item.</summary>
/// <param name="Base">Base monetária ou, na modalidade Ad Rem, quantidade tributada.</param>
/// <param name="Aliquota">Percentual ou, na modalidade Ad Rem, valor por unidade de medida.</param>
/// <param name="Valor">Valor do tributo.</param>
/// <param name="AdRem">Indica tributação por unidade de medida.</param>
/// <param name="Unidade">Unidade de medida da base quantitativa.</param>
/// <param name="Nome">Rótulo impresso para parcelas complementares.</param>
public record TributoItemModel(
    decimal? Base,
    decimal? Aliquota,
    decimal? Valor,
    bool AdRem = false,
    string? Unidade = null,
    string? Nome = null
);
