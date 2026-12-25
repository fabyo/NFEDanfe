using System;
using System.Collections.Generic;
using NFEDanfe.Grid;

namespace NFEDanfe.Pagination;

/// <summary>Motor de cálculo de paginação da grade de itens com alturas dinâmicas.</summary>
public static class DanfePaginator
{
    /// <summary>Calcula o plano de paginação para os itens do DANFE com base em alturas individuais.</summary>
    public static DanfePagePlan Calculate(
        IReadOnlyList<double> rowHeights,
        double availableHeightPage1Pt,
        double availableHeightContinuationPt) =>
        Calculate(
            rowHeights,
            page => page == 0 ? availableHeightPage1Pt : availableHeightContinuationPt,
            availableHeightContinuationPt);

    /// <summary>Calcula o plano quando a altura livre varia por página e há um mínimo de páginas a emitir.</summary>
    internal static DanfePagePlan Calculate(
        IReadOnlyList<double> rowHeights,
        Func<int, double> availableHeight,
        double fullPageHeightPt,
        int minimumPages = 1)
    {
        ArgumentNullException.ThrowIfNull(rowHeights);

        if (rowHeights.Count == 0 && minimumPages <= 1)
        {
            return new DanfePagePlan
            {
                TotalPages = 1,
                Slices = new[]
                {
                    new DanfeItemPageSlice
                    {
                        PageIndex = 0,
                        FirstItemIndex = 0,
                        ItemCount = 0,
                        AvailableHeight = availableHeight(0)
                    }
                }
            };
        }

        var slices = new List<DanfeItemPageSlice>();
        int currentIndex = 0;
        int pageIndex = 0;

        while (currentIndex < rowHeights.Count)
        {
            double available = availableHeight(pageIndex);
            double currentSum = 0;
            int count = 0;

            for (int i = currentIndex; i < rowHeights.Count; i++)
            {
                double nextHeight = rowHeights[i];
                if (currentSum + nextHeight > available)
                {
                    break;
                }
                currentSum += nextHeight;
                count++;
            }

            // Se nenhum item couber em uma página parcialmente ocupada, a grade segue na próxima.
            if (count == 0 && pageIndex < Math.Max(1, minimumPages) && rowHeights[currentIndex] <= fullPageHeightPt)
            {
                slices.Add(new DanfeItemPageSlice { PageIndex = pageIndex, FirstItemIndex = currentIndex, AvailableHeight = available });
                pageIndex++;
                continue;
            }

            // Garante progresso caso uma única linha seja mais alta que o espaço disponível da página
            if (count == 0)
            {
                count = 1;
                currentSum = rowHeights[currentIndex];
            }

            slices.Add(new DanfeItemPageSlice
            {
                PageIndex = pageIndex,
                FirstItemIndex = currentIndex,
                ItemCount = count,
                AvailableHeight = available
            });

            currentIndex += count;
            pageIndex++;
        }

        for (; pageIndex < minimumPages; pageIndex++)
        {
            slices.Add(new DanfeItemPageSlice
            {
                PageIndex = pageIndex,
                FirstItemIndex = currentIndex,
                AvailableHeight = Math.Max(0, availableHeight(pageIndex))
            });
        }

        return new DanfePagePlan
        {
            TotalPages = slices.Count,
            Slices = slices
        };
    }
}
