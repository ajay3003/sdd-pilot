# Messaging Review — design and audit (2026-12-14)

Verktøy › **Messaging Review · Wolverine + Azure Service Bus** reviews and tests a project's asynchronous messaging. Messaging failures are
silent: a message that is dead-lettered or lost shows no error page, so a tester needs to see what the source declares and have a safe way to
check it. Gateway Review covers synchronous HTTP through the gateway; Messaging Review covers messages that wait in a queue or topic.

## What is built

| Part | Where |
|------|-------|
| Evidence, captured once at upload (Roslyn syntax only, never compiled or run) | `backend/BirkNext.Api/Services/MessagingReview/MessagingSourceAnalyzer.cs` → `IqrSourceSnapshot.MessagingEvidence` |
| Review (deterministic from the snapshot, cached per snapshot + infrastructure + rules version) | `MessagingReviewBuilder.cs`, `MessagingReviewService.cs`, `Controllers/MessagingReviewController.cs` (`api/messaging-review`) |
| Stand-in harness (in-process, synthetic handlers, deterministic) | `MessagingStandInHarness.cs` |
| Contracts and the testplan rule | `shared/MessagingReviewContracts.cs` |
| Facts for other tools | `shared/MessagingResilienceFacts.cs` (Resilience overview), `MessagingClosureHook` in the contracts (story closure) |
| Seeded testplan «Meldinger røyktest» | `Services/TestPlanning/TestPlanSuggestionService.MessagingReview.cs` |
| Page | `Pages/MessagingReview.razor` + `Components/MessagingReview/*` (Handlers, Checks, Testplans), `Services/MessagingReviewPresentation.cs` |
| Kit | `BirkNext.Ui/Components/SourceRef.razor` (file:line), UiGallery entry, `.ui-source-ref` |
| Feature Visibility | key `MessagingReview` (Core, on by default); menu row and page gated; a hidden page shows only «Messaging Review is turned off» with a link to the switch |
| Guide | User guide «Messaging Review» (Norwegian, with «Forskjellen fra Gateway Review»), GuideHowTo card 11b «Røyktest meldingshåndteringen etter en endring», DocumentationCatalog |

## Detection is extensible

One detector per framework (`IMessagingFrameworkDetector`): package prefixes, namespaces and code markers. Wolverine is **reviewed**;
MassTransit, NServiceBus, the Azure Service Bus SDK used directly (a `ServiceBusClient`/sender/processor in application code) and Azure
Functions with `[ServiceBusTrigger]` are **detected, not reviewed**: the page says so, the review state is «Not reviewed» when nothing else is
found, and nothing is guessed about them. A new framework is one detector plus a reviewer.

## What the Wolverine reviewer reads

