# Only production uses this queue: BirkNext must never show it.
resource "azurerm_servicebus_queue" "reconcile" {
  name         = "reconcile-prod"
  namespace_id = "sb-shop-prod"
}
