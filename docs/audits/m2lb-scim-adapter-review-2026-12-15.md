# SCIM adapter review of M2LB.zip

**Reviewed:** 2026-12-15  
**Archive:** AIAssisted/testdata/M2LB.zip  
**Purpose:** Explain what the SCIM adapter does, how it affects M2LB user search and tests, and which lifecycle/security questions remain open.  
**Method:** Static inspection of source, specification, tests, Aspire configuration, and pipeline files inside the ZIP. No code was changed and no tests were run.

## Summary

M2LB.zip contains a real SCIM 2.0 adapter in AutorisasjonService. Microsoft Entra’s provisioning service can call the adapter at /scim/v2/Users to create, reactivate, deactivate, list, and retrieve user records. The adapter stores KnownUser state in the Autorisasjon SQL database and publishes UserActivated or UserDeactivated messages to the entra.brukere Service Bus topic.

The adapter is a key source for the admin user directory: GraphQL SearchKnownUsers reads KnownUser rows, and the M2LB frontend’s DirectoryService calls that GraphQL query. This is relevant to tests that assign case handlers or users to roles: use real user IDs returned by the QA search flow.

The ZIP does not show application code consuming the user lifecycle events, or using KnownUser.IsActive to revoke roles or deny access. An event subscription is declared in Aspire configuration, but a subscription declaration does not prove a consumer is running. A consumer may be in a repository not included in this ZIP.

One implementation detail deserves review: ScimUserService publishes the lifecycle event before calling SaveChanges on the database context. The object has been changed in memory, but the row has not yet been committed. If the database save fails after publication, downstream code may receive an event for a state that was not stored. A retry could publish another event. This ordering should be compared with the specification’s reliability and idempotency guarantees.

## What the adapter does

The service is located at:

- AutorisasjonService/src/M2LB.AutorisasjonService.ScimAdapter/
- Endpoints/UsersEndpoints.cs
- Services/ScimUserService.cs
- Authentication/ScimAuthenticationExtensions.cs

All user endpoints are grouped under /scim/v2 and require the SCIMPolicy authorization policy.

| Request | Plain-language meaning | Adapter behavior |
|---|---|---|
| POST /Users | “Add this person” or “update their active state” | Creates or updates a KnownUser row and publishes an activation/deactivation event based on active. |
| GET /Users | “List users so Entra can reconcile its records” | Returns a paginated list, including active and inactive records. |
| GET /Users/{id} | “Look up this person” | Returns one stored SCIM user or 404. |
| PATCH /Users/{id} | “Change a property, especially active” | Handles active state changes and publishes the matching event. |
| DELETE /Users/{id} | “Remove this person from provisioning” | Soft-deactivates the user and publishes UserDeactivated; the database record remains. |

The configured SCIM policy validates an Entra-issued bearer token and checks the expected application ID for Entra provisioning plus a configured object ID claim. That is stronger than merely checking that a token string exists.

### Stored user fields and identifiers

KnownUser contains EntraObjectId, UserName, ExternalId, IsActive, and LastUpdated. The SCIM service creates and updates these records. The API’s DevDataSeeder also creates sample KnownUser records for development; that is seed data, not the production provisioning flow.

The application’s SearchKnownUser handler has special ID resolution. Entra’s SCIM POST may not provide the real Entra object ID in the SCIM id field, so the adapter can store a generated database ID and the real Entra ID in ExternalId. SearchKnownUser returns ExternalId as the user ID when it is a GUID; otherwise it returns the stored EntraObjectId. This is why tests should use IDs returned by the actual search flow rather than fabricated values.

## How admin user search depends on KnownUser

The relevant path in the ZIP is:

1. Entra provisioning sends user changes to the SCIM adapter.
2. The adapter stores the user’s name, external identifier, active state, and update time in KnownUser.
3. GraphQL exposes SearchKnownUsers, implemented through SearchKnownUserQuery and KnownUserRepository.
4. Frontend/Modules/Admin/Services/Users/DirectoryService.cs calls SearchKnownUsers.
5. Admin UI workflows use the returned directory entries when selecting users.

KnownUserRepository searches by username or external ID, orders by username, and limits results to 50. It does not filter by IsActive. The API returns IsActive, so the UI can make a decision, but the repository itself will return inactive rows too. The code path should be checked to ensure inactive users cannot be newly assigned as case handlers or role holders when that is the intended policy.

For automated tests, a case-handler ID should be a real QA user ID found through SearchKnownUsers. This exercises the same identity mapping as the application and avoids using a synthetic GUID that is not connected to a KnownUser record.

## Event publication and the database ordering issue

The adapter publishes two event types to the entra.brukere topic:

- UserActivated
- UserDeactivated

The event body includes an event ID, event type, Entra object ID, timestamp, and source reference. The SCIM service attempts to suppress duplicate events for repeated requests that do not change the stored active state. Service Bus publishing uses a resilience pipeline.

However, in the create/activate and patch/deactivate paths, the service calls PublishAsync before _db.SaveChangesAsync. Before SaveChanges, EF Core is tracking the changed entity in process memory; it has not committed the row to SQL Server. The sequence is therefore:

1. Update the in-memory entity.
2. Publish the event to Service Bus.
3. Save the entity to SQL Server.

