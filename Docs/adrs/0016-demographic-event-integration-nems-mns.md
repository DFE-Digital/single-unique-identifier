# ADR-0016: Demographic Event Integration for Identifier Lifecycle Triggers (NEMS / MNS)

Date: 2026-02-05  
Author: Simon Parsons  
Decision owners: SUI Service Team  
Category: Systems integration

## Status

Superseded by [ADR-0023](./0023-nhs-mns-integration.md)

> **Superseded**
>
> This early Discovery placeholder was superseded by [ADR-0023](./0023-nhs-mns-integration.md) (selecting NHS MNS delivered over MESH), environment-wide `pds-record-change-2` subscription provisioning in `scripts/mns_subscribe/subscribe.cs`, and the `Apps/NotificationService` implementation.

---

## Overview

This ADR captures the emerging approach for integrating the national discovery service
with NHS demographic event notification services, including NEMS and the Multicast
Notification Service (MNS).

Its purpose is to frame how authoritative demographic change events (for example NHS
number changes, record merges or splits) may trigger lifecycle actions for issued
identifiers, including refresh, invalidation, or reissuance tasks.

This document is intentionally incomplete and exists to reserve architectural space
for this decision and to capture context while discovery work continues.
