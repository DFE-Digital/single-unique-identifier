# ADR-0018: API Edge Pattern for National Services (API Gateway / APIM)

Date: 2026-02-05  
Author: Simon Parsons  
Decision owners: SUI Service Team  
Category: Platform architecture

## Status

Superseded

> **Superseded**
>
> This uncompleted `MATCH` / `FIND` placeholder was overtaken by the Alpha edge implementation: **Get an Identifier** is exposed through DfE's **Find and Use an API (FaUAPI)** platform (backed by Azure API Management), which handles subscription management, routing, and edge policies over Private Link to the backend Azure Function App. See [AutomatedFaUAPI.md](../Design/FaUAPI/AutomatedFaUAPI.md) and [AsBuilt.md](../Design/GetAnIdentifier/AsBuilt.md).

---

## Overview

This ADR considers how the national discovery APIs should be exposed and protected
at the platform edge.

It explores the role of an API gateway or management layer (such as Azure API
Management) in enforcing authentication, rate limiting, observability, versioning,
and developer experience across MATCH, FIND, and related services.

No decision is yet recorded. This document exists to scope the problem space and
identify the architectural implications of different edge patterns.
