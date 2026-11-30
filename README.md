# Photo It

Photo It is a .NET 10 Blazor application for organizing travel photos into albums, arranging them into a paged photo-book layout, and sharing the finished album.

## Features

- Create and edit albums with a name, description, and Markdown introduction.
- Upload and manage album photos. Images are stored in Azure Blob Storage; the app extracts available EXIF metadata such as capture date, camera, and GPS coordinates.
- Design multi-page album layouts with a title/cover page, selectable page templates, and draggable photos; preview the result as a presentation.
- Create a share link for an album layout so it can be viewed without signing in.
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

`infra/main.bicep` creates a Linux App Service plan and web app (system-assigned managed identity, .NET 10, WebSockets on), a Log Analytics workspace, workspace-based Application Insights, and Azure Communication Services Email resources. It reuses the existing Cosmos DB account `photoitadmin` (same resource group as the deployment) and the existing storage account `saaiagentsworkflow` in `cloud-shell-storage-westeurope`, granting the web app **Storage Blob Data Contributor** on it. The web app's managed identity receives the Communication and Email Service Owner role on the ACS resource. The web app receives `Email__Endpoint` and `Email__Sender` alongside its existing `CosmosdbConnection`, `AzureStorage__*`, and `APPLICATIONINSIGHTS_CONNECTION_STRING` app settings. The included Azure-managed sender domain is intended for development and testing; configure a verified custom domain for production.

```powershell
az deployment group create -g photoIt --template-file infra\main.bicep `
  --parameters googleClientId=<id> googleClientSecret=<secret>
dotnet publish PhotoIt.Web -c Release -o publish
Compress-Archive publish\* publish.zip -Force
az webapp deploy -g photoIt -n <webAppName output> --src-path publish.zip --type zip
```

## Requirements

- .NET 10 SDK.
- An Azure Cosmos DB account and its connection string.
- An Azure Storage account with Blob data permissions for the app. The app creates the configured private container if it does not exist.
- Network access to OpenStreetMap Nominatim for place-name lookup in the route editor.

## Configuration

The web app reads settings from `PhotoIt.Web/appsettings.json`, environment variables, and .NET user secrets. The checked-in appsettings file contains sample/default values; update them for your environment. The following settings are consumed by the current web app:

| Setting | Required | Purpose |
| --- | --- | --- |
| `Parameters:CosmosdbConnection` | Yes for AppHost | Cosmos DB connection string. AppHost passes this secret to the web app as `CosmosdbConnection`; the database name is `PhotoIt`. |
| `CosmosdbConnection` | Yes when running `PhotoIt.Web` directly | Cosmos DB connection string used by Identity and all catalog data. |
| `AzureStorage:AccountName` | Yes, unless derived from `AccountUri` | Azure Storage account name. |
| `AzureStorage:AccountUri` | No | Blob service URI; if omitted, it is built from the account name. The account name can also be derived from this URI. |
| `AzureStorage:ContainerName` | No | Blob container for photos. Defaults to `photos`. |
| `photostorageaccountkey` | No | Optional root-level configuration value for a storage account key. If omitted, the app uses `DefaultAzureCredential` (for example, an Azure CLI login in development or a managed identity when deployed). Prefer identity-based access where possible. |
| `VisionEngine:BaseUrl` | No | Base URL of the VisionEngine API. AI photo editing is disabled when `BaseUrl` or `Scope` is empty. |
| `VisionEngine:Scope` | With `BaseUrl` | API scope, e.g. `api://{api-client-id}/.default`. |
| `VisionEngine:TenantId`, `ClientId`, `ClientSecret` | No | App registration PhotoIt uses to call VisionEngine (client credentials). If omitted, `DefaultAzureCredential` is used (for example a managed identity). Keep the secret in user secrets or App Service settings. |
| `VisionEngine:PollIntervalSeconds`, `TimeoutSeconds` | No | Status polling interval (default 3) and maximum wait for an edit (default 300). |
| `Email:Endpoint` | Yes | HTTPS endpoint of the Azure Communication Services resource. |
| `Email:Sender` | Yes | Sender address from the linked, verified Azure Communication Services Email domain. |
| `AdminBootstrap:UserId` | No | Optional ASP.NET Core Identity user ID to assign the Administrator role to at startup. Set it only after the account has registered and confirmed its email; remove the setting after the role has been assigned. This is an account identifier, not a password or credential. |

For local development, set `Email:Endpoint` and `Email:Sender` with user secrets on `PhotoIt.Web`. The signed-in developer identity also needs the Communication and Email Service Owner role on the ACS resource:

```powershell
dotnet user-secrets set "Email:Endpoint" "https://<acs-resource>.communication.azure.com" --project PhotoIt.Web\PhotoIt.Web.csproj
dotnet user-secrets set "Email:Sender" "DoNotReply@<verified-domain>" --project PhotoIt.Web\PhotoIt.Web.csproj
```

To bootstrap the first administrator, register and confirm the account, then set `AdminBootstrap:UserId` to that account's Identity user ID using local user secrets or protected deployment configuration. The app creates the `Administrator` role and assigns it to that account at startup; remove the setting once assignment succeeds. No administrator password or credentials are stored in the application configuration.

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

The app creates the Cosmos DB database and containers at startup. The Azure Blob container and local model are also initialized during startup, so a missing database connection, model files, or available/authorized Azure Storage can prevent the app from starting.
