using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using ExileCore2;
using ExileCore2.PoEMemory;
using ExileCore2.PoEMemory.Models;
using ExileCore2.Shared;
using ExileCore2.Shared.Nodes;
using Hexa.NET.ImGui;
using Newtonsoft.Json;
using RectangleF = ExileCore2.Shared.RectangleF;
using Squares = System.Collections.Generic.List<(ExileCore2.PoEMemory.Element Square, string Name, int Count, double Value, double Lost, string Why)>;
using Vector2 = System.Numerics.Vector2;

namespace ExchangeHelper;

public class OwnedRecord
{
    public DateTime SavedAt;
    public Dictionary<string, int> Items = [];
}

/// <summary>Buttons beside the currency exchange. One click does one task, and sells one item at most.</summary>
public class ExchangeHelper : BaseSettingsPlugin<ExchangeHelperSettings>
{
    private const string RecordFile = "owned.json", AdviceBridge = "EndgameHelper.GetStackAdvice", GreenBridge = "NinjaPrice.GetSellNow", KeptBridge = "NinjaPrice.GetShareKept", SquaresBridge = "NinjaPrice.GetStashSquares", DayBridge = "NinjaPrice.GetLeagueDay";
    private const int SquaresTimeoutMs = 1200;
    private const float Gap = 8f, Pad = 10f;
    private static readonly string[] Icons = ["one", "two", "collect", "skip"];
    private static readonly string[] KeepByDefault = ["Mirror of Kalandra", "Divine Orb", "Chaos Orb"];
    private static readonly Dictionary<string, int> KeepAtLeastByDefault = new() { ["Orb of Alchemy"] = 20 };
    private static readonly string[] PayWith = ["Divine Orb", "Chaos Orb", "Exalted Orb"];
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(1);

    private record Button(string Icon, string Name, int Size, Color Color, string[] Tip, Func<SyncTask<bool>> Run);

    private readonly HashSet<string> _skipped = [];
    private readonly HashSet<string> _refused = []; // no good price for these in what you want right now
    private readonly HashSet<long> _knownOrders = [];
    private ExchangeWindow _window;
    private Hand _hand;
    private Tasks _tasks;
    private LayoutProbe _probe;
    private OwnedRecord _owned = new();
    private List<Sale> _sales = [];
    private SyncTask<bool> _running;
    private DateTime _refreshAt, _errorAt;
    private string _message = "", _chosen, _refusedFor, _adding = "";
    private bool _wasDown, _ordersSeen, _waiting, _outlookKnown;
    private Dictionary<string, double> _kept = [];

