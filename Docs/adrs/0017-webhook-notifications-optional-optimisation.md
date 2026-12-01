# ADR-0017: Optional Webhook Notifications for Task Availability

Date: 2026-02-05  
Author: Simon Parsons  
Decision owners: SUI Service Team  
Category: Distributed discovery architecture

## Status

Superseded

> **Superseded**
>
> Pull-based custodian task polling ([ADR-0014](./0014-asynchronous-pull-based-discovery-for-find.md)) was removed (`SUI-1860`). Rather than acting as an optional wake-up signal on top of custodian polling, HMAC-SHA256 signed supplier webhooks are now the primary lifecycle notification delivery mechanism in `Apps/NotificationService`; see [EndToEndFlow.md](../Design/NotificationService/EndToEndFlow.md) and the [supplier lifecycle webhook contract](../Design/Notifications-Webhooks/SupplierLifecycle/V1/Index.md).

---

## Overview

This ADR explores the potential introduction of webhook-based notifications as an
optional enhancement to the pull-based polling model used for distributed discovery
and lifecycle tasks.

The ADR makes clear that polling remains the canonical and mandatory integration
mechanism, and that webhooks, if introduced, act only as best-effort signals to
improve responsiveness.

This document does not yet propose a final design and will be developed alongside
decisions on custodian administration, authentication, and portal capabilities.
