# Photo It

Photo It is a .NET 10 Blazor application for organizing travel photos into albums, arranging them into a paged photo-book layout, and sharing the finished album.

## Features

- Create and edit albums with a name, description, and Markdown introduction.
- Upload and manage album photos. Sony ARW files are decoded at full resolution and converted to JPEG during upload; available camera, capture-date, and GPS EXIF is retained in the JPEG and extracted for the album catalog. Orientation is normalized and stored dimensions reflect the converted image; RAW pixel/preview offsets are not copied.
- Design multi-page album layouts with a title/cover page, selectable page templates, and draggable photos; preview the result as a presentation.
- Set an album's default page transition on its details page, and override it for each layout page (including explicitly choosing None). The outgoing page controls the next edge; backward navigation reverses that edge. Chapter layouts are viewed one page at a time.
- Signed-in viewers can temporarily change feedback visibility and page transitions in Preferences. These choices last only for the current viewing session; system reduced-motion settings always suppress transitions.
- Create a share link for an album layout so it can be viewed without signing in.
- Signed-in shared-album viewers can leave one replaceable reaction per photo; visitors with the share link can read the guestbook, and signed-in viewers can add notes up to 500 characters.
- Edit a trip route by entering places and transport types; place names are resolved using OpenStreetMap Nominatim.
- Use ASP.NET Core Identity for account and album-owner features.

## Architecture

The solution is split into these main projects:

| Project | Responsibility |
| --- | --- |
| `PhotoIt.Web` | Interactive Server Blazor UI, Identity, album/photo workflows, HTTP endpoints, and dependency registration. |
| `PhotoIt.Data` | Album and layout models, Cosmos DB-backed catalogs, photo metadata extraction, and Azure Blob Storage integration. |
| `PhotoIt.Core` | Shared route/geolocation services, including the Nominatim client. |
| `PhotoIt.ServiceDefaults` | Shared .NET Aspire service defaults, health checks, and observability integrations. |
| `PhotoIt.AppHost` | .NET Aspire host that launches the web app and API service together. |
| `CleanCode.ApiService` | Separate minimal API project; its current endpoints are a sample root status and weather forecast, not the album API. |

The web app stores Identity, albums, photo metadata, and layouts in Azure Cosmos DB through Entity Framework Core. The database is named `PhotoIt`; the app creates the database and containers at startup with `EnsureCreatedAsync`. Original album images and thumbnails remain in the configured Azure Blob Storage container. Existing SQLite and LiteDB files are not imported; configure an empty Cosmos DB database for this version.

## Deploying to Azure

`infra/main.bicep` creates a Linux App Service plan and web app (system-assigned managed identity, .NET 10, WebSockets on), a Log Analytics workspace, workspace-based Application Insights, Azure Communication Services Email resources, and a PhotoIt-owned StorageV2 account with a private `photos` container in the `photoIt` resource group. Cosmos DB account `photoitadmin` is reused in the deployment resource group. Bicep and CD intentionally create no role assignments: an Azure administrator must pre-provision the web app identity's **Storage Blob Data Contributor** grant at the new account only and **Communication and Email Service Owner** at the ACS resource only, using the deployment outputs documented below. The OIDC deployment identity does not need role-assignment permissions. The CD workflow defaults `PHOTO_STORAGE_CUTOVER` to `false`: it first provisions the new account while leaving the app on its existing storage setting so the approved data copy can happen before cutover. Set the Production environment variable to `true` only after the migration verification succeeds; subsequent CD runs keep the app on PhotoIt storage. The workflow no longer deploys into `cloud-shell-storage-westeurope`. The web app receives `Email__Endpoint` and `Email__Sender` alongside `CosmosdbConnection`, `AzureStorage__*`, and `APPLICATIONINSIGHTS_CONNECTION_STRING`. The included Azure-managed sender domain is intended for development and testing; configure a verified custom domain for production.

```powershell
az deployment group create -g photoIt --template-file infra\main.bicep `
  --parameters googleClientId=<id> googleClientSecret=<secret>
