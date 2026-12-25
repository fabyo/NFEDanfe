namespace NFEDanfe.Domain.Models;

/// <summary>Totais do IBS, da CBS e do Imposto Seletivo da NF-e.</summary>
public record TotaisReformaTributariaModel(
    decimal ValorCbs,
    decimal ValorIbsUf,
    decimal ValorIbsMunicipio,
    decimal ValorImpostoSeletivo,
    decimal? ValorIbsMonofasico = null,
    decimal? ValorCbsMonofasica = null,
    decimal? ValorIbsMonofasicoRetencao = null,
    decimal? ValorCbsMonofasicaRetencao = null
);
