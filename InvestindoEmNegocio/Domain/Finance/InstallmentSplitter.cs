namespace InvestindoEmNegocio.Domain.Finance;

/// <summary>
/// Divide o valor total de uma compra parcelada em parcelas com centavos exatos.
/// A diferença de arredondamento fica na primeira parcela, como nas faturas de cartão:
/// 100,00 em 3x vira 33,34 + 33,33 + 33,33. A soma das parcelas é sempre igual ao total.
/// </summary>
public static class InstallmentSplitter
{
    public static IReadOnlyList<decimal> Split(decimal total, int installments)
    {
        if (installments < 1)
            throw new ArgumentException("Quantidade de parcelas deve ser maior que zero.");
        if (total <= 0)
            throw new ArgumentException("Valor total deve ser maior que zero.");
        if (decimal.Round(total, 2) != total)
            throw new ArgumentException("Valor total deve ter no máximo 2 casas decimais.");

        var totalCents = (long)(total * 100);
        if (totalCents < installments)
            throw new ArgumentException("Valor total é pequeno demais para essa quantidade de parcelas.");

        var baseCents = totalCents / installments;
        var remainderCents = totalCents % installments;

        var result = new decimal[installments];
        for (var i = 0; i < installments; i++)
            result[i] = baseCents / 100m;
        result[0] = (baseCents + remainderCents) / 100m;
        return result;
    }
}
