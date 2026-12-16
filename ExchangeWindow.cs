using System;
using System.Collections.Generic;
using System.Linq;
using ExileCore2;
using ExileCore2.PoEMemory;
using ExileCore2.PoEMemory.Components;
using ExileCore2.PoEMemory.Elements;
using ExileCore2.PoEMemory.Elements.Village;
using ExileCore2.PoEMemory.MemoryObjects;
using RectangleF = ExileCore2.Shared.RectangleF;

namespace ExchangeHelper;

/// <summary>Finds things in the game's currency exchange window. It only reads. Labels are used instead of fixed places, so small game updates don't break it.</summary>
public class ExchangeWindow(GameController game)
{
    private const string HaveLabel = "I Have", WantLabel = "I Want", PlaceOrderLabel = "place order", Waiting = "Order Listed";
    private const float OrdersStart = 0.3f; // how far down the window the orders begin
    private const int BuyingIcon = 4, SellingIcon = 5, BuyingCount = 6, SellingCount = 7, StatusText = 3; // inside one order

    public CurrencyExchangePanel Panel => game.IngameState.IngameUi.CurrencyExchangePanel is { IsVisible: true } p ? p : null;
    public CurrencyExchangeCurrencyPickerElement Picker => Panel?.CurrencyPicker is { IsVisible: true } p ? p : null;

    public bool HavePickerOpen => PickerTitled(HaveLabel);
    public bool WantPickerOpen => PickerTitled(WantLabel);
    // IsPickingWantedCurrency is the wrong way round at the moment, so the title is read instead
    private bool PickerTitled(string title) => Picker?.Children.Any(c => c.Text == title) == true;

    public Element HaveSlot => Slot(HaveLabel);
    public Element WantSlot => Slot(WantLabel);

    // The box to click is the wide one right under its label
    private Element Slot(string label)
    {
        var children = Panel?.Children;
        if (children?.FirstOrDefault(c => c.Text == label)?.GetClientRect() is not { } title) return null;
        return children.Where(c => c.ChildCount == 2).FirstOrDefault(c =>
        {
            var r = c.GetClientRect();
            return r.Width > title.Width && r.Left <= title.Center.X && r.Right >= title.Center.X && r.Top >= title.Center.Y && r.Top - title.Bottom < title.Height * 2;
        });
    }

    public Element PlaceOrderButton => Panel?.Children.FirstOrDefault(c => c.Children.Any(g => g.Text == PlaceOrderLabel));

    /// <summary>The X of the open item list: the small square box in its top right corner.</summary>
    public Element PickerClose => Picker is not { } picker ? null : picker.Children
        .Where(c => c.ChildCount == 0 && c.GetClientRect() is { Width: > 20, Height: > 20 } r && Math.Abs(r.Width - r.Height) < 5 && r.Center.X > picker.GetClientRect().Center.X && r.Top < picker.GetClientRect().Top + r.Height * 2)
        .OrderByDescending(c => c.GetClientRect().X).FirstOrDefault();

    /// <summary>What you own, by name. Only the "I Have" list knows.</summary>
    public Dictionary<string, int> Owned()
    {
        var owned = new Dictionary<string, int>();
        if (HavePickerOpen)
            foreach (var option in Picker.Options ?? [])
                if (option.Owned > 0 && option.ItemType?.BaseName is { Length: > 0 } name) owned[name] = option.Owned;
        return owned;
    }

    public Element Option(string item) => Picker?.Options?.Where(o => o.ItemType?.BaseName == item).OrderByDescending(o => InView(o)).FirstOrDefault();

    /// <summary>The part of the picker that shows items. The list is taller than this and scrolls.</summary>
    public RectangleF PickerView
    {
        get
        {
            var picker = Picker;
            var list = picker?.OptionContainer;
            if (list == null) return default;
            var outer = picker.GetClientRect();
            var view = picker.Children.Select(c => c.GetClientRect()).FirstOrDefault(r => r.Width > outer.Width / 2 && r.Height > outer.Height / 2);
            return view.Width > 0 ? view : outer;
        }
    }

    public bool InView(Element option)
    {
        var view = PickerView;
        var r = option.GetClientRect();
        return r.Width > 0 && r.Top >= view.Top && r.Bottom <= view.Bottom;
    }

    public List<Offer> Buyers() => (Panel?.WantedItemStock ?? []).Select(s => new Offer(s.Get, s.Give, s.ListedCount)).ToList();

    // These sellers have listed the item you're selling, so the count is turned into what they're asking for
    public List<Offer> Sellers() => (Panel?.OfferedItemStock ?? []).Select(s => new Offer(s.Give, s.Get, s.Get > 0 ? (long)Math.Ceiling(s.ListedCount * (double)s.Give / s.Get) : 0)).ToList();