- **Services**: every application project (with `Program.cs`) and its project-reference closure; the service name is the folder before `src`.
- **Routes**: `PublishMessage<T>()` / `Publish(x => x.Message<T>())` → `ToAzureServiceBusQueue/Topic`, `ToLocalQueue`; `ListenToAzureServiceBusQueue/Subscription` (+ `FromTopic`), `LocalQueue(For)`; `DefaultIncomingMessage<T>`, an interop mapper's `MessageType`.
- **Names**: literals, constants, base `appsettings.json` (secret-looking keys and values are never read), `??` defaults, property defaults; anything else is **Computed** and said to be decided at run time.
- **Error policies**: fluent `OnException<T>()…RetryOnce/Twice/Times/WithCooldown/ScheduleRetry(Indefinitely)/Requeue/PauseThenRequeue/MoveToErrorQueue/Discard` (service, endpoint), attributes (`[RetryNow]`, `[ScheduleRetry]`, `[MoveToErrorQueueOn]`, `[RequeueOn]`, `[MaximumAttempts]`, `[MessageTimeout]`) and a handler's own static `Configure(HandlerChain)`. The effective policy is handler, then endpoint, then service. No rule = «default policy, not configured here» (never a guess at the framework default).
- **Durability**: message store, `AutoApplyTransactions`, EF Core transactions, durable inbox/outbox (all or per endpoint), local queues; concurrency (`Sequential`, `MaximumParallelMessages`, inline, buffered); timeouts.
- **Send sites**: calls on a bus (`IMessageBus`, `IMessageContext`, `IDbContextOutbox`) and whether the same method changes the database.
- **Not analysed**: registrations through a method whose source is not in the archive (for example a shared library's `Add…Wolverine`), with the packages that may hold it.

Every fact carries file:line.

## Findings (honest observations, not defects)

No error policy · sent while changing the database without an outbox · «Check whether it is safe to run twice» (writes without reading
first, no durable inbox) · dead-lettering turned off / discarded · retry without limit · in code, not in Terraform · in Terraform, not used in
code · detected, not reviewed · part of the configuration not analysed.

## Broker match

Queue, topic and subscription names in code against `azurerm_servicebus_queue/topic/subscription` in Terraform, per environment the
Terraform names (QA, TT02, dev, local, staging): **Matches**, **In code, not in Terraform**, **In Terraform, not used in code**, **Computed**.
Production goes through `InfrastructureProduction.Hide` first and is never shown; an environment BirkNext cannot recognise is hidden too, and
both are counted in a note.

## Checks — «Policy check on a stand-in»

Delivery, retry count per policy, dead-letter after the last attempt, nothing sent when the database change rolls back (outbox), duplicate
delivery changes data once. The harness executes the declared actions in memory, caps unbounded retries at 25 and records each message's
life (sent → received → retried → dead-lettered). **BirkNext never sends a message to QA, TT02 or a real Service Bus**; the page says so above
the Run button. QA is covered by manual cases in the testplan. «Not checked» is never counted as passed.

## «Meldinger røyktest»

Seeded once per application whose import uses Wolverine (the shared seed rule: add-missing, editable, never protected). Norwegian content:

| Case | Priority | How |
|------|----------|-----|
| MSG-01 Meldingen kommer fram til håndtereren | P1 (Critical) | stand-in, `Delivery` |
| MSG-02 Ingen melding sendes når databaseendringen feiler (outbox) | P1 | stand-in, `Outbox` |
| MSG-03 Melding som feiler gjentatte ganger havner i feilkøen | P1 | stand-in, `Dead-letter` |
| MSG-04 Feil prøves på nytt slik policyen sier | P2 (High) | stand-in, `Retry` |
| MSG-05 Samme melding levert to ganger endrer data bare én gang | P2 | stand-in, `Duplicate` |
| MSG-06 En melding kommer fram i QA etter endringen | P1 | manual (QA) |
| MSG-07 Dead-letter-køen er tom i QA etter endringen | P1 | manual (Azure Portal / Service Bus Explorer, Wolverine's dead-letter table) |
| MSG-08 Dead-letter-køene overvåkes | P2 | manual |

«Record in testplans» writes Bestått/Feilet by «Messaging Review» once per case and snapshot (the shared `ToolTestPlans` write-back).

## Readiness

One `ReadinessCard` + pill from `MessagingReviewPresentation.Readiness` (the shared engine): blockers — Source Analysis off, no snapshot,
read error, snapshot needs reanalysis, no messaging, nothing reviewable; limits — handlers without a policy, configuration not analysed,
frameworks detected but not reviewed, no Terraform, and always «checks run on a stand-in only». It is never greener than the details.

## Mapping to M2LB (read from the archive, nothing committed)

- Wolverine is registered in TjenesteService, RevisjonService, SkoleService, PersonService, AutorisasjonService, HendelseService and
  HendelseAdapter. Most registrations go through `AddM2LbWolverine` from the private `M2LB.Common` package, whose source is **not** in
  `M2LB.zip`: Messaging Review lists that as «part of the configuration is not analysed» and names the package, and the closure hook treats a
  change of `M2LB.Common` like a change of WolverineFx.
- AutorisasjonService and HendelseAdapter have their own Wolverine configuration classes (`…WolverineConfiguration.cs`) in the archive; their
  routes and policies are read.
- The developer tests already cover error policies, dead-lettering and the outbox for some services (for example AutorisasjonService's
  `ErrorPolicyBehaviourTests`, `DeadLetterPolicyTests`, `OutboxTestFactory`). Per «no dev-test overlap», «Meldinger røyktest» adds what those
  tests cannot show: that the real QA namespace has the queues (Terraform match), that the dead-letter queues in QA are empty after a change,
  and that they are monitored.

## Tests

- Backend: `BirkNext.Api.Tests/Services/MessagingReview/MessagingReviewTests.cs` (+ `MessagingReviewFixture.cs`, a synthetic two-service shop):
  detection (Wolverine reviewed; MassTransit, NServiceBus, Functions, SDK detected-not-reviewed), policies (fluent, attributes, Configure,
  precedence), map, names, outbox, findings, broker match with production and an unknown environment hidden, changes, harness determinism and
  results, case judging, the plan definition, the closure hook, resilience facts. `SourceDrivenPlanningTests.MessagingReview.cs`: seeded once,
  never without reviewed messaging. `FeatureVisibilityDefaultsTests`: `MessagingReview` defaults on.
- Frontend (bUnit): `Pages/MessagingReviewPageTests.cs`, `UiTemplate/SourceRefTests.cs`; guard tests extended (Feature Visibility inventory,
  nav tools order, tool routes + readiness theory).
- Playwright: `MessagingReviewWorkflowTests` over `journey-data/messaging-review/` (synthetic, committed).
