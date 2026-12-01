# ADR-0010: Discovery and Identifier-Sharing Options for FIND

Date: 2025-12-12

Author: Simon Parsons

Category: Systems landscape

## Status

Superseded

Related to: [ADR-0007](./0007-custodian-scoped-identifiers-to-hide-the-underlying-nhs-number.md), [ADR-0008](./0008-deterministic-cryptographic-scheme-and-key-management-for-sui-identifiers.md), [ADR-0011](./0011-central-custodian-knowledge-register-for-identity-and-discovery.md), [ADR-0012](./0012-use-of-nhs-number-as-the-single-unique-identifier.md), [ADR-0014](./0014-asynchronous-pull-based-discovery-for-find.md)

> **Historical Discovery Reference**
>
> This record consolidates the three end-to-end discovery and identifier-sharing options explored during Discovery for `MATCH`, `FIND`, and `FETCH`:
>
> - **Option A** — Central linking table where custodians notify the service of records they hold using their own internal IDs.
> - **Option B** — Encrypted, custodian-scoped identifiers issued via the `MATCH` service ([ADR-0007](./0007-custodian-scoped-identifiers-to-hide-the-underlying-nhs-number.md), [ADR-0008](./0008-deterministic-cryptographic-scheme-and-key-management-for-sui-identifiers.md)).
> - **Option C** — SUI (NHS number) shared in the clear with distributed fan-out discovery.
>
> Subsequent Discovery decisions moved away from encrypted custodian-scoped identifiers in favour of using the NHS number in the clear ([ADR-0012](./0012-use-of-nhs-number-as-the-single-unique-identifier.md)), introduced a central custodian knowledge register ([ADR-0011](./0011-central-custodian-knowledge-register-for-identity-and-discovery.md)), and proposed asynchronous pull-based discovery ([ADR-0014](./0014-asynchronous-pull-based-discovery-for-find.md)). Note that current Alpha scope focuses on the narrower **Get an Identifier** and **Notification Service** capabilities rather than distributed `FIND` / `FETCH`.

## Context

To enable cross-organisational record discovery (`FIND`) and mediated retrieval (`FETCH`), the SUI programme evaluated three candidate operating models for how identities are resolved, stored by custodians, and queried across participating organisations:

| Option | Identifier Held by Custodians | Discovery Mechanism | Privacy / Operational Trade-off |
|---|---|---|---|
| **Option A: Central Link Table** | Custodian's own internal record ID only | Central index lookup (no fan-out during search) | Avoids sharing SUI and avoids search fan-out, but requires custodians to continuously notify all local record creations/updates centrally |
| **Option B: Encrypted Custodian-Scoped ID** | Custodian-specific encrypted token derived from SUI | Decrypt searcher token, re-encrypt per custodian, fan out queries | Prevents cross-domain correlation without centralising all record links, but introduces cryptographic and operational friction |
| **Option C: SUI in the Clear** | Raw SUI (NHS number) | Fan out queries using SUI directly | Simplest integration and local matching semantics, relying on governance, authentication, and policy controls rather than encryption |

## Decision

