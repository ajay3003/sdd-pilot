# A layer only production uses: hidden by BirkNext.
resource "azurerm_key_vault" "edge" {
  name = "kv-shop-edge"
}
