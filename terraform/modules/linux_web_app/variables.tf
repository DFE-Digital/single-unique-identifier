variable "name" {
  description = "Name of the Linux web app."
  type        = string
}

variable "resource_group_name" {
  description = "Resource group name to deploy the web app into."
  type        = string
}

variable "location" {
  description = "Azure location for the web app."
  type        = string
}

variable "service_plan_id" {
  description = "ID of the App Service plan for the web app."
  type        = string
}

variable "https_only" {
  description = "Whether the web app enforces HTTPS-only."
  type        = bool
  default     = true
}

variable "client_certificate_enabled" {
  description = "Whether the web app should require client certificates."
  type        = bool
  default     = false
}

variable "client_certificate_mode" {
  description = "Optional client certificate mode for the web app."
  type        = string
  default     = null

  validation {
    condition     = var.client_certificate_mode == null || contains(["Required", "Optional", "OptionalInteractiveUser"], var.client_certificate_mode)
    error_message = "client_certificate_mode must be null, Required, Optional, or OptionalInteractiveUser."
  }
}

variable "enable_system_assigned_identity" {
  description = "Whether to enable a system-assigned managed identity."
  type        = bool
  default     = true
}

variable "ftps_state" {
  description = "FTPS state for the web app."
  type        = string
  default     = "Disabled"
}

variable "dotnet_version" {
  description = "Dotnet version for the application stack. Set null to omit."
  type        = string
  default     = "10.0"
}

variable "environment_tag" {
  description = "Environment tag value (e.g. Dev/Test/Prod). Used for tags and default app settings when set."
  type        = string
  default     = null
}

variable "product" {
  description = "Product tag value."
  type        = string
  default     = null
}

variable "service_offering" {
  description = "Service Offering tag value."
  type        = string
  default     = null
}

variable "tags" {
  description = "Additional tags to apply to the web app."
  type        = map(string)
  default     = {}
}

variable "app_settings" {
  description = "Additional app settings to apply to the web app."
  type        = map(string)
  default     = {}
}

variable "health_check_path" {
  description = "The URI path to the endpoint to use for health checks. Should return 200 OK if the API is up and healthy."
  type        = string
  default     = "/api/health"
}

variable "http2_enabled" {
  description = "Whether to enable HTTP/2 for the web app."
  type        = bool
  default     = true
}

variable "auth_settings_v2" {
  description = "Optional auth_settings_v2 configuration for the web app."
  type        = any
  default     = null
}

variable "application_insights_connection_string" {
  description = "Optional. Specifies the connection string that the function app should use to connect to Application Insights for telemetry and logging."
  type        = string
  default     = null
}

variable "virtual_network_subnet_id" {
  description = "Optional subnet ID for regional VNet integration (must be delegated to Microsoft.Web/serverFarms)."
  type        = string
  default     = null
}

variable "vnet_route_all_enabled" {
  description = "Whether all outbound traffic from the web app (including Key Vault references) is routed through the integrated VNet."
  type        = bool
  default     = false
}
