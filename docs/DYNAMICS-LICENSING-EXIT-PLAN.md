# Superseded: Dynamics CRM exit and licensing plan

**This document is retained only for history. It is not the current architecture and must not be used as an implementation instruction.**

The former proposal to decouple the Portal from Dynamics CRM, migrate CRM entities into PostgreSQL, and replace SharePoint storage is withdrawn.

The approved architecture is documented in [Technology and Integration Strategy](TECHNOLOGY-AND-INTEGRATION-STRATEGY.md).

Current decisions:
- Microsoft Dynamics CRM remains the authoritative source for business/CRM data and relationships.
- The existing Dynamics CRM–SharePoint integration remains unchanged; SharePoint remains the authoritative store for community documents, photos, attachments and files.
- Existing Microsoft Exchange remains the email platform.
- The new .NET 10 backend integrates with these existing systems and enforces Portal authentication, tenant membership and authorization.
- PostgreSQL is limited to Portal-specific operational transactions and technical state that genuinely do not belong in Dynamics.
- Do not migrate or duplicate CRM entities or SharePoint files without a separately approved, evidence-based requirement.
- Do not use Oracle or introduce an expensive commercial database engine.
- The mobile ServiceApp backend, mobile database, mobile applications and mobile payment flows remain outside scope.

The actual Dynamics/Dataverse metadata, SharePoint permissions, Exchange configuration and Microsoft API entitlements still require read-only technical discovery before implementation of entity-specific adapters. No claim is made that these have been audited in this repository.