Option B was initially explored alongside [ADR-0007](./0007-custodian-scoped-identifiers-to-hide-the-underlying-nhs-number.md) and [ADR-0008](./0008-deterministic-cryptographic-scheme-and-key-management-for-sui-identifiers.md), before operational reassessment led to selecting NHS number in the clear ([ADR-0012](./0012-use-of-nhs-number-as-the-single-unique-identifier.md), aligned with Option C's identity model) combined with a central custodian knowledge register ([ADR-0011](./0011-central-custodian-knowledge-register-for-identity-and-discovery.md)) and asynchronous pull-based discovery ([ADR-0014](./0014-asynchronous-pull-based-discovery-for-find.md)).

The detailed designs and sequence flows for all three options are preserved below for architectural context.

---

## Option A — Custodians Notify the Service of the Records They Hold (Central Link Table)

Option A provides a clear and simple approach in which custodians *tell* the SUI National Service about the records they hold, and the central service maintains a link table that records these associations.
This allows the `FIND` service to determine which organisations hold records for a person **without needing to fan out queries** during a search, because the central service already knows who has notified data for that SUI.

### Enrolment

Organisations enrol with the SUI National Service, registering their endpoints and organisational details.
No encryption keys are required under this model.

### Notifying the Existence of Records

Whenever a custodian creates or updates a record in their own system, they submit:

- A demographic record
- Their internal record identifier
- The type of record they hold

The `NOTIFY` service resolves the demographic information via the Authoritative Source (PDS).
If the demographic successfully resolves to an SUI (e.g., NHS number), a row is added to the central link table.

### Structure of the Link Table

Each row in the link table associates a custodian's internal record with the SUI that person belongs to:

| Organisation Id | Record Type | Record Id | SUI |
|---|---|---|---|
| A | Social Care | XYZ123 | 0129384756 |
| B | Crime | 123123 | 0129384756 |
| C | Housing | ABCDEF | 0129384756 |

Over time, this produces a complete picture of which organisations hold information about a given person.

### Searching for Records

Searchers can initiate a search in two ways:

1. **Search Using Demographic Data**: The `FIND` service uses the demographic record to obtain an SUI from PDS. Once the SUI is determined, the central link table is queried to locate all custodians who have previously notified data for that SUI.
2. **Search Using an Internal Record ID**: If the searcher already holds an internal record identifier for one of their own records, `FIND` can use that identifier to look up the SUI directly from the link table. This avoids the need for a demographic lookup.

### Manifest Generation and Retrieval

Once the SUI is known and the link table has been queried:

1. `FIND` identifies all custodians who hold relevant records.
2. Data Sharing Agreement (DSA) rules are applied to filter any records the searcher is not permitted to discover.
3. A manifest is generated, showing the allowed record types and custodian endpoints.
4. `FETCH` URLs are created to allow the searcher to retrieve record content securely.

Record retrieval through `FETCH` works in the same way as Option B: `FIND` mediates access to each custodian, applies policy-based filtering, and returns only the permitted content.

```mermaid
%%{init: {
  "theme": "default",
  "themeVariables": {
    "background": "#ffffff",
    "textColor": "#000000"
  }
}}%%
sequenceDiagram
    autonumber

    participant Org as Organisation (Searcher/Custodian)

    box rgba(240,240,240,0.5) "SUI National Service"
        participant SUI as SUI Onboarding
        participant Notify as NOTIFY service
        participant Find as FIND service
        participant Fetch as FETCH service
        participant Index as Link table / SUI index
    end

    participant Auth as Authoritative source (PDS)
    participant C1 as Custodian A
    participant C2 as Custodian B

    %% ONBOARDING – ORG REGISTRATION

    rect rgba(230,240,255,0.5)
    Note over Org,SUI: Onboard organisation with SUI National Service

    Org->>SUI: Register organisation, roles and endpoints
    SUI-->>Org: Registration confirmed
    SUI->>SUI: Store org profile and unique org identifier
    end

    %% ENROLMENT – NOTIFY RECORD EXISTENCE

    rect rgba(235,255,235,0.5)
    Note over Org,Notify: Notify existence of records via SUI National Service
    Note over Notify,Index: Link table row = { org id, internal record id, record type, SUI }

    loop For each eligible local record
        Org->>Notify: Notify record (demographics, record type, internal record id)
        Notify->>Auth: Lookup SUI for person
        Auth-->>Notify: SUI found or not found

        alt SUI found
            Notify->>Index: Upsert mapping (org id, internal record id, record type, SUI)
            Index-->>Notify: Link table updated
        else No SUI found
            Notify-->>Org: No match / error outcome
        end
    end
    end

    %% SEARCH – DISCOVER WHICH CUSTODIANS HOLD RECORDS

    rect rgba(240,255,240,0.5)
    Note over Org,Find: Search For a Person (via SUI National Service)

    alt Search using demographic record
        Org->>Find: Start discovery with demographic record
        Find->>Auth: Lookup SUI via PDS
        Auth-->>Find: SUI found or not found

        alt SUI found
            Find->>Index: Query link table by SUI
            Index-->>Find: Organisations, record types and endpoints
        else No SUI found
            Find-->>Org: No matching person found
        end
    else Search using internal record id
        Org->>Find: Start discovery with internal record id
        Find->>Index: Lookup SUI by org id and internal record id
        Index-->>Find: SUI found or not found

        alt SUI found
            Find->>Index: Query link table by SUI
            Index-->>Find: Organisations, record types and endpoints
        else No SUI found
            Find-->>Org: No matching link found
        end
    end

    Find->>Find: Apply data-sharing rules (filter disallowed records)
    Find->>Fetch: Register allowed manifests and generate Fetch URLs
    Fetch-->>Find: Searcher-specific, non-shareable, expiring URLs
    Find-->>Org: Discovery result (organisations, record types and Fetch URLs)
    end

    %% FETCH – RETRIEVE RECORD CONTENT

    rect rgba(255,245,235,0.5)
    Note over Org,Fetch: Retrieve record content via SUI National Service

    Org->>Fetch: Call Fetch URL for specific record
    Fetch->>Find: Resolve Fetch URL to custodian endpoint
    Find->>C1: Request record content for identifier
    C1-->>Find: Record content payload

    Find->>Find: Apply content-level policy (mask or remove disallowed content)
    Find-->>Fetch: Filtered record content and custodian contact details (if allowed)
    Fetch-->>Org: Return record content to searcher
    end
```

---

## Option B — Encrypted, Custodian-Scoped Identifiers Issued via the MATCH Service

In Option B, custodians do not handle the SUI (e.g., NHS number) directly.
Instead, each custodian receives a **uniquely encrypted version** of the SUI that only the SUI National Service can translate.
This allows organisations to reference the same individual across multiple systems **without ever exposing the underlying NHS number**, and without creating a universal token that could be correlated across domains.

### Enrolment and Key Allocation

When an organisation enrols with the SUI National Service, it is issued a **unique encryption key**.
This key is never shared with any other organisation and is known only to the SUI Service itself.

### Obtaining an Identifier for Local Records

Custodians submit demographic records to the `MATCH` service to resolve a person's identity.
If a match is found via the Authoritative Source (PDS), the `MATCH` service:

1. Retrieves the SUI (e.g., NHS number)
2. Encrypts it using *that custodian's own key*
3. Returns the resulting **custodian-scoped identifier**

The custodian stores this encrypted identifier in their local database.
They never store or see the SUI itself.

### Why Custodian-Scoped Encryption Matters

Because every custodian receives a **different encrypted representation** of the same SUI, the encrypted identifier:

- Cannot be correlated across organisations
- Cannot be used as a cross-domain join key
- Never becomes "sensitive" in the way a shared universal identifier would

Even if a custodian widely reused or shared their local encrypted ID internally, it **would not behave like an NHS number** and would not increase linkage or privacy risk.
Only the SUI National Service can translate between custodian-scoped identifiers.

### Searching for Records

A searcher initiates a search using *their own encrypted identifier* for a person.

The `FIND` service:

1. **Decrypts** the searcher's identifier using the searcher's key
2. **Re-encrypts** the underlying SUI with every other custodian's key
3. Fans out queries to custodians using those custodian-specific encrypted values

Each custodian can then determine whether they hold records for that person based on the identifier that *only they* can recognise.

### Discovery Results and Retrieval

Once custodians respond with either *"no records"* or a list of available record types, `FIND`:

- Applies DSA rules to filter out records the searcher is not permitted to discover
- Constructs searcher-specific `FETCH` URLs
- Returns a manifest showing which organisations hold which types of records

The searcher then retrieves individual records from the `FETCH` service, which mediates access and applies any required content-level filtering or masking.

```mermaid
%%{init: {
  "theme": "default",
  "themeVariables": {
    "background": "#ffffff",
    "textColor": "#000000"
  }
}}%%
sequenceDiagram
    autonumber

    participant Org as Organisation (Searcher/Custodian)

    box rgba(240,240,240,0.5) "SUI National Service"
        participant SUI as SUI Onboarding
        participant Match as MATCH service
        participant Find as FIND service
        participant Fetch as FETCH service
        participant Crypto as SUI Encryption
    end

    participant Auth as Authoritative source (PDS)
    participant C1 as Custodian A
    participant C2 as Custodian B

    %% ONBOARDING – ORG REGISTRATION

    rect rgba(230,240,255,0.5)
    Note over Org,SUI: Onboard organisation with SUI National Service

    Org->>SUI: Register organisation, roles and endpoints
    SUI-->>Org: Registration confirmed
    SUI->>SUI: Store organisation profile and unique encryption key
    end

    %% ENROLMENT – IDENTIFIER ISSUANCE

    rect rgba(235,255,235,0.5)
    Note over Org,Match: Issue identifiers for local records via SUI National Service

    loop For each eligible local record
        Org->>Match: Send demographic record (name, gender, DOB, address)
        Match->>Auth: Lookup SUI for person
        Auth-->>Match: SUI found or not found

        alt SUI found
            Match->>Crypto: Encrypt SUI with organisation key
            Crypto-->>Match: Custodian-scoped identifier
            Match-->>Org: Return custodian-scoped identifier
            Org->>Org: Store identifier against local record
        else No SUI found
            Match-->>Org: No match / error outcome
        end
    end
    end

    %% SEARCH – DISCOVER WHICH CUSTODIANS HOLD RECORDS

    rect rgba(240,255,240,0.5)
    Note over Org,Find: Search For a Person (via SUI National Service)

    alt Identifier already held locally
        Org->>Org: Read stored custodian-scoped identifier
    else No identifier held
        Org->>Match: Send demographic record to obtain identifier
        Match->>Auth: Lookup SUI
        Auth-->>Match: SUI (if found)

        alt SUI found
            Match->>Crypto: Encrypt SUI with organisation key
            Crypto-->>Match: Custodian-scoped identifier
            Match-->>Org: Return custodian-scoped identifier
            Org->>Org: Store identifier for future use
        else No SUI found
            Match-->>Org: No match / error outcome
        end
    end

    Org->>Find: Start discovery with custodian-scoped identifier

    %% Decrypt searcher's identifier, then re-encrypt for each custodian

    Find->>Crypto: Decrypt identifier with searcher key
    Crypto-->>Find: SUI for subject

    Find->>Crypto: Encrypt SUI with each custodian key
    Crypto-->>Find: Custodian-scoped identifiers for all custodians

    par Query Custodian A
        Find->>C1: Do you hold records for this identifier?
        C1-->>Find: No records / manifest (record types and URLs)
    and Query Custodian B
        Find->>C2: Do you hold records for this identifier?
        C2-->>Find: No records / manifest (record types and URLs)
    end

    Find->>Find: Apply data-sharing rules (filter disallowed records)
    Find->>Fetch: Register allowed manifests and generate Fetch URLs
    Fetch-->>Find: Searcher-specific, non-shareable, expiring URLs
    Find-->>Org: Discovery result (organisations + record types + Fetch URLs)
    end

    %% FETCH – RETRIEVE RECORD CONTENT

    rect rgba(255,245,235,0.5)
    Note over Org,Fetch: Retrieve record content via SUI National Service

    Org->>Fetch: Call Fetch URL for specific record
    Fetch->>Find: Resolve Fetch URL to custodian endpoint
    Find->>C1: Request record content for identifier
    C1-->>Find: Record content payload

    Find->>Find: Apply content-level policy (mask/remove disallowed content)
    Find-->>Fetch: Filtered record content + custodian contact details (if allowed)
    Fetch-->>Org: Return record content to searcher
    end
```

---

## Option C — SUI in the Clear

Option C operates in a very similar way to Option B, but without any encryption.
Custodians work directly with the SUI (NHS number) rather than an encrypted identifier.

### Enrolment

Organisations still enrol with the SUI National Service, but no encryption key is allocated.

### Matching Records

Custodians continue to match their demographic records using the `MATCH` service, but instead of receiving an encrypted identifier, the `MATCH` service returns the SUI (NHS number) in the clear.

The custodian stores this SUI directly against their local person record in their own data store.

### Searching for a Person

When a searcher initiates a search, they do so using the SUI:

- If they already hold the SUI in their system, they pass it directly to the `FIND` service.
- If they do not hold the SUI, they can still obtain it by submitting a demographic record to the `MATCH` service.

Because the SUI is already provided in clear form, the `FIND` service does not need to decrypt anything.
It simply uses the SUI as-is.

### Discovery

`FIND` fans out to all registered custodians to determine which organisations hold records for that SUI.
Custodians respond with either:

- *No records found*, or
- A manifest listing the record types they hold and the URLs for retrieving them.

`FIND` then:

1. Applies Data Sharing Agreement (DSA) rules to filter out any records that the searcher is not permitted to discover.
2. Wraps custodian endpoints behind searcher-specific `FETCH` URLs.
3. Returns the filtered manifest to the searcher.

### Fetching Records

The `FETCH` process is identical to Option B:

- The searcher calls the `FETCH` URL.
- `FETCH` resolves this to the custodian endpoint.
- The custodian returns the record content.
- `FIND` applies any content-level filtering required by policy.
- The filtered record is returned to the searcher.

The only material difference from Option B is the absence of encryption or decryption anywhere in the flow.

```mermaid
%%{init: {
  "theme": "default",
  "themeVariables": {
    "background": "#ffffff",
    "textColor": "#000000"
  }
}}%%
sequenceDiagram
    autonumber

    participant Org as Organisation (Searcher/Custodian)

    box rgba(240,240,240,0.5) "SUI National Service"
        participant SUI as SUI Onboarding
        participant Match as MATCH service
        participant Find as FIND service
        participant Fetch as FETCH service
    end

    participant Auth as Authoritative source (PDS)
    participant C1 as Custodian A
    participant C2 as Custodian B

    %% ONBOARDING – ORG REGISTRATION (NO KEYS ISSUED)

    rect rgba(230,240,255,0.5)
    Note over Org,SUI: Onboard organisation with SUI National Service (no encryption keys)

    Org->>SUI: Register organisation, roles and endpoints
    SUI-->>Org: Registration confirmed
    SUI->>SUI: Store organisation profile and identifier
    end

    %% ENROLMENT – STORE SUI IN CUSTODIAN DATA STORE

    rect rgba(235,255,235,0.5)
    Note over Org,Match: Match local records and store SUI in clear
    Note over Match,Org: MATCH returns SUI (e.g. NHS number) directly

    loop For each eligible local record
        Org->>Match: Send demographic record (name, gender, DOB, address)
        Match->>Auth: Lookup SUI for person
        Auth-->>Match: SUI found or not found

        alt SUI found
            Match-->>Org: Return SUI in clear
            Org->>Org: Store SUI against local record
        else No SUI found
            Match-->>Org: No match / error outcome
        end
    end
    end

    %% SEARCH – DISCOVER WHICH CUSTODIANS HOLD RECORDS

    rect rgba(240,255,240,0.5)
    Note over Org,Find: Search For a Person using SUI (no decryption needed)

    alt Searcher already holds SUI
        Org->>Org: Read stored SUI from local record
    else Searcher does not hold SUI
        Org->>Match: Send demographic record to obtain SUI
        Match->>Auth: Lookup SUI via PDS
        Auth-->>Match: SUI found or not found

        alt SUI found
            Match-->>Org: Return SUI in clear
            Org->>Org: Store SUI for future use
        else No SUI found
            Match-->>Org: No matching person found
        end
    end

    Org->>Find: Start discovery with SUI
    Note over Find,C1: FIND uses SUI directly (no decrypt / re-encrypt)

    par Query Custodian A
        Find->>C1: Do you hold records for this SUI?
        C1-->>Find: No records / manifest (record types and URLs)
    and Query Custodian B
        Find->>C2: Do you hold records for this SUI?
        C2-->>Find: No records / manifest (record types and URLs)
    end

    Find->>Find: Apply data-sharing rules (filter disallowed records)
    Find->>Fetch: Register allowed manifests and generate Fetch URLs
    Fetch-->>Find: Searcher-specific, non-shareable, expiring URLs
    Find-->>Org: Discovery result (orgs, record types and Fetch URLs)
    end

    %% FETCH – RETRIEVE RECORD CONTENT (SAME AS OPTION B)

    rect rgba(255,245,235,0.5)
    Note over Org,Fetch: Retrieve record content via SUI National Service

    Org->>Fetch: Call Fetch URL for specific record
    Fetch->>Find: Resolve Fetch URL to custodian endpoint
    Find->>C1: Request record content for SUI
    C1-->>Find: Record content payload

    Find->>Find: Apply content-level policy (mask or remove disallowed content)
    Find-->>Fetch: Filtered record content and custodian contact details (if allowed)
    Fetch-->>Org: Return record content to searcher
    end
```
