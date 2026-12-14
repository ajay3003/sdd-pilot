resource "azurerm_resource_group" "shop" {
  name     = "rg-shop-${var.environment}"
  location = "norwayeast"
}

resource "azurerm_servicebus_namespace" "bus" {
  name                = "sb-shop-${var.environment}"
  location            = azurerm_resource_group.shop.location
  resource_group_name = azurerm_resource_group.shop.name
  sku                 = "Standard"
}

resource "azurerm_servicebus_topic" "order_events" {
  name         = "order-events"
  namespace_id = azurerm_servicebus_namespace.bus.id
}

resource "azurerm_servicebus_subscription" "order_audit" {
  name               = "order-audit"
  topic_id           = azurerm_servicebus_topic.order_events.id
  max_delivery_count = 3
}

resource "azurerm_servicebus_queue" "payments" {
  name         = "payments"
  namespace_id = azurerm_servicebus_namespace.bus.id
}

resource "azurerm_servicebus_queue" "invoices" {
  name         = "invoices"
  namespace_id = azurerm_servicebus_namespace.bus.id
}

resource "azurerm_servicebus_queue" "billing_commands" {
  name         = "billing-commands"
  namespace_id = azurerm_servicebus_namespace.bus.id
}

# Declared, used by no service in the source.
resource "azurerm_servicebus_queue" "legacy_export" {
  name         = "legacy-export"
  namespace_id = azurerm_servicebus_namespace.bus.id
}
