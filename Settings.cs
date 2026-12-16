using System.Collections.Generic;
using System.Drawing;
using ExileCore2.Shared.Attributes;
using ExileCore2.Shared.Interfaces;
using ExileCore2.Shared.Nodes;

namespace ExchangeHelper;

public class ExchangeHelperSettings : ISettings
{
    public ToggleNode Enable { get; set; } = new(true);

    public const string BestValue = "Best of Divine, Chaos or Exalted";

    [Menu("Sell From The Stash", "On: you choose I Want, and SELL ONE Ctrl+clicks a green square in the stash tab that's open. Off: it picks everything from the exchange's own lists")]
    public ToggleNode SellFromStash { get; set; } = new(true);

    [Menu("Get Paid In", "Only used when Sell From The Stash is off. Best of Divine, Chaos or Exalted: uses the one that should be worth the most soon for each item")]
    public ListNode GetPaidIn { get; set; } = new() { Value = BestValue, Values = [BestValue, "Exalted Orb", "Chaos Orb", "Divine Orb"] };

    [Menu("Open The Stash For Me", "SELL ONE opens your stash when it's closed. Your stash has to be in view and not behind a window")]
    public ToggleNode OpenStash { get; set; } = new(true);

    [Menu("Go To The Next Tab", "When a stash tab has nothing to sell, SELL ONE looks through your other tabs until it finds something")]
    public ToggleNode NextTab { get; set; } = new(true);

    [Menu("Choose I Want When It's Empty", "Picks Exalted Orbs, or your Get Paid In currency. It never changes one you chose")]
    public ToggleNode ChooseWant { get; set; } = new(true);

    [Menu("Smallest Sale (exalted)", "Skips anything worth less than this all together. 0 sells everything")]
    public RangeNode<float> SmallestSale { get; set; } = new(3, 0, 50);

    [Menu("Smallest Sale Starts After League Day", "Small sales are still worth it in the first days of a league")]
    public RangeNode<int> SmallestSaleAfterDay { get; set; } = new(2, 0, 30);

    [Menu("Press Place Order", "On: SELL ONE places the order too, one for each click. Off: it fills in the amounts and you press it")]
    public ToggleNode PlaceOrder { get; set; } = new(true);

    [Menu("Lowest Price To Accept (%)", "Won't sell when the offers are below this much of NinjaPricer's price")]
    public RangeNode<int> LowestPrice { get; set; } = new(70, 0, 100);

    [Menu("Allow For Currency Price Changes", "On: uses past leagues to choose the currency that should hold its value best. Off: only looks at what each one is worth today")]
    public ToggleNode LookAhead { get; set; } = new(true);

    [Menu("Smallest Gain Worth Selling For (%)", "Skips an item unless selling should leave you at least this much better off than keeping it. 0 only skips sales that lose out")]
    public RangeNode<int> SmallestGain { get; set; } = new(0, 0, 100);

    [Menu("Wait For A Better Price", "Off: sells straight away at what buyers pay now. On: matches the cheapest other seller, which can take a while")]
    public ToggleNode WaitForBetterPrice { get; set; } = new(false);

    [Menu("Also List EndgameHelper Use Or Sell Items", "Only used when Sell From The Stash is off. Off: only lists items with a green box in NinjaPricer, which are likely to lose value soon")]
    public ToggleNode AlsoUseOrSell { get; set; } = new(false);

    [Menu("Keep This Many Of Each", "Never sells your last few of any item. Set a bigger number for single items at the bottom")]
    public RangeNode<int> KeepBack { get; set; } = new(0, 0, 100);

    [Menu("Pause Between Clicks", "In milliseconds. Raise it if the game misses clicks")]
    public RangeNode<int> Pause { get; set; } = new(80, 30, 500);

    [Menu("Tries For Each Click", "How often to try again when the game misses a click")]
    public RangeNode<int> Tries { get; set; } = new(3, 1, 10);

    [Menu("Show Button Tooltips")] public ToggleNode ShowTips { get; set; } = new(true);
    [Menu("Ignore Clicks Behind Plugin Windows", "On: a button does nothing while another plugin's window covers it")] public ToggleNode IgnoreCoveredClicks { get; set; } = new(false);
    [Menu("Items Shown In The List", "Shows fewer when your orders need the room")] public RangeNode<int> Rows { get; set; } = new(12, 1, 40);

    public RangeNode<int> SellButtonSize { get; set; } = new(74, 16, 150);
    public RangeNode<int> FillButtonSize { get; set; } = new(74, 16, 150);
    public RangeNode<int> CollectButtonSize { get; set; } = new(74, 16, 150);
    public RangeNode<int> SkipButtonSize { get; set; } = new(74, 16, 150);
    public ColorNode SellButtonColor { get; set; } = new(Color.FromArgb(255, 90, 160, 255));
    public ColorNode FillButtonColor { get; set; } = new(Color.FromArgb(255, 255, 215, 40));
    public ColorNode CollectButtonColor { get; set; } = new(Color.FromArgb(255, 70, 230, 100));
    public ColorNode SkipButtonColor { get; set; } = new(Color.FromArgb(255, 225, 110, 255));
    public ColorNode Background { get; set; } = new(Color.FromArgb(240, 23, 26, 31));
    public ColorNode TextColor { get; set; } = new(Color.FromArgb(255, 225, 228, 235));
    public ColorNode SellNowColor { get; set; } = new(Color.FromArgb(255, 77, 217, 115));

    [Menu("Button Names (text size)")] public RangeNode<float> ButtonNameSize { get; set; } = new(TextSize.Default, TextSize.Min, TextSize.Max);
    [Menu("Message (text size)")] public RangeNode<float> MessageSize { get; set; } = new(TextSize.Default, TextSize.Min, TextSize.Max);
    [Menu("List (text size)")] public RangeNode<float> ListSize { get; set; } = new(TextSize.Default, TextSize.Min, TextSize.Max);
    [Menu("Tooltips (text size)")] public RangeNode<float> TipSize { get; set; } = new(TextSize.Default, TextSize.Min, TextSize.Max);

    [Menu("Move Left Or Right")] public RangeNode<int> MoveX { get; set; } = new(0, -3000, 3000);
    [Menu("Move Up Or Down")] public RangeNode<int> MoveY { get; set; } = new(0, -2000, 2000);
    [Menu("Record The Window Layout", "Writes the exchange window's layout to config\\ExchangeHelper. Only needed if a game update breaks the buttons")]
    public ToggleNode RecordLayout { get; set; } = new(false);

    // Edited at the bottom of the settings. Null until the first run, so removing an item sticks
    [IgnoreMenu] public List<string> NeverSell { get; set; }

    // How many of an item to keep, by name. Edited at the bottom of the settings. Null until the first run
    [IgnoreMenu] public Dictionary<string, int> KeepAtLeast { get; set; }

    // Which changes to saved settings have been made, so each happens only once
    [IgnoreMenu] public int Revision { get; set; }
}
