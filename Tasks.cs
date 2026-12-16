using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2.PoEMemory;
using ExileCore2.Shared;

namespace ExchangeHelper;

/// <summary>
/// The three tasks. Each runs once for one click of its button and then stops.
/// None of them presses "place order": that's always left to the player.
/// </summary>
public class Tasks(ExchangeWindow window, Hand hand, Action<string> say)
{
    private const int MostScrolls = 60, OffersTimeoutMs = 2500;

    /// <summary>Chooses the item to sell and the currency to get for it.</summary>
    public async SyncTask<bool> Pick(string item, string currency)
    {
        if (!await hand.WaitForRelease()) return Stop();
        if (window.Panel?.OfferedItemType?.BaseName != item && !await Choose(have: true, item)) return false;
        if (window.Panel?.WantedItemType?.BaseName != currency && !await Choose(have: false, currency)) return false;
        say($"Picked {item}.");
        return true;
    }

    /// <summary>Looks at the live offers in each currency and leaves the one that pays the most picked.</summary>
    public async SyncTask<bool> PickBest(string item, string[] currencies, int owned, PriceMode mode, Func<string, double> unitValue)
    {
        var offers = new List<(string Currency, Amounts Amounts)>();
        foreach (var currency in currencies)
        {
            if (!await Pick(item, currency)) return false;
            offers.Add((currency, SaleMath.Price(owned, window.Buyers(), window.Sellers(), mode)));
        }
        var best = SaleMath.BestCurrency(offers, unitValue);
        if (best == null) return Stop($"I can't get a price for {owned} {item} right now.");
        return await Pick(item, best);
    }

    private async SyncTask<bool> Choose(bool have, string item)
    {
        bool Open() => have ? window.HavePickerOpen : window.WantPickerOpen;
        if (!Open())
        {
            if (window.Picker != null) { say("Close the item list first, then try again."); return false; }
            var slot = have ? window.HaveSlot : window.WantSlot;
            if (slot == null) { say("I can't find the item boxes. The game may have changed."); return false; }
            if (!await hand.Click(slot.GetClientRect())) return Stop();
            if (!await hand.Until(Open)) return Stop("The item list didn't open.");
        }
        if (!await hand.Until(() => window.Option(item) != null)) return Stop($"{item} isn't in the list.");
        if (!await ScrollTo(item)) return false;
        string before = window.OffersShown();
        if (!await hand.Click(window.Option(item).GetClientRect())) return Stop();
        bool Chosen() => window.Picker == null && (have ? window.Panel?.OfferedItemType : window.Panel?.WantedItemType)?.BaseName == item;
        if (!await hand.Until(Chosen)) return Stop($"{item} didn't get picked. Click SELL ONE to try again.");
        // The offers for the old pair can stay on show for a moment. With no offers at all this just runs out of time
        if (window.Panel?.OfferedItemType != null && window.Panel.WantedItemType != null)
            await hand.Until(() => window.OffersShown() is { Length: > 0 } now && now != before, OffersTimeoutMs);
        return !hand.Stopped || Stop();
    }

    private async SyncTask<bool> ScrollTo(string item)
    {
        if (window.InView(window.Option(item))) return true;
        hand.MoveTo(window.PickerView);
        for (int i = 0; i < MostScrolls; i++)
        {
            if (window.Option(item) is not { } option) return Stop();
            if (window.InView(option)) return true;
            if (!await hand.Scroll(down: option.GetClientRect().Center.Y > window.PickerView.Center.Y)) return Stop();
        }
        return Stop($"I couldn't scroll to {item}.");
    }

    /// <summary>Types both amounts and leaves the mouse on "place order" for the player to press.</summary>
    public async SyncTask<bool> Fill(int owned, PriceMode mode)
    {
        if (!await hand.WaitForRelease()) return Stop();
        var panel = window.Panel;
        if (panel?.OfferedItemType == null || panel.WantedItemType == null) return Stop("Pick an item first.");
        string item = panel.OfferedItemType.BaseName, currency = panel.WantedItemType.BaseName;
        if (!await hand.Until(() => window.Buyers().Count + window.Sellers().Count > 0)) return Stop($"Nobody is trading {item} for {currency} right now.");

        var amounts = SaleMath.Price(owned, window.Buyers(), window.Sellers(), mode);
        if (amounts == null) return Stop($"{owned} {item} isn't enough for one {currency}.");
        if (!await hand.Type(panel.OfferedItemCountInput.GetClientRect(), amounts.Have)) return Stop();
        if (!await hand.Type(panel.WantedItemCountInput.GetClientRect(), amounts.Want)) return Stop();

        bool Right() => Shown(panel.OfferedItemCountInput) == amounts.Have && Shown(panel.WantedItemCountInput) == amounts.Want;
        if (!await hand.Until(Right)) return Stop($"The boxes should say {amounts.Have} and {amounts.Want}, but they don't. Don't place it. Click FILL again.");
        if (window.PlaceOrderButton is { } button) hand.MoveTo(button.GetClientRect());
        say($"{amounts.Have} {item} for {amounts.Want} {currency}. Check it, then press PLACE ORDER.");
        return true;
    }

    private static int Shown(Element box) => ExchangeWindow.Number(box);

    /// <summary>Takes the items from one order.</summary>
    public async SyncTask<bool> Collect()
    {
        if (!await hand.WaitForRelease()) return Stop();
        var ready = window.Ready();
        if (ready.Count == 0) return Stop("Nothing is ready to collect yet.");
        if (!await hand.Click(ready[0].Icon.GetClientRect(), holdControl: true)) return Stop();
        int before = ready.Count;
        if (!await hand.Until(() => window.Ready().Count < before)) return Stop("It's still there. Is your inventory full?");
        say($"Collected {ready[0].What}." + (before > 1 ? $" {before - 1} more ready." : ""));
        return true;
    }

    private bool Stop(string why = "Stopped.") { say(why); return false; }
}
