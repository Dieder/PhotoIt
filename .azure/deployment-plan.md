## Current Plan: Album Details Page

> **Status:** Approved for application changes; deployment not authorized

Generated: 2026-12-03

**Goal:** Improve the `albums/{id}` page hierarchy and scannability as requested:
- Use “Manage Photo Album” as the page header and show the album name once, with “Travel Album” on the same line.
- Remove the duplicated album-name heading and opaque `ImageFolderName` value from the UI only; do not change the stored folder name.
- Group the existing Travelers metadata field, created date, and last-updated date in an “Album Details” card.
- Keep the cover, description, layout status, page transition, photo search, and existing actions in a clear hierarchy.

**Path:** Modify the existing ASP.NET Core / Blazor application.

**Azure impact:** No Azure resources, deployment, or live settings changes are proposed.

**Requirements:** Existing development/test app, scale unchanged, no incremental Azure cost, and no new compliance requirements (previously confirmed).

**Components and exact files:**
- `PhotoIt.Web/Components/Pages/AlbumDetails.razor` — page header, album summary, metadata card, and section order.
- `PhotoIt.Web/Components/Pages/AlbumDetails.razor.css` — responsive layout and metadata styling.
- `PhotoIt.Web.Tests/AlbumDetailsTests.cs` — focused HTML-renderer regression tests; the existing test project uses ASP.NET Core `HtmlRenderer`.

**Validation:** Run the focused `AlbumDetailsTests` and build through the test project; no deployment.

**Merge handling:** A master merge is already in progress with resolved merge changes staged. Any album-page changes will remain unstaged; do not commit or conclude the merge.

**Approval:** User approved 2026-12-03.

---

# Completed Previous Plan: VisionEngine Diagnostics

> **Status:** Application changes implemented and validated; deployment not authorized

Generated: 2026-12-02

---

## 1. Project Overview

**Goal:** Improve diagnostics for failed VisionEngine photo edits.

LinkedIn sign-in was restored by the user's configuration change; no LinkedIn
code or live configuration changes were made as part of this work.

**Path:** Modify existing Azure-hosted application.

## 2. Requirements

| Attribute | Current understanding |
|-----------|-----------------------|
| Classification | Development/test application (user confirmed) |
| Scale | Existing scale; no change planned (user confirmed) |
| Budget | No new Azure services or incremental infrastructure cost |
| Subscription | `c81a5703-6b68-42ee-8011-30eb43cb6748` (user confirmed; no live changes planned) |
| Location | `swedencentral` (user confirmed; no live changes planned) |
| Compliance | Preserve existing privacy controls; user confirmed no additional requirements |

## 3. Components Detected

| Component | Type | Technology | Path |
|-----------|------|------------|------|
| PhotoIt | Web app | ASP.NET Core / Blazor, .NET 10 | `PhotoIt.Web` |
| VisionEngine client | API integration | ASP.NET Core `HttpClient`, Entra app authentication | `PhotoIt.Web/VisionEngine` |
| Login providers | Authentication | ASP.NET Core Identity, Google, LinkedIn OIDC | `PhotoIt.Web/Authentication` |
| Monitoring | Observability | Application Insights / Azure Monitor | `infra/main.bicep` |

## 4. Recipe Selection

**Selected:** Existing GitHub Actions CD and Bicep configuration; application-only
changes for this request.

**Rationale:** Existing Azure resources and delivery workflow already exist.
No infrastructure or live Azure configuration changes are proposed.

## 5. Architecture

**Stack:** Existing Linux App Service.

| Component | Azure service | SKU / change |
|-----------|---------------|--------------|
| PhotoIt | Azure App Service | Existing; no change |
| VisionEngine API | Existing API endpoint | Existing; no change |
| Diagnostics | Application Insights | Existing; add safe application log context only |
| LinkedIn authentication | ASP.NET Core OIDC | Existing; configuration and login visibility only |

## 6. Provisioning Limit Checklist

No Azure resources are proposed for deployment. Quota and capacity checks are
not applicable; resource count to deploy is zero.

## 7. Execution Checklist

### Planning
- [x] Analyze the existing App Service / Bicep / CI-CD path from repository context
- [x] Identify the VisionEngine client 
- [x] Select an application-only change; no resources or Azure settings to provision
- [x] Confirm requirements and approve this plan

### Execution (only after approval)
- [x] Add stage/status/outbound-boundary diagnostics without credentials, prompts, image bytes, or raw private response bodies
- [x] LinkedIn sign-in restored by the user's configuration change; no UI/configuration code changes made
- [x] Add focused VisionEngine diagnostic regression tests
- [x] Build/test and inspect diff

### Validation and deployment
- [x] `dotnet test PhotoIt.Web.Tests\PhotoIt.Web.Tests.csproj --no-restore --filter FullyQualifiedName~VisionEngineTests` — 13 passed
- [x] `git diff --check` — passed
- [x] Source confirms `ILogger` uses OpenTelemetry and `UseAzureMonitor()` when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set
- [x] No deployment or live Azure mutation performed; runtime setting and telemetry delivery remain unverified

## 8. Validation Proof

The targeted VisionEngine test filter passed all 13 tests, and `git diff --check`
passed. The web and test projects built as part of the test run. Source confirms
the Azure Monitor export path is conditional on
`APPLICATIONINSIGHTS_CONNECTION_STRING`; no live setting or telemetry delivery
was inspected. No deployment was performed.

## 9. Files to Change

| File area | Purpose |
|-----------|---------|
| `PhotoIt.Web/VisionEngine/VisionEngineClient.cs` | Safe request-stage, failure-kind, status, and outbound-start diagnostics |
| `PhotoIt.Web/VisionEngine/PhotoEditService.cs` | Safe preflight, input preparation, terminal-state, timeout, and persistence diagnostics |
| `PhotoIt.Web.Tests/VisionEngineTests.cs` | Focused tests for pre-call and HTTP failure logging |

## 10. Next Steps

1. Deploy separately only when explicitly requested; runtime Application Insights configuration is not verified by this work.
