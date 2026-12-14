# Synthetic Terraform for the Infrastructure Review journey (BirkNext), added on top of journey-data/infrastructure-workspace/terraform.
# Not a real project: «shop», example.test hosts. An API app with HTTPS only, an old TLS minimum and a health probe; Key Vault access
# for the web app; a sensitive variable whose QA value is written in qa.tfvars (a synthetic secret the page must never show).
variable "sku" {
  type    = string
  default = "B1"
}

variable "db_admin_password" {
  type      = string
  sensitive = true
}

resource "azurerm_linux_web_app" "api" {
  name       = "app-shop-api-${var.environment}"
  https_only = true
  site_config {
    minimum_tls_version = "1.0"
    health_check_path   = "/health"
  }
}

resource "azurerm_role_assignment" "kv_reader" {
  scope                = azurerm_key_vault.kv.id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_linux_web_app.web.identity[0].principal_id
}
