using System;
using System.Collections.Generic;
using System.Linq;

namespace ExchangeHelper;

/// <summary>One listing: buyers or sellers trading at Want per Have, with this many of the wanted item behind it.</summary>
public record Offer(double Want, double Have, long WantListed)
{
    public double Ratio => Want / Have;
}

public enum PriceMode { SellNow, BetterPrice }

/// <param name="Have">How many to give.</param>
/// <param name="Want">How many to ask for.</param>
public record Amounts(int Have, int Want);

/// <param name="Worth">All of them together, in Exalted Orbs.</param>
/// <param name="Loss">The share of that likely to be gone in a week, from past leagues. Above 0 means it has a green box in NinjaPricer.</param>
public record Sale(string Item, int Count, double Worth, double Loss, string Why)
{
    public bool Green => Loss > 0;
}

/// <summary>The sums and the order of the list. Knows nothing about the game, so it can be tested on its own.</summary>
public static class SaleMath
{
    /// <summary>
    /// SellNow asks for what buyers already pay for the whole amount. BetterPrice matches the cheapest other seller, which can take a while.
    /// Null when there's nobody to trade with, or the amount isn't worth one of the wanted item.
    /// </summary>
    public static Amounts Price(int have, IReadOnlyList<Offer> buyers, IReadOnlyList<Offer> sellers, PriceMode mode)
    {
        double? ratio = mode == PriceMode.SellNow ? Ratio(have, buyers) ?? Cheapest(sellers) : Cheapest(sellers) ?? Ratio(have, buyers);
        if (have <= 0 || ratio is not > 0) return null;
        int want = (int)Math.Floor(have * ratio.Value + 1e-6);
        if (want <= 0) return null;
        // Don't give away the part that's too small to earn another one
        return new Amounts(Math.Min(have, (int)Math.Ceiling(want / ratio.Value - 1e-6)), want);
    }

    /// <summary>The currency that pays the most once everything is turned into one value. Null when none of them can be used.</summary>
    /// <param name="unitValue">What one of a currency is worth, all in the same unit, or 0 when unknown.</param>
    public static string BestCurrency(IEnumerable<(string Currency, Amounts Amounts)> offers, Func<string, double> unitValue) =>
        offers.Where(o => o.Amounts != null && unitValue(o.Currency) > 0).OrderByDescending(o => o.Amounts.Want * unitValue(o.Currency)).Select(o => o.Currency).FirstOrDefault();

    private static double? Cheapest(IReadOnlyList<Offer> sellers) => Real(sellers).Select(o => (double?)o.Ratio).Min();

    // Best buyers first, going down until they can take the whole amount
    private static double? Ratio(int have, IReadOnlyList<Offer> buyers)
    {
        double left = have;
        double? last = null;
        foreach (var offer in Real(buyers).OrderByDescending(o => o.Ratio))
        {
            last = offer.Ratio;
            left -= offer.WantListed / offer.Ratio;
            if (left <= 0) break;
        }
        return last;
    }

    // The game ends each list with a 0/0 line for "everything else"
    private static IEnumerable<Offer> Real(IReadOnlyList<Offer> offers) => offers.Where(o => o is { Want: > 0, Have: > 0, WantListed: > 0 });

    /// <summary>Green boxes first, starting with the one that costs the most to keep.</summary>
    public static List<Sale> Order(IEnumerable<Sale> sales) =>
        sales.OrderByDescending(s => s.Green).ThenByDescending(s => s.Worth * s.Loss).ThenByDescending(s => s.Worth).ToList();
}
