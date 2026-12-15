# Meldingsutveksler / M2LB audit — updated with Terraform review

**Date:** 2026-12-15  
**Scope:** Static review of the MU application source archive, `Tiltak 2 - Sikkert digitalt økosystem.zip`, and all Terraform ZIPs under `AIAssisted/testdata`. This report consolidates the earlier code audit with the Terraform findings.

## Executive summary

The MU service has several controls in its Terraform configuration: HTTPS, an inbound App Service allow-list for the shared Application Gateway, a deny-by-default rule, a dedicated WAF policy in prevention mode, private networking for data services, Entra-only SQL authentication, and managed identities.

The most urgent finding is that the newer MU Terraform ZIP contains private key material and populated credential values in environment variable files. Treat those values as exposed. Rotate or revoke them, check where the ZIP and its Git history have been shared, and remove the values from source. Values are not reproduced in this report.

The application-level webhook still has no sender authentication or signature verification. Terraform shows that the App Service is intended to accept inbound requests only from the shared gateway, but these archives do not prove that the gateway listener is public or private, that it uses the dedicated WAF policy, or that it restricts callers. The webhook finding therefore remains open pending verification of the live gateway configuration.

This is a source and infrastructure archive review. No live Azure configuration was queried, and no Terraform plan or apply was run.

## Sources reviewed

All five Terraform archives present in `AIAssisted/testdata` were inventoried and reviewed for scope and security-relevant configuration:

1. `Terraform-iac-meldingsutveksler.zip` — current MU infrastructure snapshot; primary infrastructure source for this report.
2. `Terraform-BasicOpsInfra_Meldingsutveksler.zip` — older MU BasicOps infrastructure snapshot, including a saved Terraform plan.
3. `Terraform-iac-m2lb.zip` — shared M2LB platform infrastructure. Its Service Bus namespace and `sb_receiver` role assignments concern the platform namespace and do not prove access to the separate MU namespace.
4. `Terraform-iac-m2lbm01.zip` — M2LBM01 infrastructure snapshot.
5. `Terraform-BasicOpsInfra_M2LBM01.zip` — older M2LBM01 BasicOps snapshot.

The two M2LBM01 archives were checked for scope and sensitive-looking content but do not define the MU service deployment. The older MU BasicOps archive and the newer MU IaC archive should not be treated as interchangeable: the newer archive contains the App Service, its environment configuration, a dedicated WAF policy, and the saved plan.

## Findings

### 1. Critical — private keys and credentials are embedded in the MU IaC archive

**Evidence:** `Terraform-iac-meldingsutveksler.zip`, `vars_samhandling_dev.tfvars` and `vars_samhandling_qa.tfvars` contain PEM private-key material and populated sensitive values. The environment files also contain Fiks integration credential values. `buf-main.tf` maps the configured values into Key Vault secret resources. The ZIP also contains `terraform.tfplan`.

**Why it matters:** Putting values in Key Vault during deployment does not protect copies already committed to a ZIP or Git history. Terraform plans and state can also retain sensitive inputs. Anyone who obtained the archive may have credentials that can still be used, depending on their validity and environment.

**Action:** Treat the values as exposed. Rotate or revoke the affected certificate/key material and integration credentials; confirm which environments and integrations they belong to; inspect repository history, pipeline artifacts, and other archive copies; remove the values from source history where feasible. Supply secrets through a controlled secret bootstrap process rather than checked-in `.tfvars` files. Restrict access and retention for saved plans and Terraform state.

### 2. High, deployment-dependent — webhook has no application-level sender authentication

**Application evidence:** In the MU source, `AltinnHooksEndpoints.cs` maps the webhook POST route without app authentication or HMAC/signature verification. The handler trusts the event's `source` field after checking it against configured source rules, then initiates processing. The `WebhookSecret` setting exists in configuration code but the source review found no use of it. The handler reads request content; no application-level request-size or rate-limit guard was identified.

**Infrastructure evidence:** In `Terraform-iac-meldingsutveksler.zip`, the App Service is HTTPS-only. Its site configuration defaults inbound access to Deny and allows the shared Application Gateway address range. The WAF policy is configured in Prevention mode, checks request bodies, and limits request bodies to 128 KB. It includes a targeted exception for the Altinn CloudEvents `source` field and disables OWASP rule 920420 for the unsupported CloudEvents content type.

**Important limitation:** `waf.tf` creates a policy and provides its ID as an output for association with the shared Application Gateway listeners. The archive does not show the listener association. It also does not establish whether the listener is internet-facing, what caller restrictions it has, or whether the policy is active in Azure. A WAF filters request patterns; it does not establish the sender's identity.