    private StashElement Stash => game.IngameState.IngameUi.StashElement is { IsVisible: true } s ? s : null;
    public bool StashOpen => Stash != null;
    public int TabIndex => Stash?.IndexVisibleStash ?? -1;
    public int TabCount => (int)(Stash?.TotalStashes ?? 0);
    public bool TabLoaded => Stash?.VisibleStash?.VisibleInventoryItems != null;
    public RectangleF StashArea => Stash?.GetClientRect() ?? default;

    /// <summary>The name over your stash, when it can be clicked: on the screen and not behind a window.</summary>
    public RectangleF? StashLabel()
    {
        var ui = game.IngameState.IngameUi;
        var screen = game.Window.GetWindowRectangleTimeCache;
        var covered = new[] { Panel as Element, ui.OpenLeftPanel, ui.OpenRightPanel }.Where(e => e is { IsVisible: true }).Select(e => e.GetClientRect()).ToList();
        foreach (var label in ui.ItemsOnGroundLabelsVisible ?? [])
        {
            if (label.ItemOnGround?.Path is not { } path || !path.Contains("Stash", StringComparison.Ordinal) || path.Contains("Guild", StringComparison.Ordinal)) continue;
            if (label.Label?.GetClientRect() is not { Width: > 0 } spot) continue;
            var at = spot.Center;
            if (at.X > 0 && at.Y > 0 && at.X < screen.Width && at.Y < screen.Height && !covered.Any(c => c.Contains(at))) return spot;
        }
        return null;
    }

    /// <summary>How many of an item are in the stash tab that's open.</summary>
    public int InOpenTab(string item) => game.IngameState.IngameUi.StashElement is not { IsVisible: true } stash ? 0
        : stash.VisibleStash?.VisibleInventoryItems?.Where(i => i.Item is { } entity && game.Files.BaseItemTypes.Translate(entity.Path)?.BaseName == item)
            .Sum(i => i.Item.TryGetComponent<Stack>(out var stack) ? stack.Size : 1) ?? 0;

    /// <summary>Changes whenever the offers on show change.</summary>
    public string OffersShown() => string.Join(";", Buyers().Concat(Sellers()));

    /// <summary>Where your listed orders end. With none, it's the top of the space they would use.</summary>
    public float OrdersBottom
    {
        get
        {
            var orders = Panel?.OrderElements?.Where(e => e.IsVisible).Select(e => e.GetClientRect().Bottom).ToList();
            var panel = Panel?.GetClientRect() ?? default;
            return orders is { Count: > 0 } ? orders.Max() : panel.Top + panel.Height * OrdersStart;
        }
    }

    public List<PlacedCurrencyExchangeOrder> Orders => game.IngameState.ServerData.PlacedCurrencyExchangeOrders?.ToList() ?? [];

    /// <summary>The picture to click for each thing that's ready to take, such as sold currency or a cancelled order's items.</summary>
    public List<(Element Icon, string What)> Ready()
    {
        var ready = new List<(Element, string)>();
        var elements = Panel?.OrderElements?.Where(e => e.IsVisible).ToList();
        if (elements == null) return ready;
        foreach (var order in Orders)
        {
            bool bought = order.WantedItemStackSize > 0, returned = order.IsCanceled && order.OfferedItemStackSize > 0;
            if (!bought && !returned) continue;
            var element = elements.FirstOrDefault(e => Matches(e, order));
            if (element == null) continue;
            elements.Remove(element);
            if (bought) ready.Add((element.GetChildAtIndex(BuyingIcon), $"{order.WantedItemStackSize} {order.WantedItemType?.BaseName}"));
            else ready.Add((element.GetChildAtIndex(SellingIcon), $"{order.OfferedItemStackSize} {order.OfferedItemType?.BaseName}"));
        }
        return ready.Where(r => r.Item1 != null).ToList();
    }

    private static bool Matches(Element element, PlacedCurrencyExchangeOrder order) =>
        Number(element.GetChildAtIndex(SellingCount)) == order.OriginalOfferedItemStackSize
        && (order.WantedItemStackSize == 0 || Number(element.GetChildAtIndex(BuyingIcon)?.GetChildAtIndex(1)) == order.WantedItemStackSize
            || element.GetChildAtIndex(StatusText)?.Text != Waiting)
        && Number(element.GetChildAtIndex(BuyingCount)) >= order.WantedItemStackSize;

    /// <summary>The number shown in a box, ignoring any commas, or -1.</summary>
    public static int Number(Element box) => int.TryParse(new string((box?.Text ?? "").Where(char.IsDigit).ToArray()), out int n) ? n : -1;
}
