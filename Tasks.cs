using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2.PoEMemory;
using ExileCore2.Shared;

namespace ExchangeHelper;

/// <summary>
/// The three tasks. Each runs once for one click of its button and then stops.
/// Only SELL ONE presses "place order", once for each click, and only when the boxes show exactly what was worked out.
/// </summary>
public class Tasks(ExchangeWindow window, Hand hand, Action<string> say, Action<string> note, Func<int> tries)
{
    private const int MostScrolls = 60, OffersTimeoutMs = 2500, ChosenTimeoutMs = 1200;

    /// <summary>Opens the "I Have" list, which is the only place that says what you own.</summary>
    public async SyncTask<bool> OpenOwned()
    {
        if (!await hand.WaitForRelease()) return Stop();
        if (!window.HavePickerOpen && !await OpenList(have: true)) return false;
        return await hand.Until(() => window.Owned().Count > 0) || Stop("The I Have list is empty, so there's nothing to sell.");
    }

    public async SyncTask<bool> CloseList() => window.PickerClose is not { } close || await hand.Click(close.GetClientRect());

    private async SyncTask<bool> OpenList(bool have)
    {
        if (window.Picker != null) return Stop("Close the item list first, then try again.");
        var slot = have ? window.HaveSlot : window.WantSlot;
        if (slot == null) return Stop("I can't find the item boxes. The game may have changed.");
        bool Open() => have ? window.HavePickerOpen : window.WantPickerOpen;
        for (int i = 1; i <= tries(); i++)
        {
            if (!await hand.Settle(() => slot.GetClientRect()) || !await hand.Click(slot.GetClientRect())) return Stop();
            if (await hand.Until(Open, ChosenTimeoutMs)) return true;
            if (hand.Stopped) return Stop();
            note($"try {i}: the {(have ? "I Have" : "I Want")} list didn't open.");
        }
        return Stop("The item list didn't open.");
    }

    /// <summary>Chooses the item to sell and the currency to get for it.</summary>
    public async SyncTask<bool> Pick(string item, string currency)
    {
        if (!await hand.WaitForRelease()) return Stop();
        // An open list has to be used even for the same item, or it would stay in the way
        if ((window.HavePickerOpen || window.Panel?.OfferedItemType?.BaseName != item) && !await Choose(have: true, item)) return false;
        if ((window.WantPickerOpen || window.Panel?.WantedItemType?.BaseName != currency) && !await Choose(have: false, currency)) return false;
        say($"Picked {item}.");
        return true;
    }

    /// <summary>True when the last PickFirst stopped because no currency pays enough.</summary>
    public bool NotWorthIt { get; private set; }

    /// <summary>Picks the item and the first currency. Only goes on to the next one when the live offers turn out too low.</summary>
    /// <param name="accept">Says if this many of a currency is enough.</param>
    public async SyncTask<bool> PickFirst(string item, IReadOnlyList<string> currencies, int owned, PriceMode mode, Func<string, int, bool> accept)
    {
        NotWorthIt = false;
        foreach (var currency in currencies)
        {
            if (!await Pick(item, currency))
            {
                if (hand.Stopped || window.Panel == null) return false;
                continue; // another currency can still be used
            }
            await hand.Until(() => window.Buyers().Count + window.Sellers().Count > 0);
            if (hand.Stopped) return Stop();
            var amounts = SaleMath.Price(owned, window.Buyers(), window.Sellers(), mode);
            if (amounts != null && accept(currency, amounts.Want)) return true;
            note($"{currency} doesn't pay enough for {owned} {item}: {amounts?.Want ?? 0}.");
        }
        NotWorthIt = true;
        return Stop($"Skipped {item}. No good price right now. Click SELL ONE for the next.");
    }

