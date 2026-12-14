resource "azurerm_resource_group" "main" {
  name     = "rg-shop-${var.environment}"
  location = "norwayeast"
}

resource "azurerm_linux_web_app" "web" {
  name                          = "app-shop-${var.environment}"
  resource_group_name           = azurerm_resource_group.main.name
  public_network_access_enabled = false
  identity {
    type = "SystemAssigned"
  }
  site_config {
    ip_restriction {
      name       = "office"
      ip_address = "203.0.113.10/32"
      action     = "Allow"
    }
    ip_restriction {
      name       = "vpn"
      ip_address = "198.51.100.0/24"
      action     = "Allow"
    }
  }
}

resource "azurerm_app_service_custom_hostname_binding" "web" {
  hostname         = "shop-${var.environment}.example.test"
  app_service_name = azurerm_linux_web_app.web.name
}

resource "azurerm_cdn_frontdoor_endpoint" "edge" {
  name = "fde-shop"
}

resource "azurerm_cdn_frontdoor_custom_domain" "edge" {
  name      = "cd-shop"
  host_name = azurerm_cdn_frontdoor_endpoint.edge.host_name
}

resource "azurerm_key_vault" "kv" {
  name = "kv-shop-${var.environment}"
}

resource "azurerm_key_vault_secret" "db" {
  name         = "db-password"
  value        = "SYNTHETIC_SECRET_never_shown"
  key_vault_id = azurerm_key_vault.kv.id
}

resource "azurerm_servicebus_namespace" "bus" {
  name = "sb-shop-${var.environment}"
}

resource "azurerm_role_assignment" "sender" {
  scope                = azurerm_servicebus_namespace.bus.id
  role_definition_name = "Azure Service Bus Data Sender"
  principal_id         = azurerm_linux_web_app.web.identity[0].principal_id
}

resource "azurerm_log_analytics_workspace" "shared" {
  name = "log-shop-shared"
}

# Ambiguous: «nonprod» may belong to production, so BirkNext hides it.
resource "azurerm_storage_account" "ambiguous" {
  name = "stshopnonprod"
}

locals {
  alerting = terraform.workspace == "tt02"
}
