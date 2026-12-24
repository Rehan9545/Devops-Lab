terraform {
  required_version = ">= 1.9"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.0"
    }
  }
}

provider "azurerm" {
  features {}

  # Fresh subscriptions have almost nothing registered, and letting the
  # provider bulk-register everything times out. Register explicitly instead.
  resource_provider_registrations = "none"
}

resource "azurerm_resource_group" "lab" {
  name     = "rg-tf-hello"
  location = "centralindia"

  tags = {
    environment = "lab"
    managed_by  = "terraform"
  }
}

output "resource_group_id" {
  value = azurerm_resource_group.lab.id
}