dotnet publish PhotoIt.Web -c Release -o publish
Compress-Archive publish\* publish.zip -Force
az webapp deploy -g photoIt -n <webAppName output> --src-path publish.zip --type zip
```

### Photo storage provisioning and one-time migration

The first successful CD deployment with `PHOTO_STORAGE_CUTOVER` unset or `false` creates the PhotoIt storage account/container and leaves the running app configured for the shared source during migration. It creates no RBAC assignments or role-assignment nested deployments. The provisioning summary emits `photoStorageAccountName`, `photoStorageAccountId`, `appServicePrincipalId`, `storageBlobDataContributorRoleDefinitionId`, `acsName`, `acsResourceId`, and `acsEmailServiceOwnerRoleDefinitionId`. This requires deployment write access in the `photoIt` application resource group, but no role-assignment permission and no deployment in `cloud-shell-storage-westeurope`. Treat a failed deployment as potentially partial; do not assume resources are absent or present until an Azure administrator inspects the deployment/resource state.

Because a failed deployment can leave partial resources or assignments, an Azure administrator must first inspect the actual deployment and role assignments at these exact scopes, then create only any missing grants using the emitted values. The storage grant is scoped to the new PhotoIt storage account only; never grant the web app identity access to the shared source account. The email role is scoped to the ACS resource. The OIDC deployment identity is not granted any role-assignment rights:

```powershell
az role assignment create --assignee-object-id <appServicePrincipalId> --assignee-principal-type ServicePrincipal --role <storageBlobDataContributorRoleDefinitionId> --scope <photoStorageAccountId>
az role assignment create --assignee-object-id <appServicePrincipalId> --assignee-principal-type ServicePrincipal --role <acsEmailServiceOwnerRoleDefinitionId> --scope <acsResourceId>
```

Wait for Azure RBAC propagation, then verify the app can access its new storage account and ACS email service. These are administrator-run commands; CD never runs them.

Before migration, confirm the Production environment variable `PHOTO_STORAGE_CUTOVER` is `false`, capture the new account name from the deployment output, and schedule a write freeze for album photo operations. Pause uploads, edits, deletes, and any background photo writes for the copy and final verification; Cosmos DB photo metadata is not migrated or rewritten. The blob names remain unchanged, so existing Cosmos metadata continues to resolve photos after the app points at the new account.

The operator running the migration needs `Storage Blob Data Reader` on the source `saaiagentsworkflow` account/container and at least `Storage Blob Data Reader` on the destination for dry-run; `Storage Blob Data Contributor` on the destination is needed for execution. These are temporary/operator prerequisites, separate from the web app identity grant. Authenticate with `DefaultAzureCredential` (for example, an authorized Azure CLI sign-in). Do not grant the web app identity access to the shared source account. Restore the .NET dependencies before running:

```powershell
dotnet run --project infra\PhotoIt.StorageMigration -- --destination-account <photoStorageAccountName>
dotnet run --project infra\PhotoIt.StorageMigration -- --destination-account <photoStorageAccountName> --execute
```

The first command is read-only and is the default behavior. Review its aggregate counts before running the second command. The tool is fixed to source `saaiagentsworkflow` / container `photos`, lists only blob names beginning exactly with `ALBUM-`, refuses to overwrite conflicting destination blobs, preserves names, content headers, user metadata, and blob tags, then verifies counts and properties (and SHA-256 content where the source has no stored content hash). It does not create the destination container, print individual blob names, alter the source, or delete anything. A cancelled/failed run may leave completed copies at the destination; re-running is safe only when existing matching blobs verify and there are no unrelated destination `ALBUM-*` blobs. Verification reads blob content and may incur storage transaction/transfer charges.

After the execute run reports verification passed, run the dry-run again and confirm the source count equals the destination count and `Blobs to copy` is zero. Only then set the Production environment variable `PHOTO_STORAGE_CUTOVER=true` and run the CD workflow to switch the app settings. Smoke-test album listing, photo thumbnails/content, and an upload before ending the write freeze. Keep the shared source account and all its data untouched.

Rollback before any writes land in the new account is to set `PHOTO_STORAGE_CUTOVER=false` and redeploy; the source remains intact. After new writes begin, do not simply switch back: first pause writes and reconcile any new/changed PhotoIt blobs with a separately reviewed, prefix-scoped reverse copy, verify it, and only then switch back. Never delete source or destination blobs as part of rollback.

## Requirements

- .NET 10 SDK.
- An Azure Cosmos DB account and its connection string.
- An Azure Storage account with Blob data permissions for the app and the configured container provisioned in advance. Bicep provisions the private `photos` container in the PhotoIt-owned account; the application does not create containers.
- Network access to OpenStreetMap Nominatim for place-name lookup in the route editor.

## Configuration

The web app reads settings from `PhotoIt.Web/appsettings.json`, environment variables, and .NET user secrets. The checked-in appsettings file contains sample/default values; update them for your environment. The following settings are consumed by the current web app:

| Setting | Required | Purpose |
| --- | --- | --- |
| `Parameters:CosmosdbConnection` | Yes for AppHost | Cosmos DB connection string. AppHost passes this secret to the web app as `CosmosdbConnection`; the database name is `PhotoIt`. |
| `CosmosdbConnection` | Yes when running `PhotoIt.Web` directly | Cosmos DB connection string used by Identity and all catalog data. |
| `AzureStorage:AccountName` | Yes, unless derived from `AccountUri` | Azure Storage account name. Configure it for local development; checked-in settings intentionally do not point to the shared source account. |
| `AzureStorage:AccountUri` | No | Blob service URI; if omitted, it is built from the account name. The account name can also be derived from this URI. |
| `AzureStorage:ContainerName` | No | Blob container for photos. Defaults to `photos`. |
| `photostorageaccountkey` | No | Optional root-level configuration value for a storage account key. If omitted, the app uses `DefaultAzureCredential` (for example, an Azure CLI login in development or a managed identity when deployed). Prefer identity-based access where possible. |
| `VisionEngine:BaseUrl` | No | Base URL of the VisionEngine API. AI photo editing is disabled when `BaseUrl` or `Scope` is empty. |
| `VisionEngine:Scope` | With `BaseUrl` | API scope, e.g. `api://{api-client-id}/.default`. |
| `VisionEngine:TenantId`, `ClientId`, `ClientSecret` | No | App registration PhotoIt uses to call VisionEngine (client credentials). If omitted, `DefaultAzureCredential` is used (for example a managed identity). Keep the secret in user secrets or App Service settings. |
| `VisionEngine:PollIntervalSeconds`, `TimeoutSeconds` | No | Status polling interval (default 3) and maximum wait for an edit (default 300). |
| `Email:Endpoint` | Yes | HTTPS endpoint of the Azure Communication Services resource. |
| `Email:Sender` | Yes | Sender address from the linked, verified Azure Communication Services Email domain. |
| `LinkedIn:ClientId` | No | Public LinkedIn OAuth client ID. LinkedIn sign-in is enabled only when `LinkedIn:ClientSecret` is also configured. |
| `LinkedIn:ClientSecret` | No | LinkedIn OAuth client secret. Configure as the App Service setting `LinkedIn__ClientSecret`; do not store it in tracked files. The callback path is `/signin-linkedin`; add `https://photoit-web-wzfqlkva36lny.azurewebsites.net/signin-linkedin` as the redirect URI in the LinkedIn developer portal. |
| `AdminBootstrap:UserId` | No | Optional ASP.NET Core Identity user ID to assign the Administrator role to at startup. Set it only after the account has registered and confirmed its email; remove the setting after the role has been assigned. This is an account identifier, not a password or credential. |