**Action:** Verify the live Application Gateway listener, hostname, routing rule, backend, and WAF policy association in each environment. If the endpoint is reachable by untrusted callers, add a verifiable sender-authentication/signature mechanism or a suitably restrictive gateway rule. Retain the request-size limit and consider rate limiting. Do not treat the source-field match as authentication.

### 3. High, conditional — M2LB Service Bus permissions may be missing; MU app permissions are broad

**Evidence:** In the newer MU Terraform `buf-main.tf`, the MU App Service system-assigned identity receives `Azure Service Bus Data Owner` at the Service Bus namespace scope. A second optional MU/Birk App Service identity receives the same namespace-level role. The M2LB identity's `Azure Service Bus Data Receiver` and `Azure Service Bus Data Sender` assignments appear commented out in this file. The M2LB Terraform archive defines a separate platform Service Bus namespace; it does not demonstrate permissions on the MU namespace.

**Why it matters:** If no other deployment grants access to the MU namespace, the M2LB component may not be able to consume or publish MU messages using its managed identity. Conversely, namespace-wide Data Owner is broader than sender- or receiver-only access and applies beyond an individual queue.

**Action:** Confirm the live role assignments and the exact identity used by the MU receiver. Grant only the required Sender/Receiver roles, preferably at the specific queue or topic scope where supported. Remove Owner permissions if the application does not need them. Confirm that the private network path between the M2LB component and MU namespace is available.

### 4. Medium — App Service public-access setting is present in variables but not applied to the App Service resource

**Evidence:** Environment `.tfvars` files set `public_network_access_enabled = false` under the App Service configuration. The `azurerm_linux_web_app` resource shown in `buf-main.tf` does not set `public_network_access_enabled`. It does configure a deny-by-default inbound restriction and an Application Gateway allow rule.

**Why it matters:** The variable suggests that public network access is intended to be disabled, but the App Service resource does not apply that setting in this archive. The IP restriction is a separate control, so this is a configuration mismatch and weakens clarity about the intended exposure boundary.

**Action:** Apply the intended public-access setting explicitly if supported by the chosen provider/API version, and verify the effective App Service networking configuration in Azure. Confirm that the allow-list and gateway backend health remain correct after the change.

### 5. Medium — infrastructure changes are manual-triggered and apply a saved plan automatically

**Evidence:** The MU Terraform deployment YAML files use `trigger: none`. The pipeline stages create and publish a plan artifact, then run `terraform apply -auto-approve` against that saved plan. The apply stage references an Azure DevOps environment such as `qa` or `prod`.

**Why it matters:** Infrastructure changes depend on an operator or another pipeline explicitly starting the run. The YAML alone does not reveal whether environment approvals or checks are configured. `-auto-approve` is normal for a reviewed pipeline plan, but it makes those external approval and artifact controls important.

**Action:** Verify production and QA environment checks, who can approve, plan artifact access/retention, and whether the plan is reviewed before apply. Document the manual deployment and recovery process. Keep saved plan artifacts protected as sensitive material.

### 6. Medium — short App Service filesystem log retention

**Evidence:** The newer MU `buf-main.tf` configures detailed error messages and failed request tracing, with filesystem HTTP logs retained for three days and a 25 MB limit. Application Insights is also configured, but these archives do not prove the effective retention and diagnostic routing of all telemetry.

**Why it matters:** Local App Service logs can be quickly overwritten, limiting investigation time after an incident. Short local retention may be acceptable if equivalent logs are reliably exported and retained elsewhere; that is not demonstrated here.

**Action:** Confirm Application Insights and Azure Monitor diagnostic settings, retention periods, access controls, and alert coverage. Ensure request/body logging does not capture secrets or sensitive personal information.

### 7. Low / future scale-out concern — webhook processing lock is local to one process

**Application evidence:** The MU source uses a static in-process lock for webhook processing, and its comment notes that the lock does not coordinate between servers.

**Terraform evidence:** The newer MU environment files configure one worker for the App Service plan. No autoscale configuration was identified in the MU Terraform archive.

**Why it matters:** One configured worker lowers the immediate likelihood of two workers processing the same event concurrently. The lock still does not protect the service if it is scaled to multiple instances or if another process consumes the same work.

**Action:** Keep the scale-out setting aligned with the processing design. Before scaling out, add a distributed lock or make processing demonstrably idempotent, and verify duplicate-event behavior.

## Other source-code findings retained from the earlier audit

### High — prefill requests do not validate that the caller may act for the selected app

`AltinnPrefillOrderHandler.cs` checks that required fields are present and forwards the request, but does not establish that the caller is authorized for the supplied app. The source README and feature notes identify sender validation as a known limitation. A caller able to submit to the queue may therefore ask the service to prefill for an app/person combination beyond its intended authority, subject to the service's Altinn permissions.