This creates a failure window. If step 3 fails after step 2 succeeds, consumers could observe an event while the database still has the old state or no row. A retry may publish another event with a new event ID. The ZIP’s specification requires successful persistence before acknowledging a SCIM request and calls for idempotency, so the team should review whether the current ordering meets the intended guarantees. A transactional outbox or another coordinated persistence/publication approach may be worth evaluating; this report does not prescribe a specific implementation.

## Events, subscriptions, and deactivation effects

Aspire/Aspire/ConfigFiles/servicebus-config.json declares the entra.brukere topic and an autorisasjonsmodul subscription. AutorisasjonService source includes the publisher and event definitions. In the source and tests present in M2LB.zip, I found no production consumer registered for UserActivated or UserDeactivated. A unit-test comment also describes these events as published by the SCIM adapter and not consumed by the API.

A Service Bus subscription is a configured queue-like destination for messages. It is not itself a running application. To prove a lifecycle consumer exists, the archive would need to include code or deployment configuration showing a service reads that subscription and handles those events.

The KnownUser.IsActive field is set by the SCIM adapter and returned in user-search results. In the inspected authorization code, I found no check of KnownUser.IsActive when evaluating role assignment or access. The role/assignment IsActive fields found elsewhere refer to the role or assignment itself; they do not establish that a user’s own SCIM status is consulted. This supports the concern that deactivation may update the directory record and publish a message without automatically removing the person’s roles. It cannot rule out a consumer or enforcement mechanism in another repository or infrastructure component outside this ZIP.

A disabled Entra account also cannot normally authenticate to Entra, which reduces direct sign-in risk. It does not by itself prove that stale role assignments are cleaned up or that all other authorization paths reject the user.

## Health, pipeline, and network evidence

### Health checks

The SCIM adapter calls AddHealthChecks and maps the shared live/ready endpoints. The specification itself records that no SQL Server or Service Bus health checks are registered, so readiness only reports process-level health and does not prove the dependencies are reachable.

### QA pipeline

AutorisasjonService/.pipeline/autorisasjon-scim-adapter-qa.yml has trigger: none and pr: none. It contains unit-test, integration-test, image-build, and QA deployment stages. This means it is not automatically triggered by a push or pull request; a person or another pipeline must start it.

### Public endpoint and WAF

M2LB.zip contains adapter code and CI/CD pipeline files, but it does not contain the Terraform files that define production Container App ingress, gateway routing, or the removed SCIM WAF policy. Therefore this ZIP alone cannot establish that the route is internet-facing or that a dedicated WAF policy is absent.

The separate Terraform archive in the same testdata folder contains infrastructure configuration relevant to that question, including ca_scim_adapter.tf and SCIM identity-related Terraform. Those files should be used for a separate infrastructure confirmation. The application code does establish that the SCIM route is protected by the configured Entra provisioning-token policy.

## Specification gaps recorded in the ZIP

The feature specification is AutorisasjonService/specs/004-scim-user-sync/spec.md. It describes the intended risk: when a user is disabled or removed from scope in Entra, the Authorization module should know the user is inactive so access is not retained.

The same spec documents a known health-check gap: FR-021 calls for database and Service Bus dependency checks, while the implementation only maps basic process health. It also says Service Bus publication must complete before a successful SCIM response and that database state must be written successfully before the request is acknowledged.

The ZIP’s spec and code therefore expose three separate lifecycle questions:

1. Does a consumer process UserActivated/UserDeactivated messages?
2. Does deactivating a user revoke or invalidate their role assignments, and is KnownUser.IsActive checked during authorization?
3. Does the adapter’s publish-before-save ordering satisfy the specified durability and retry behavior?

## Test importance

| Area | Importance | Reason |
|---|---|---|
| Admin user search and user selection | High | SearchKnownUsers is backed by KnownUser. Missing or inactive QA data can block or distort user selection tests. |
| Case-handler assignment | High | Use a real ID returned from QA SearchKnownUsers so the test exercises Entra ID mapping and stored directory evidence. |
| Public SCIM endpoint authentication | High | The endpoint accepts provisioning traffic and relies on a specific Entra token policy; negative-token cases matter. |
| Deactivation and role/access cleanup | High, but not demonstrated by this ZIP | The adapter stores inactive state and publishes an event; no in-ZIP consumer or KnownUser active-state access check was found. |
| Dependency health | Medium to high | Process health can pass while SQL Server or Service Bus is unavailable. |
| QA release path | Medium | QA pipeline does not trigger automatically on pushes or PRs, so a change may not reach QA without a manual run. |

## Questions to raise with the M2LB team

1. Which deployed service consumes the autorisasjonsmodul subscription on entra.brukere?
2. When a user is deactivated, does the consumer revoke roles, or does the authorization layer reject the user based on KnownUser.IsActive?
3. What is the intended recovery behavior if Service Bus publication succeeds but SQL Server SaveChanges fails?
4. Should readiness fail when the database or Service Bus is unavailable, as FR-021 specifies?
5. Should SearchKnownUsers return inactive users for selection, or should the UI/API filter or label them?
6. Who manually triggers the QA deployment pipeline, and what evidence confirms the version deployed to QA?

## Scope and limits

This report verifies contents of M2LB.zip only. It does not certify that a service is deployed or running in QA/production, inspect live Azure configuration, or prove that another repository has no event consumer. Terraform claims about public routing and WAF policy require checking the separate Terraform archive. No tests were executed.

