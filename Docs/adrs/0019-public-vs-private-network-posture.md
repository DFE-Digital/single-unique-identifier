# ADR-0019: Exposure Model for National APIs (Public vs Private)

Date: 2026-02-05  
Author: Simon Parsons  
Decision owners: SUI Service Team  
Category: Security and network architecture

## Status

Superseded

> **Superseded**
>
> This uncompleted `MATCH` / `FIND` placeholder was overtaken by the network posture implemented in `terraform/`: backend Azure Function Apps (`public_network_access_enabled = false`, default-deny IP rules), Container Apps Environments (`internal_load_balancer_enabled = true`), Storage Accounts, Key Vaults, and Azure Monitor run inside a private VNet with Private Endpoints, while external vendor API ingress is routed through DfE's FaUAPI gateway via Azure Private Link. See [AutomatedFaUAPI.md](../Design/FaUAPI/AutomatedFaUAPI.md).

---

## Overview

This ADR examines whether national discovery services should be exposed via the
public internet, private networking, or a hybrid model.

It frames the trade-offs between accessibility, onboarding friction, security
posture, and operational complexity, and how these choices affect searchers,
custodians, and administrative users.

This ADR is a placeholder for further analysis and does not yet record a decision.
