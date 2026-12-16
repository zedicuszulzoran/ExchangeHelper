# ExchangeHelper

Buttons beside the currency exchange for ExileCore2 (Path of Exile 2). One click does one task, and sells one item at most.

- **SELL ONE** sells the next item with a green "sell now" box in NinjaPricer, for Divine, Chaos or Exalted Orbs, whichever should be worth the most soon. It skips a sale when the price is bad or keeping the item should be better.
- **FILL** updates the amounts for an item you picked yourself. You place that order.
- **COLLECT** takes the items from one finished order.
- **SKIP** goes to the next item.

At the bottom of the settings you can list items to never sell, and set how many of each item to always keep.

Hold right click to stop. Turn off **Press Place Order** in the settings if you want to press it yourself.

## Install

1. Put this folder in `Plugins/Source` and start ExileCore2.
2. It needs a NinjaPricer with `NinjaPrice.GetSellNow` and `NinjaPrice.GetShareKept`: https://github.com/zedicuszulzoran/NinjaPricer
3. Open the exchange and click **SELL ONE**. It reads what you own from the I Have list first.