For local development, set `Email:Endpoint` and `Email:Sender` with user secrets on `PhotoIt.Web`. The signed-in developer identity also needs the Communication and Email Service Owner role on the ACS resource:
For local development, set `Email:Endpoint` and `Email:Sender` with user secrets on `PhotoIt.Web`. The signed-in developer identity also needs the Communication and Email Service Owner role on the ACS resource:

```powershell
dotnet user-secrets set "Email:Endpoint" "https://<acs-resource>.communication.azure.com" --project PhotoIt.Web\PhotoIt.Web.csproj
dotnet user-secrets set "Email:Sender" "DoNotReply@<verified-domain>" --project PhotoIt.Web\PhotoIt.Web.csproj
```

To bootstrap the first administrator, register and confirm the account, then set `AdminBootstrap:UserId` to that account's Identity user ID using local user secrets or protected deployment configuration. The app creates the `Administrator` role and assigns it to that account at startup; remove the setting once assignment succeeds. No administrator password or credentials are stored in the application configuration.

Administrators can lock and unlock other accounts in `/admin`, but cannot lock their own account. The current account's Lock action is disabled with an explanation, and the service rejects self-lock requests using the authenticated Identity user ID. Unlocking the current account remains permitted.

### AI photo editing

Album owners can open **Edit with AI** from the photo manager, photo search, or the ✨ AI button on a layout slot. The editor page shows the original on the left and the result on the right. Choose a task (hover for an explanation), enter a prompt of up to 1024 characters, optionally pick reference photos from the album, and press **Run**. The result is stored as a hidden album photo until you **Accept** (it replaces the photo in the slot you opened the editor from, or becomes a new album photo when opened outside a layout) or **Decline** (it is deleted).

