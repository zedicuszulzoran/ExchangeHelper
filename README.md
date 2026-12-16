# ExchangeHelper

Buttons beside the currency exchange for ExileCore2 (Path of Exile 2). One click does one task, and you place every order yourself.

- **SELL ONE** picks the next item with a green "sell now" box in NinjaPricer, compares live offers in Exalted and Chaos Orbs, and fills in the better one.
- **FILL** updates the amounts for an item you picked yourself.
- **COLLECT** takes the items from one finished order.
- **SKIP** goes to the next item.

Hold right click to stop. The plugin never presses Place Order.

## Install

1. Put this folder in `Plugins/Source` and start ExileCore2.
2. It needs a NinjaPricer with `NinjaPrice.GetSellNow`: https://github.com/zedicuszulzoran/NinjaPricer
3. Open the exchange and click **SELL ONE**. It reads what you own from the I Have list first.
