using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ExileCore2;
using ExileCore2.PoEMemory;

namespace ExchangeHelper;

/// <summary>Writes the layout of the exchange window to a text file, so the buttons can be matched to it after a game update. It only reads.</summary>
public class LayoutProbe(GameController game, string folder)
{
    private const int MaxDepth = 9, MaxLines = 4000;
    private readonly HashSet<string> _done = [];
    private DateTime _nextTry;

    public void Tick()
    {
        var panel = game.IngameState.IngameUi.CurrencyExchangePanel;
        if (panel is not { IsVisible: true } || DateTime.Now < _nextTry) return;
        _nextTry = DateTime.Now.AddSeconds(1);
        var picker = panel.CurrencyPicker;
        string view = picker is not { IsVisible: true } ? "panel" : picker.IsPickingWantedCurrency ? "want" : "have";
        string key = view + (view == "panel" ? $"_{panel.OfferedItemType?.BaseName}_{panel.WantedItemType?.BaseName}_{panel.OrderElements?.Count}" : "");
        if (_done.Count > 12 || !_done.Add(key)) return;

        var text = new StringBuilder($"{DateTime.Now:HH:mm:ss} {key}\n");
        var orders = game.IngameState.ServerData.PlacedCurrencyExchangeOrders;
        foreach (var o in orders ?? []) text.AppendLine($"ORDER {o.OfferedItemType?.BaseName} {o.OfferedItemStackSize}/{o.OriginalOfferedItemStackSize} -> {o.WantedItemType?.BaseName} {o.WantedItemStackSize} done={o.IsCompleted} cancelled={o.IsCanceled}");
        foreach (var e in panel.OrderElements ?? []) text.AppendLine($"ORDERELEMENT {Rect(e)}");
        text.AppendLine($"RATE get={panel.MarketRateGet} give={panel.MarketRateGive}");
        foreach (var s in panel.OfferedItemStock ?? []) text.AppendLine($"OFFERSTOCK {s}");
        foreach (var s in panel.WantedItemStock ?? []) text.AppendLine($"WANTSTOCK {s}");
        if (view != "panel") foreach (var o in picker.Options ?? []) text.AppendLine($"OPTION {o.ItemType?.BaseName} owned={o.Owned} vis={o.IsVisible} {Rect(o)}");
        int lines = 0;
        Walk(panel, "", 0, text, ref lines);
        File.WriteAllText(Path.Combine(folder, $"layout_{_done.Count:00}_{view}.txt"), text.ToString());
    }

    private static string Rect(Element e) { var r = e.GetClientRect(); return $"[{r.X:0},{r.Y:0} {r.Width:0}x{r.Height:0}]"; }

    private static void Walk(Element e, string path, int depth, StringBuilder text, ref int lines)
    {
        if (e == null || depth > MaxDepth || lines++ > MaxLines || !e.IsVisible) return;
        text.AppendLine($"{new string(' ', depth)}{path} {Rect(e)} n={e.ChildCount} tex={e.TextureName} \"{(e.Text ?? "").Replace('\n', '|')}\"");
        int i = 0;
        foreach (var c in e.Children) Walk(c, $"{path}.{i++}", depth + 1, text, ref lines);
    }
}