**Action:** Bind allowed apps to an authenticated caller or trusted message identity and validate the requested app/person pair before calling Altinn. Add negative authorization tests.

### Medium — Fiks IO health route checks configuration/client registration, not a live dependency

The `/health/fiks-io` behavior does not demonstrate successful network communication with Fiks IO. A healthy result can therefore be misleading if the remote service, credentials, network, or certificate is unavailable.

**Action:** Distinguish readiness/configuration checks from a bounded dependency probe, and ensure liveness checks do not fail merely because a remote system is temporarily down.

### Medium — webhook subscription setup failure does not stop service startup

Startup attempts to establish the Altinn webhook subscription, catches failures, and continues. Polling exists as a fallback, but readiness does not show whether webhook subscription setup succeeded.

**Action:** Expose subscription state in health/operational telemetry, alert on setup failure, and document whether polling fully covers missed webhooks and its delay/cost.

### Low — ping endpoint can publish a ping message without application authentication

The `/api/ping` route is mapped without app-level authentication in the source review and publishes a ping message. Its practical exposure depends on the gateway/backend boundary and message consequences.

**Action:** Confirm intended callers and gateway access. Add authentication or a restrictive caller policy if it is not intended for general access.

### Low — encrypted-key metadata is written to Debug logs

The source review found a Debug log entry that includes an encrypted Birk key value. It is not the plaintext key, but it is unnecessary sensitive cryptographic material in logs.

**Action:** Remove the value from logs, review log access/retention, and avoid logging credentials or key material even when encrypted.

## Positive controls observed

- The primary MU App Service is configured for HTTPS and `Always On`, and its health check uses `/health`.
- The App Service inbound restriction is deny-by-default with an allow rule for the shared gateway network.
- The MU Service Bus namespace disables public network access and local authentication; its application identity uses Entra role assignments.
- SQL disables public network access, requires TLS 1.2, and is configured for Entra-only authentication.
- Key Vault is configured for private network access, RBAC authorization, and managed-identity-based access. Its configured soft-delete retention is seven days; verify purge protection and recovery policy in the effective environment.
- Storage and other data resources show private-access controls in the MU Terraform snapshot.
- One worker per environment reduces, but does not eliminate, the risk associated with the in-process processing lock.

## Terraform ZIP inventory notes

- `Terraform-iac-meldingsutveksler.zip` is the primary current MU deployment evidence. It includes dev/QA/prod variable files, App Service resources, a dedicated WAF policy, network resources, pipeline YAML, and a saved `terraform.tfplan`.
- `Terraform-BasicOpsInfra_Meldingsutveksler.zip` is an older snapshot with networking/firewall configuration and a saved plan. Do not assume it is the current source of the service's ingress or runtime configuration.
- `Terraform-iac-m2lb.zip` defines shared platform resources and a platform Service Bus namespace. Its `sb_receiver` role assignment concerns that namespace, not the MU namespace.
- `Terraform-iac-m2lbm01.zip` and `Terraform-BasicOpsInfra_M2LBM01.zip` are M2LBM01 infrastructure and were not treated as MU service deployments.

## Open verification items

These items require the live Azure/Azure DevOps configuration or confirmation from the owning teams:

1. Are the MU Application Gateway listeners internet-facing, and which source restrictions apply?
2. Is the dedicated MU WAF policy attached to the actual QA and production listeners?
3. Are there additional gateway authentication/signature checks or upstream IP restrictions for Altinn webhooks?
4. Which exact managed identity does the M2LB receiver use, and does it have the required role on the MU Service Bus queues/topics?
5. Are production and QA Azure DevOps environment approvals/checks enabled and enforced?
6. Are all exposed private keys and integration credentials still valid, and have they been rotated/revoked? Where else are the ZIP and saved plans stored?
7. What are the effective Azure Monitor/Application Insights retention, alerting, and diagnostic settings?
8. Is Key Vault purge protection enabled in the deployed environments?

## Recommended order of work

1. Rotate or revoke the private key and credentials in the MU IaC archive; remove their checked-in copies and protect plan/state artifacts.
2. Verify the live gateway exposure and WAF policy association for each environment; close the webhook sender-authentication gap.
3. Confirm M2LB identity permissions and network connectivity to the MU Service Bus; reduce MU App Service permissions to least privilege.
4. Align the Terraform public-network setting with the actual App Service configuration.
5. Verify deployment approvals and observability/retention controls.
6. Address app-level prefill authorization, health-check accuracy, subscription setup visibility, and ping endpoint access.

## Audit limits

This report reflects code and Terraform ZIP contents only. It does not establish the current state of Azure resources, Entra credentials, Azure DevOps environment checks, gateway policy attachment, runtime caller reachability, or permissions assigned outside the reviewed archives. No tests, Terraform plan, deployment, or live cloud queries were run.