    public override bool Initialise()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Settings.NeverSell ??= [.. KeepByDefault];
        Settings.KeepAtLeast ??= new(KeepAtLeastByDefault);
        UpdateSettings();
        foreach (var icon in Icons) LoadIcon(icon);
        _window = new ExchangeWindow(GameController);
        _hand = new Hand(GameController, () => Settings.Pause.Value);
        _tasks = new Tasks(_window, _hand, Say, text => LogMessage("ExchangeHelper: " + text), () => Settings.Tries.Value);
        _probe = new LayoutProbe(GameController, ConfigDirectory);
        try
        {
            var path = Path.Combine(ConfigDirectory, RecordFile);
            if (File.Exists(path)) _owned = JsonConvert.DeserializeObject<OwnedRecord>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception e) { LogError($"ExchangeHelper: couldn't read your item record: {e.Message}"); }
        return true;
    }

    // Revision 1: Exalted Orbs can be sold, and Divine Orbs joined the currencies to choose from
    private void UpdateSettings()
    {
        if (Settings.Revision >= 1) return;
        Settings.NeverSell.Remove("Exalted Orb");
        if (Settings.GetPaidIn.Value == "Best of Exalted or Chaos") Settings.GetPaidIn.Value = ExchangeHelperSettings.BestValue;
        Settings.Revision = 1;
    }

    // The pictures are built into the dll, because ExileCore2 runs plugins from Plugins\Temp without loose files
    private void LoadIcon(string icon)
    {
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(icon + ".png");
        if (source == null) return;
        var path = Path.Combine(ConfigDirectory, IconName(icon));
        using (var file = File.Create(path)) source.CopyTo(file);
        Graphics.InitImage(IconName(icon), path);
    }

    private static string IconName(string icon) => $"exchangehelper_{icon}.png";

    public override void Render()
    {
        try
        {
            if (_window.Panel == null)
            {
                if (_running != null) Say("The exchange closed before I finished.");
                _running = null; _wasDown = false;
                return;
            }
            if (Settings.RecordLayout) _probe.Tick();
            if (DateTime.Now >= _refreshAt) { _refreshAt = DateTime.Now + RefreshEvery; Refresh(); }
            if (_running != null) TaskUtils.RunOrRestart(ref _running, () => null);
            if (_window.Picker == null) Draw(); // the game's item list opens over this space
        }
        catch (Exception e)
        {
            _running = null;
            if (DateTime.Now < _errorAt) return; // the window can close mid-read, so at most once a minute
            _errorAt = DateTime.Now.AddMinutes(1);
            LogError($"ExchangeHelper: {e.Message}");
        }
    }

    private void Refresh()
    {
        var owned = _window.Owned();
        if (owned.Count > 0) Save(owned);
        TakeOffNewOrders();
        if (Settings.SellFromStash) { ListSquares(); return; }

        var green = GameController.PluginBridge.GetMethod<Func<string, int, string>>(GreenBridge);
        var advice = Settings.AlsoUseOrSell ? GameController.PluginBridge.GetMethod<Func<string, int, string>>(AdviceBridge) : null;
        if (green == null) { _sales = []; _message = "Waiting for NinjaPricer. Its green boxes decide what to sell."; _waiting = true; return; }
        if (_waiting) { _waiting = false; _message = ""; }
        (_kept, _outlookKnown) = SaleMath.Outlook(PayWith, Settings.LookAhead ? GameController.PluginBridge.GetMethod<Func<string, double>>(KeptBridge) : null);
        var sales = new List<Sale>();
        foreach (var (item, count) in _owned.Items)
        {
            int spare = Spare(item, count);
            if (spare <= 0 || (Currencies.Length == 1 && item == Currencies[0]) || Settings.NeverSell.Contains(item)) continue;
            if (green(item, spare).Split('|', 3) is { Length: 3 } g) sales.Add(new Sale(item, spare, Number(g[0]), Number(g[1]), g[2] + "."));
            else if (advice?.Invoke(item, spare).Split('|', 4) is { Length: 4 } a && a[0] == "Sell") sales.Add(new Sale(item, spare, Number(a[2]), 0, a[3]));
        }
        _sales = SaleMath.Order(sales.Where(sale => WorthSelling(sale.Worth)));
    }

    private Squares GreenSquares() => GameController.PluginBridge.GetMethod<Func<Squares>>(SquaresBridge)?.Invoke();

    private string Wanted => _window.Panel?.WantedItemType?.BaseName;

    // The same squares NinjaPricer draws, so what you see is what gets sold
    private void ListSquares()
    {
        // A different currency or tab is a fresh start, so old refusals and messages go
        var now = $"{Wanted}|{GameController.IngameState.IngameUi.StashElement?.IndexVisibleStash}";
        if (now != _refusedFor && _running == null) { _refused.Clear(); _refusedFor = now; _message = ""; }
        var squares = GreenSquares();
        _waiting = squares == null;
        _sales = SaleMath.Order((squares ?? []).GroupBy(s => s.Name)
            .Where(g => g.Key != Wanted && !Settings.NeverSell.Contains(g.Key))
            .Select(g => (Stack: g.First(), Count: g.Sum(s => s.Count), Value: g.Sum(s => s.Value)))
            .Select(g => (g.Stack, g.Value, g.Count, Spare: Spare(g.Stack.Name, g.Count)))
            .Where(g => g.Spare > 0)
            .Select(g => new Sale(g.Stack.Name, g.Spare, g.Value * g.Spare / g.Count, g.Stack.Lost, g.Stack.Why + "."))
            .Where(sale => WorthSelling(sale.Worth)));
    }

    // How many can be sold after leaving what you want to keep
    private int Spare(string item, int count) => count - Math.Max(Settings.KeepBack.Value, Settings.KeepAtLeast.GetValueOrDefault(item));

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private void Save(Dictionary<string, int> items)
    {
        bool same = items.Count == _owned.Items.Count && items.All(i => _owned.Items.GetValueOrDefault(i.Key) == i.Value);
        _owned = new OwnedRecord { SavedAt = DateTime.Now, Items = items };
        if (!same) File.WriteAllText(Path.Combine(ConfigDirectory, RecordFile), JsonConvert.SerializeObject(_owned, Formatting.Indented));
    }

    // What you've put up for sale has left your stash, so it comes off the record straight away
    private void TakeOffNewOrders()
    {
        foreach (var order in _window.Orders)
        {
            if (!_knownOrders.Add(order.PlayerOrderId) || !_ordersSeen || order.OfferedItemType?.BaseName is not { } item) continue;
            if (!_owned.Items.TryGetValue(item, out int count)) continue;
            var items = new Dictionary<string, int>(_owned.Items);
            if (count > order.OriginalOfferedItemStackSize) items[item] = count - order.OriginalOfferedItemStackSize; else items.Remove(item);
            Save(items);
            _message = $"Order placed for {item}.";
            if (_chosen == item) _chosen = null;
        }
        _ordersSeen = true;
    }

    private Sale Next => _sales.FirstOrDefault(s => s.Item == _chosen) ?? _sales.FirstOrDefault(s => !_skipped.Contains(s.Item) && !_refused.Contains(s.Item));

    private bool WorthSelling(double worth) => worth >= Smallest;

    // Day 0 means NinjaPricer doesn't know the day yet
    private double Smallest
    {
        get
        {
            int day = GameController.PluginBridge.GetMethod<Func<int>>(DayBridge)?.Invoke() ?? 0;
            return day == 0 || day > Settings.SmallestSaleAfterDay ? Settings.SmallestSale.Value : 0;
        }
    }

    // One click, one sale. This takes the green squares from the stash tab that's open, then from your other tabs.
    // A square that can't be sold for a fair price is passed over, so the click still ends in a sale if there's one to make
    private async SyncTask<bool> SellFromStash()
    {
        if (!await _tasks.WaitForRelease()) return false;
        if (_window.Picker != null && !await _tasks.CloseList()) return false;
        if (!_window.StashOpen)
        {
            if (!Settings.OpenStash) { Say("Open your stash first."); return false; }
            Say("Opening your stash. If the exchange closes, open it and click SELL ONE again.");
            if (!await _tasks.OpenStash()) return false;
        }
        if (Wanted == null)
        {
            if (!Settings.ChooseWant) { Say("Choose what you want in I WANT first."); return false; }
            if (!await _tasks.Want(Currencies.Length == 1 ? Currencies[0] : "Exalted Orb")) return false;
        }
        if (Wanted is not { } currency) return false;
        double each = InExalts(currency);
        if (each <= 0) { Say($"NinjaPricer has no price for {currency}, so I can't check the sale."); return false; }

        var seen = new HashSet<int>();
        bool right = true;
        string reason = "";
        while (true)
        {
            seen.Add(_window.TabIndex);
            await _hand.Until(() => GreenSquares() is { Count: > 0 }, SquaresTimeoutMs); // NinjaPricer needs a moment to price a tab
            if (_hand.Stopped) { Say("Stopped."); return false; }
            Refresh();
            while (Next is { } sale)
            {
                bool Accept(string _, int count) => SaleMath.Accept(sale, count * each, 0, new Limits(Settings.LowestPrice.Value / 100d, 0, false));
                if (!await _tasks.PickFromStash(sale.Item, () => Find(sale.Item)))
                {
                    if (!_hand.Stopped) Refuse(sale.Item);
                    return false; // never carry on clicking the stash after something unexpected
                }
                if (Wanted != currency) { Say("I Want changed, so I stopped."); return false; }
                reason = _tasks.WhyNot(sale.Count, Price, Accept);
                if (reason == null) return await _tasks.Fill(sale.Count, Price, Settings.PlaceOrder, Accept);
                LogMessage($"ExchangeHelper: passed over {sale.Item}: {reason}.");
                Refuse(sale.Item);
            }
            if (!Settings.NextTab || _waiting || seen.Count >= _window.TabCount) break;
            // To the right first, then back past the start for the tabs on the left
            bool turned = false;
            for (int i = 0; i < _window.TabCount && !turned; i++)
            {
                if (!await _tasks.TurnTab(right))
                {
                    if (_hand.Stopped) { Say("Stopped."); return false; }
                    if (!right) break;
                    right = false;
                    continue;
                }
                turned = !seen.Contains(_window.TabIndex);
            }
            if (!turned) break;
            _refused.Clear();
        }
        _refused.Clear(); // the next click looks at them again
        Say(_waiting ? "Waiting for NinjaPricer. Its green squares decide what to sell."
            : seen.Count > 1 ? $"Nothing left to sell in {seen.Count} tabs{(Smallest > 0 ? $" for {Smallest:0.#} ex or more" : "")}."
            : reason is { Length: > 0 } ? $"Nothing sold: {reason}."
            : "Nothing to sell in this tab.");
        return false;
    }

    private (RectangleF Where, int Count)? Find(string item)
    {
        var squares = GreenSquares()?.Where(s => s.Name == item).ToList();
        return squares is { Count: > 0 } ? (squares[0].Square.GetClientRect(), squares.Sum(s => s.Count)) : null;
    }

    private void Refuse(string item)
    {
        _refused.Add(item);
        if (_chosen == item) _chosen = null;
    }

    // Reads what you own first, so the list is right however much you've looted or used since last time
    private async SyncTask<bool> SellOne()
    {
        if (!await _tasks.OpenOwned()) return false;
        Save(_window.Owned());
        Refresh();
        if (Next is { } next)
        {
            if (await PickAndFill(next)) return true;
            if (_tasks.NotWorthIt) { _skipped.Add(next.Item); _chosen = null; }
            if (!_hand.Stopped) await _tasks.CloseList(); // the open list hides the buttons and the message
            return false;
        }
        var why = _waiting ? "Waiting for NinjaPricer. Its green boxes decide what to sell." : _sales.Count > 0 ? "You skipped everything on the list. Click SKIP to start again." : "Nothing to sell. Items you never sell or always keep are left alone, even with a green square.";
        await _tasks.CloseList();
        Say(why);
        return false;
    }

    private void Say(string text)
    {
        _message = text;
        LogMessage("ExchangeHelper: " + text);
    }

    private SyncTask<bool> FillAmounts()
    {
        var item = _window.Panel?.OfferedItemType?.BaseName;
        if (item == null) { _message = "Pick an item first."; return null; }
        int inTab = Settings.SellFromStash ? _window.InOpenTab(item) : 0;
        int owned = inTab > 0 ? inTab : _owned.Items.GetValueOrDefault(item), spare = Spare(item, owned);
        if (owned <= 0) { _message = $"I don't know how many {item} you own. Open the stash tab it's in."; return null; }
        if (spare <= 0) { _message = $"You're keeping all {owned} {item}. Change that at the bottom of the settings."; return null; }
        return _tasks.Fill(spare, Price);
    }

    private SyncTask<bool> Skip()
    {
        if (Next is not { } next) { _skipped.Clear(); _message = "Back to the top of the list."; return null; }
        _skipped.Add(next.Item);
        _chosen = null;
        _message = $"Skipped {next.Item}.";
        return null;
    }

    private string[] Currencies => Settings.GetPaidIn.Value == ExchangeHelperSettings.BestValue ? PayWith : [Settings.GetPaidIn.Value];

    private async SyncTask<bool> PickAndFill(Sale sale)
    {
        var limits = new Limits(Settings.LowestPrice.Value / 100d, Settings.SmallestGain.Value / 100d, Currencies.Length > 1 && _outlookKnown);
        double Kept(string currency) => _kept.GetValueOrDefault(currency, 1);
        bool Accept(string currency, int count) => SaleMath.Accept(sale, count * InExalts(currency), count * InExalts(currency) * Kept(currency), limits);
        var currencies = SaleMath.Rank(sale, Currencies.Where(c => c != sale.Item), InExalts, Kept, limits);
        return await _tasks.PickFirst(sale.Item, currencies, sale.Count, Price, Accept) && await _tasks.Fill(sale.Count, Price, Settings.PlaceOrder, Accept);
    }

    // 0 when NinjaPricer doesn't know
    private double InExalts(string currency)
    {
        if (currency == "Exalted Orb") return 1;
        var type = GameController.Files.BaseItemTypes.Contents.Values.FirstOrDefault(b => b.BaseName == currency);
        return type == null ? 0 : GameController.PluginBridge.GetMethod<Func<BaseItemType, double>>("NinjaPrice.GetBaseItemTypeValue")?.Invoke(type) ?? 0;
    }

    private PriceMode Price => Settings.WaitForBetterPrice ? PriceMode.BetterPrice : PriceMode.SellNow;

    private Button[] Buttons()
    {
        int ready = _window.Ready().Count;
        string price = Settings.WaitForBetterPrice ? "Matches the cheapest other seller." : "Uses a price that should sell straight away.";
        return
        [
            new("one", "SELL ONE", Settings.SellButtonSize, Settings.SellButtonColor, Settings.SellFromStash ? ["SELL ONE", "Sells one green square. Opens your stash and", "looks through your tabs when it has to.", Next is { } s ? $"Next: {s.Count} {s.Item}." : "Nothing to sell in this tab.", price, Settings.PlaceOrder ? "Then it places the order." : "Then you press PLACE ORDER yourself."] : ["SELL ONE", "Checks what you own, picks the best thing to sell", Next is { } n ? $"(looks like {n.Item}) and fills in the amounts." : "and fills in the amounts.", price, Currencies.Length > 1 ? "Gets you Divines, Chaos or Exalts, whichever is best." : $"Gets you {Currencies[0]}s.", Settings.PlaceOrder ? "Then it places the order." : "Then you press PLACE ORDER yourself."], Settings.SellFromStash ? SellFromStash : SellOne),
            new("two", "FILL", Settings.FillButtonSize, Settings.FillButtonColor, ["FILL AGAIN", "For an item you picked yourself, or to", "update the amounts for the latest price."], FillAmounts),
            new("collect", ready > 0 ? $"COLLECT {ready}" : "COLLECT", Settings.CollectButtonSize, Settings.CollectButtonColor, ["COLLECT", "Takes the items from every finished order,", "one after the other.", ready > 0 ? $"{ready} ready." : "Nothing is ready yet."], () => _tasks.CollectAll()),
            new("skip", "SKIP", Settings.SkipButtonSize, Settings.SkipButtonColor, ["SKIP", "Leaves this item and goes to the next one."], Skip)
        ];
    }

    // A row along the bottom of the exchange window. On the window and not beside it, because the game gets these clicks
    // too: a click on the open ground makes you walk off, which closes the exchange.
    private RectangleF[] Spots(Button[] buttons, RectangleF panel)
    {
        using var _ = TextSize.Use(Graphics, Settings.ButtonNameSize);
        var names = buttons.Select(b => Graphics.MeasureText(b.Name)).ToArray();
        float x = panel.Left + Pad * 2 + Settings.MoveX, bottom = panel.Bottom - Pad - names.Max(n => n.Y) - 4 + Settings.MoveY;
        var spots = new RectangleF[buttons.Length];
        for (int i = 0; i < buttons.Length; i++)
        {
            float column = Math.Max(buttons[i].Size, names[i].X); // room for the name underneath
            spots[i] = new RectangleF(x + (column - buttons[i].Size) / 2, bottom - buttons[i].Size, buttons[i].Size, buttons[i].Size);
            x += column + Gap * 2;
        }
        return spots;
    }

    private void Draw()
    {
        var cursor = System.Windows.Forms.Cursor.Position;
        var mouse = new Vector2(cursor.X, cursor.Y) - GameController.Window.GetWindowRectangleTimeCache.TopLeft;
        bool down = System.Windows.Forms.Control.MouseButtons == System.Windows.Forms.MouseButtons.Left;
        bool pressed = down && !_wasDown && _running == null;
        bool clicked = pressed && GameController.Window.IsForeground() && !(Settings.IgnoreCoveredClicks && ImGui.GetIO().WantCaptureMouse);
        _wasDown = down;

        var panel = _window.Panel.GetClientRect();
        var buttons = Buttons();
        var spots = Spots(buttons, panel);
        float right = spots.Max(s => s.Right);
        using (TextSize.Use(Graphics, Settings.ButtonNameSize))
            for (int i = 0; i < buttons.Length; i++)
            {
                Graphics.DrawImage(IconName(buttons[i].Icon), spots[i], buttons[i].Color);
                var size = Graphics.MeasureText(buttons[i].Name);
                var at = new Vector2(spots[i].Center.X - size.X / 2, spots.Max(s => s.Bottom) + 4);
                right = Math.Max(right, at.X + size.X);
                Graphics.DrawBox(new RectangleF(at.X - 3, at.Y, size.X + 6, size.Y), Settings.Background);
                Graphics.DrawText(buttons[i].Name, at, buttons[i].Color);
            }

        DrawNotes(new Vector2(right + Pad * 2, panel.Bottom - Pad + Settings.MoveY), mouse, clicked);

        for (int i = 0; i < buttons.Length; i++)
        {
            if (!spots[i].Contains(mouse)) continue;
            if (Settings.ShowTips && _running == null) DrawTip(spots[i].Center.X, spots[i].Top, buttons[i].Color, buttons[i].Tip, above: true);
            if (pressed) LogMessage($"ExchangeHelper: {buttons[i].Name} pressed{(clicked ? "" : ", but another window is in front")}.");
            if (clicked) { _message = "Working. Hold right click to stop."; _running = buttons[i].Run(); if (_running == null && _message.StartsWith("Working")) _message = ""; }
        }
    }

    // The message and the list, to the right of the buttons and built upwards. The list only uses the space your orders leave free
    private void DrawNotes(Vector2 corner, Vector2 mouse, bool clicked)
    {
        float messageTop = corner.Y - BoxHeight(Settings.MessageSize, 1);
        DrawLines(new Vector2(corner.X, messageTop), Settings.MessageSize, [(Message(), Settings.SellNowColor)], mouse, false, out _);

        float free = messageTop - Gap - _window.OrdersBottom;
        int fits = Settings.Rows.Value;
        while (fits > 0 && BoxHeight(Settings.ListSize, fits) > free) fits--;
        var rows = _sales.Take(fits).ToList();
        if (rows.Count == 0) return;
        var lines = rows.Select(s => ($"{(s == Next ? "> " : "  ")}{s.Count} {s.Item}  {s.Worth:0.#} ex{(s.Green ? $", likely -{s.Loss:P0} in a week" : "")}{(_skipped.Contains(s.Item) && s.Item != _chosen ? "  skipped" : "")}", s.Green ? Settings.SellNowColor : Settings.TextColor)).ToList();
        DrawLines(new Vector2(corner.X, messageTop - Gap - BoxHeight(Settings.ListSize, rows.Count)), Settings.ListSize, lines, mouse, true, out int hovered);
        if (hovered < 0) return;
        var sale = rows[hovered];
        if (clicked) { _chosen = sale.Item; _skipped.Remove(sale.Item); _refused.Remove(sale.Item); _message = $"{sale.Item} is next. Click SELL ONE."; }
        DrawTip(mouse.X, mouse.Y, Settings.TextColor, [sale.Item, sale.Why, "Click to sell this one next."], above: true);
    }

    private float BoxHeight(RangeNode<float> pixels, int lines)
    {
        using var _ = TextSize.Use(Graphics, pixels);
        return (Graphics.MeasureText("Ay").Y + 4) * lines + Pad;
    }

    private string Message() =>
        _message != "" ? _message
        : Settings.SellFromStash && _waiting ? "Waiting for NinjaPricer. Its green squares decide what to sell."
        : Settings.SellFromStash && Wanted == null ? Settings.ChooseWant ? "Click SELL ONE to start." : "Choose I WANT first, then click SELL ONE."
        : !Settings.SellFromStash && _owned.Items.Count == 0 ? "Click SELL ONE to start."
        : Next is { } next ? $"Next: {next.Count} {next.Item}, about {next.Worth:0.#} ex" : Settings.SellFromStash ? "No green squares to sell in this tab." : "Nothing with a green square to sell.";

    // Returns the bottom of the box. hovered is the line under the mouse, or -1
    private float DrawLines(Vector2 at, RangeNode<float> pixels, List<(string Text, ColorNode Color)> lines, Vector2 mouse, bool highlight, out int hovered)
    {
        hovered = -1;
        using var _ = TextSize.Use(Graphics, pixels);
        var sizes = lines.Select(l => Graphics.MeasureText(l.Text)).ToList();
        float line = sizes.Max(s => s.Y) + 4, width = sizes.Max(s => s.X) + Pad * 2, height = line * lines.Count + Pad;
        Graphics.DrawBox(new RectangleF(at.X, at.Y, width, height), Settings.Background);
        for (int i = 0; i < lines.Count; i++)
        {
            var row = new RectangleF(at.X, at.Y + Pad / 2 + i * line, width, line);
            if (highlight && row.Contains(mouse)) { hovered = i; Graphics.DrawFrame(row, Color.White, 1); }
            Graphics.DrawText(lines[i].Text, new Vector2(row.X + Pad, row.Y + 2), lines[i].Color);
        }
        return at.Y + height;
    }

    private void DrawTip(float centre, float top, Color color, string[] lines, bool above = false)
    {
        using var _ = TextSize.Use(Graphics, Settings.TipSize);
        var sizes = lines.Select(l => Graphics.MeasureText(l)).ToList();
        float line = sizes.Max(s => s.Y) + 2, width = sizes.Max(s => s.X) + Pad * 2, height = line * lines.Length + Pad * 2;
        var window = GameController.Window.GetWindowRectangleTimeCache;
        float x = Math.Clamp(centre - width / 2, 0f, Math.Max(0f, window.Width - width)), y = Math.Clamp(above ? top - height - Gap * 2 : top + Gap * 3, 0f, Math.Max(0f, window.Height - height));
        var box = new RectangleF(x, y, width, height);
        Graphics.DrawBox(box, Settings.Background);
        Graphics.DrawFrame(box, color, 2);
        for (int i = 0; i < lines.Length; i++) Graphics.DrawText(lines[i], new Vector2(x + Pad, y + Pad + i * line), i == 0 ? color : Settings.TextColor);
    }

    public override void DrawSettings()
    {
        base.DrawSettings();
        ImGui.Separator();
        ImGui.Text("Never sell these:");
        foreach (var item in Settings.NeverSell.ToList())
        {
            if (ImGui.Button($"Remove##{item}")) Settings.NeverSell.Remove(item);
            ImGui.SameLine();
            ImGui.Text(item);
        }
        if (ImGui.BeginCombo("Add an item you own", _adding))
        {
            foreach (var item in _owned.Items.Keys.Except(Settings.NeverSell).Order())
                if (ImGui.Selectable(item)) Settings.NeverSell.Add(item);
            ImGui.EndCombo();
        }
        ImGui.Separator();
        ImGui.Text("Always keep at least this many:");
        foreach (var (item, least) in Settings.KeepAtLeast.ToList())
        {
            if (ImGui.Button($"Remove##keep{item}")) { Settings.KeepAtLeast.Remove(item); continue; }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 8);
            int keep = least;
            if (ImGui.InputInt($"{item}##keepcount", ref keep)) Settings.KeepAtLeast[item] = Math.Max(0, keep);
        }
        if (ImGui.BeginCombo("Add a minimum for an item you own", _adding))
        {
            foreach (var item in _owned.Items.Keys.Except(Settings.KeepAtLeast.Keys).Order())
                if (ImGui.Selectable(item)) Settings.KeepAtLeast[item] = _owned.Items[item];
            ImGui.EndCombo();
        }
    }
}
