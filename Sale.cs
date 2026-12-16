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

/// <param name="LowestPrice">The least to accept, as a share of NinjaPricer's price.</param>
/// <param name="SmallestGain">How much better off selling must leave you than keeping the item.</param>
/// <param name="OutlookKnown">Whether past leagues say what the currencies will do. Without that, the gain can't be checked.</param>
public record Limits(double LowestPrice, double SmallestGain, bool OutlookKnown);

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

    /// <summary>
    /// The currencies worth asking for, best first, so the right one can be picked straight away without trying them all.
    /// It goes by NinjaPricer's prices. Orbs can't be split, so a small sale for a dear currency loses the part that's left over.
    /// </summary>
    /// <param name="today">What one of a currency is worth now in Exalted Orbs, or 0 when unknown.</param>
    /// <param name="kept">The share of that it's likely to keep.</param>
    public static List<string> Rank(Sale sale, IEnumerable<string> currencies, Func<string, double> today, Func<string, double> kept, Limits limits) =>
        currencies.Where(c => today(c) > 0)
            .Select(c => (Currency: c, Today: Math.Floor(sale.Worth / today(c) + 1e-6) * today(c), Kept: kept(c)))
            .Where(c => Accept(sale, c.Today, c.Today * c.Kept, limits))
            .OrderByDescending(c => c.Today * c.Kept).Select(c => c.Currency).ToList();

    /// <summary>False when the price is far below what the items are worth, or selling is hardly better than keeping them.</summary>
    /// <param name="today">What you'd be paid, in Exalted Orbs.</param>
    /// <param name="later">What that should be worth after the days ahead.</param>
    public static bool Accept(Sale sale, double today, double later, Limits limits) =>
        today > 0 && today >= sale.Worth * limits.LowestPrice && (!limits.OutlookKnown || !sale.Green || later >= sale.Worth * (1 - sale.Loss) * (1 + limits.SmallestGain));

    /// <summary>
    /// The share of its value each currency is likely to keep. All 1 when any is unknown (0), because a known one can't be
    /// compared fairly with an unknown one. Then only today's value counts.
    /// </summary>
    public static (Dictionary<string, double> Kept, bool Known) Outlook(IEnumerable<string> currencies, Func<string, double> shareKept)
    {
        var kept = currencies.ToDictionary(c => c, c => shareKept?.Invoke(c) ?? 0);
        bool known = kept.Values.All(k => k > 0);
        return (known ? kept : kept.ToDictionary(k => k.Key, _ => 1d), known);
    }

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