    // The game sometimes misses a click, so each choice is checked and tried again before giving up
    private async SyncTask<bool> Choose(bool have, string item)
    {
        bool Chosen() => window.Picker == null && (have ? window.Panel?.OfferedItemType : window.Panel?.WantedItemType)?.BaseName == item;
        string before = window.OffersShown();
        for (int i = 1; i <= tries() && !Chosen(); i++)
        {
            if (!(have ? window.HavePickerOpen : window.WantPickerOpen) && !await OpenList(have)) return false;
            if (!await hand.Until(() => window.Option(item) != null)) return Stop($"{item} isn't in the list.");
            if (!await ScrollTo(item)) return false;
            if (!await hand.Settle(() => window.Option(item)?.GetClientRect() ?? default)) return Stop();
            // Looked up again, because the list can have moved on since
            if (window.Option(item)?.GetClientRect() is not { } target || !await hand.Click(target)) return Stop();
            if (await hand.Until(Chosen, ChosenTimeoutMs)) break;
            if (hand.Stopped) return Stop();
            note($"try {i}: clicked {item} at {target.Center.X:0},{target.Center.Y:0}, list {(window.Picker == null ? "closed" : "still open")}, box says {(have ? window.Panel?.OfferedItemType : window.Panel?.WantedItemType)?.BaseName ?? "nothing"}.");
        }
        if (!Chosen()) return Stop($"{item} didn't get picked. Click SELL ONE to try again.");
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

    /// <summary>Types both amounts, then leaves the mouse on "place order" or presses it.</summary>
    /// <param name="accept">Says if this many of a currency is enough. Null when you chose the sale yourself.</param>
    public async SyncTask<bool> Fill(int owned, PriceMode mode, bool place = false, Func<string, int, bool> accept = null)
    {
        if (!await hand.WaitForRelease()) return Stop();
        var panel = window.Panel;
        if (panel?.OfferedItemType == null || panel.WantedItemType == null) return Stop("Pick an item first.");
        string item = panel.OfferedItemType.BaseName, currency = panel.WantedItemType.BaseName;
        if (!await hand.Until(() => window.Buyers().Count + window.Sellers().Count > 0)) return Stop($"Nobody is trading {item} for {currency} right now.");

        var amounts = SaleMath.Price(owned, window.Buyers(), window.Sellers(), mode);
        if (amounts == null) return Stop($"{owned} {item} isn't enough for one {currency}.");
        if (accept?.Invoke(currency, amounts.Want) == false) return Stop($"The price for {item} just dropped. Click SELL ONE to try again.");
        if (!await hand.Type(panel.OfferedItemCountInput.GetClientRect(), amounts.Have)) return Stop();
        if (!await hand.Type(panel.WantedItemCountInput.GetClientRect(), amounts.Want)) return Stop();

        bool Right() => panel.OfferedItemType?.BaseName == item && panel.WantedItemType?.BaseName == currency && Shown(panel.OfferedItemCountInput) == amounts.Have && Shown(panel.WantedItemCountInput) == amounts.Want;
        if (!await hand.Until(Right)) return Stop($"The boxes should say {amounts.Have} and {amounts.Want}, but they don't. Don't place it. Click FILL again.");
        if (window.PlaceOrderButton is not { } button) return Stop("I can't find the Place Order button. Press it yourself.");
        if (place) return await PlaceOrder(button, Right, $"{amounts.Have} {item} for {amounts.Want} {currency}");
        hand.MoveTo(button.GetClientRect());
        say($"{amounts.Have} {item} for {amounts.Want} {currency}. Check it, then press PLACE ORDER.");
        return true;
    }

    // Pressed once and never again, because a second press could place a second order
    private async SyncTask<bool> PlaceOrder(Element button, Func<bool> right, string what)
    {
        var before = window.Orders.Select(o => o.PlayerOrderId).ToHashSet();
        if (!right()) return Stop("The boxes changed, so I didn't place it. Click SELL ONE to try again.");
        if (!await hand.Click(button.GetClientRect())) return Stop();
        if (!await hand.Until(() => window.Orders.Any(o => !before.Contains(o.PlayerOrderId)))) return Stop("I pressed Place Order, but no new order showed up. Do you have enough gold and a free order slot?");
        say($"Placed: {what}.");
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