PhotoIt calls the VisionEngine API with an app identity. The API validates the token audience, so the app registration (or managed identity) used by PhotoIt must be granted an app role on the VisionEngine API registration so Entra issues it a token for that audience.
Example (replace the storage account with values for your environment):

```json
{
  "AzureStorage": {
	"AccountName": "<storage-account-name>",
	"AccountUri": "https://<storage-account-name>.blob.core.windows.net/",
	"ContainerName": "photos"
  }
}
```

For local development with Aspire, set the Cosmos DB connection string in AppHost user secrets:

```powershell
dotnet user-secrets set "Parameters:CosmosdbConnection" "<cosmos-db-connection-string>" --project PhotoIt.AppHost\PhotoIt.AppHost.csproj
```

Cosmos DB uses `EnsureCreatedAsync` rather than relational EF Core migrations. To run the web project directly instead of through AppHost, set a `CosmosdbConnection` user secret on `PhotoIt.Web`:

```powershell
dotnet user-secrets set "CosmosdbConnection" "<cosmos-db-connection-string>" --project PhotoIt.Web\PhotoIt.Web.csproj
```

If using a storage account key instead of `DefaultAzureCredential`, keep it out of source control and set it as a user secret:

```powershell
dotnet user-secrets set "photostorageaccountkey" "<storage-account-key>" --project PhotoIt.Web\PhotoIt.Web.csproj
```

`OpenRouteService` entries currently present in appsettings are not read by the application; route place lookup currently uses Nominatim. Google sign-in parameters are declared in the Aspire host, but the web project's current Google authentication registration still contains placeholder credential strings, so external Google sign-in needs that registration wired to configuration before use.

## Run locally

1. Configure `Parameters:CosmosdbConnection` in AppHost user secrets, Azure Storage access, and point `VisionModel:ModelDirectory` to a compatible local model directory.
2. From the solution directory, run the Blazor application:

   ```powershell
   dotnet run --project PhotoIt.Web\PhotoIt.Web.csproj
   ```

   Alternatively, run `PhotoIt.AppHost` to launch the Aspire application host and its referenced services.

The app creates the Cosmos DB database and containers at startup. Azure Blob Storage is not contacted when its service is constructed; the configured container must already exist before photo operations. Blob permissions and network access are required when those operations run, but their failures do not block unrelated application startup. A missing database connection or local model files can still prevent startup.
