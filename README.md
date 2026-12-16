# ExchangeHelper

Buttons beside the currency exchange for ExileCore2 (Path of Exile 2). One click does one task, and sells one item at most.

- **SELL ONE** sells the next item with a green "sell now" box in NinjaPricer, for the currency in I Want. It opens your stash when it's closed, and goes on to the next tab when there's nothing to sell. It skips a sale when the price is bad.
- After the second day of a league it also skips anything worth less than 3 Exalted Orbs. Both numbers can be changed.
- **FILL** updates the amounts for an item you picked yourself. You place that order.
- **COLLECT** takes the items from every finished order, one after the other.
- **SKIP** goes to the next item.

At the bottom of the settings you can list items to never sell, and set how many of each item to always keep.

Hold right click to stop. Turn off **Press Place Order** in the settings if you want to press it yourself.

## Install

1. Put this folder in `Plugins/Source` and start ExileCore2.
2. It needs a NinjaPricer with `NinjaPrice.GetStashSquares`, `NinjaPrice.GetSellNow` and `NinjaPrice.GetShareKept`: https://github.com/zedicuszulzoran/NinjaPricer
3. Open the exchange and click **SELL ONE**. Choose I Want first if you don't want Exalted Orbs.
4. Your stash has to be in view and not behind the exchange window, or you need to open it yourself.
