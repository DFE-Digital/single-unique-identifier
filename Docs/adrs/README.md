# SUI Architecture Decision Records

Architectural decisions in the Single Unique Identifier (SUI) programme are captured using Architecture Decision Records (ADRs).

## Summary of ADRs

| ADR | Title | Date | Status |
| --- | --- | --- | --- |
| [ADR-0001](./0001-build-central-locator-and-la-generator.md) | Build a central locator service and generate single-view data sets in local authorities | 2025-08-15 | Superseded |
| [ADR-0002](./0002-create-new-component-for-central-matching-service.md) | Create a new component to implement a centralised NHS number matching service | 2025-08-26 | **Accepted** |
| [ADR-0003](./0003-testing-reqnroll-playwright.md) | Use ReqNRoll and Playwright to write and implement system tests | 2025-08-27 | Superseded |
| [ADR-0004](./0004-adopt-clean-architecture-find.md) | Adopt Clean Architecture for Find | 2025-09-04 | **Accepted** |
| [ADR-0005](./0005-mocking-tool.md) | Mocking Tool | 2025-09-04 | Rejected / Superseded |
| [ADR-0006](./0006-compiled-dsa-policy-and-policy-enforcement-at-find-and-fetch-boundaries.md) | Compiled DSA Policy and Policy Enforcement at FIND and FETCH Boundaries | 2025-11-11 | Superseded |
| [ADR-0007](./0007-custodian-scoped-identifiers-to-hide-the-underlying-nhs-number.md) | Custodian-Scoped Identifiers to Hide the Underlying NHS Number | 2025-12-08 | Rejected / Superseded |
| [ADR-0008](./0008-deterministic-cryptographic-scheme-and-key-management-for-sui-identifiers.md) | Deterministic Cryptographic Scheme and Key Management for SUI Identifiers | 2025-12-08 | Rejected / Superseded |
| [ADR-0009](./0009-lifecycle-expiry-and-invalidation-of-issued-sui-identifiers.md) | Lifecycle, Expiry and Invalidation of Issued SUI Identifiers | 2025-12-11 | Superseded |
| [ADR-0010](./0010-discovery-and-identifier-sharing-options-for-find.md) | Discovery and Identifier-Sharing Options for FIND | 2025-12-12 | Superseded |
| [ADR-0011](./0011-central-custodian-knowledge-register-for-identity-and-discovery.md) | Central Custodian Knowledge Register for Identity and Discovery | 2026-01-26 | Superseded |
| [ADR-0012](./0012-use-of-nhs-number-as-the-single-unique-identifier.md) | Use of NHS Number as the Single Unique Identifier | 2026-01-26 | **Accepted** |
| [ADR-0013](./0013-authentication-and-trust-boundaries-for-sui-apis.md) | Authentication and Trust Boundaries for SUI APIs | 2026-01 | Superseded |
| [ADR-0014](./0014-asynchronous-pull-based-discovery-for-find.md) | Asynchronous Pull-Based Discovery for FIND | 2026-01-29 | Superseded |
| [ADR-0015](./0015-lifecycle-management-of-shared-sui-identifiers.md) | Lifecycle Management of Shared SUI Identifiers | 2026-02 | Superseded |
| [ADR-0016](./0016-demographic-event-integration-nems-mns.md) | Demographic Event Integration for Identifier Lifecycle Triggers (NEMS / MNS) | 2026-02-05 | Superseded |
| [ADR-0017](./0017-webhook-notifications-optional-optimisation.md) | Optional Webhook Notifications for Task Availability | 2026-02-05 | Superseded |
| [ADR-0018](./0018-api-edge-pattern-apim.md) | API Edge Pattern for National Services (API Gateway / APIM) | 2026-02-05 | Superseded |
| [ADR-0019](./0019-public-vs-private-network-posture.md) | Exposure Model for National APIs (Public vs Private) | 2026-02-05 | Superseded |
| [ADR-0020](./0020-high-performance-polling-for-poll-based-discovery.md) | High-Performance Polling for Pull-Based Discovery | 2026-02-17 | Superseded |
| [ADR-0021](./0021-job-broker-and-lease-state.md) | Job Broker and Lease State | 2026-02-17 | Superseded |
| [ADR-0022](./0022-correlation-and-trace-context-across-search-lease-and-results.md) | Correlation and Trace Continuity Across Distributed Search and Polling | 2026-02-17 | Superseded |
| [ADR-0023](./0023-nhs-mns-integration.md) | MNS Integration | 2026-08-25 | **Accepted** |
| [ADR-0024](./0024-mns-duplicate-avoidance.md) | Avoiding Duplicate MNS Subscriptions | 2026-09-14 | Superseded |

---

## Adding or updating an ADR

1. Copy [ADR-TEMPLATE.md](./ADR-TEMPLATE.md) to a new file in this directory named `XXXX-short-kebab-title.md` using the next sequential four-digit number.
2. Set the heading (`# ADR-XXXX: Title`), `Date` (`YYYY-MM-DD`), `Author`, `Category`, and `Status`.
3. If the new ADR amends or supersedes an earlier decision, update the earlier ADR's `Status` section to link forward to the new ADR rather than deleting the historical record.
4. Add a row to the [Summary of ADRs](#summary-of-adrs) table above.
