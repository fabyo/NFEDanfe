namespace NFEDanfe.Domain.Models;

/// <summary>Totais do ISSQN da NF-e.</summary>
public record IssqnModel(
    string InscricaoMunicipal,
    decimal ValorServicos,
    decimal BaseCalculo,
    decimal ValorIssqn
);
